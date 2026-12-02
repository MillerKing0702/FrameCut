using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FrameCutDesktop;
using Grip=FrameCutDesktop.RecordingFrame.Grip;

internal static class RecordingFrameTest
{
    [DllImport("user32.dll")]private static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")]private static extern IntPtr GetCapture();
    [DllImport("user32.dll")]private static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
    private static bool buttonDown;
    private static void Check(bool condition,string label){if(!condition)throw new Exception(label);}
    private static void Pump(int ms){
        var clock=Stopwatch.StartNew();
        do{Application.DoEvents();Thread.Sleep(2);}while(clock.ElapsedMilliseconds<ms);
    }
    private static void Mouse(RecordingFrame frame,int msg,Point screen){
        Cursor.Position=screen;Pump(5);
        if(msg==0x201){
            Check(WindowFromPoint(screen)==frame.Handle,"test cannot press an obscured recording grip");
            mouse_event(2,0,0,0,UIntPtr.Zero);buttonDown=true;Pump(15);
        }else if(msg==0x202){
            mouse_event(4,0,0,0,UIntPtr.Zero);buttonDown=false;Pump(15);
        }
    }
    private static void Drag(RecordingFrame frame,Point from,int dx,int dy,int steps){
        Check(WindowFromPoint(from)==frame.Handle,"recording handle is not reachable at "+from);
        Mouse(frame,0x201,from);
        for(int i=1;i<=steps;i++){Mouse(frame,0x200,new Point(from.X+dx*i/steps,from.Y+dy*i/steps));Pump(12);}
        Mouse(frame,0x202,new Point(from.X+dx,from.Y+dy));
        Check(!frame.Capture,"release did not end frame drag");
    }
    private static Point Center(Rectangle r){return new Point(r.Left+r.Width/2,r.Top+r.Height/2);}
    private static RecordingFrame FrameOf(RecordingHud hud){
        return (RecordingFrame)typeof(RecordingHud).GetField("frame",
            System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(hud);
    }

    private static void Geometry(){
        var monitor=new Rectangle(-1400,-180,1400,900);
        var box=new Rectangle(-900,40,123,81);
        foreach(var grip in new[]{Grip.Left,Grip.Top,Grip.Right,Grip.Bottom,Grip.Left|Grip.Top,
                Grip.Left|Grip.Bottom,Grip.Right|Grip.Top,Grip.Right|Grip.Bottom}){
            var next=RecordingFrame.DragBounds(box,grip,17,-13,monitor);
            Check(next.Left==box.Left+(((grip&Grip.Left)!=0)?17:0) && next.Right==box.Right+(((grip&Grip.Right)!=0)?17:0)
                && next.Top==box.Top+(((grip&Grip.Top)!=0)?-13:0) && next.Bottom==box.Bottom+(((grip&Grip.Bottom)!=0)?-13:0),"edge anchors");
        }
        var small=RecordingFrame.DragBounds(box,Grip.Left|Grip.Top,5000,5000,monitor);
        Check(small.Size==new Size(1,1)&&small.Right==box.Right&&small.Bottom==box.Bottom,"minimum size and opposite corner");
        var moved=RecordingFrame.DragBounds(box,Grip.Move,-9000,9000,monitor);
        Check(moved.Left==monitor.Left&&moved.Bottom==monitor.Bottom&&moved.Size==box.Size,"negative monitor clamp");
        var output=new Rectangle(0,0,121,79);
        Check(Theme.Fit(new Size(1,5000),output)==new Rectangle(60,0,1,79),"extreme portrait fit");
        Check(Theme.Fit(new Size(5000,1),output)==new Rectangle(0,39,121,1),"extreme landscape fit");
    }

    private static void InspectGif(string path,Size output){
        bool red=false,blue=false,wide=false,tall=false;
        using(var image=Image.FromFile(path)){
            Check(image.Size==output,"resizing changed encoded resolution");
            var dimension=new FrameDimension(image.FrameDimensionsList[0]);
            for(int i=0;i<image.GetFrameCount(dimension);i++){
                image.SelectActiveFrame(dimension,i);
                using(var pixels=new Bitmap(image)){
                    int cy=output.Height/2,cx=output.Width/2;
                    Color c=pixels.GetPixel(cx,cy);
                    Check(Math.Max(c.R,c.B)>130,"missing screen content in encoded frame "+i);
                    bool blackTop=pixels.GetPixel(cx,2).GetBrightness()<.09f;
                    bool blackSide=pixels.GetPixel(2,cy).GetBrightness()<.09f;
                    if(c.R>170 && !blackTop && !blackSide)red=true;
                    if(c.B>170 && !blackTop && !blackSide)blue=true;
                    wide|=blackTop&&!blackSide;tall|=blackSide&&!blackTop;
                    for(int y=0;y<output.Height;y+=2)for(int x=0;x<output.Width;x+=2){
                        Color p=pixels.GetPixel(x,y);
                        Check(p.G<65,"recording border or controls present in encoded frame "+i+" at "+x+","+y+" "+p);
                    }
                }
            }
        }
        Check(red&&blue&&wide&&tall,"decoded phases missing: red="+red+" blue="+blue+" wide="+wide+" tall="+tall);
    }

    private static void Record(ShotStorage storage,Form scene,bool gif,bool odd,bool exteriorOnly,string keep){
        var size=new Size(odd?129:128,odd?81:80);
        var area=new Rectangle(scene.PointToScreen(new Point(48,65)),size);
        using(var recorder=new RegionRecording(storage,area,gif,null))
        using(var hud=new RecordingHud(recorder,area,recorder.Stop,exteriorOnly)){
            hud.Begin();
            var frame=FrameOf(hud);
            Pump(80);
            Check(WindowFromPoint(Center(area))==scene.Handle,"the recording frame intercepted its center");
            Check(frame.Visible && !frame.MoveHandle.IsEmpty,"missing move grip");
            CheckVisibleOutline(area);
            if(!gif&&!odd){
                using(var front=new Form{FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,
                        Bounds=Rectangle.Inflate(area,20,20),ShowInTaskbar=false,TopMost=true,BackColor=Color.White}){
                    front.Show();front.Activate();Pump(650);
                    Check(Native.GetForegroundWindow()==front.Handle,"guide stole foreground focus");
                    CheckVisibleOutline(area,Color.White);
                }
                scene.Activate();Pump(500);CheckVisibleOutline(area);
                Console.WriteLine("PASS live exterior outline stays visible over light and dark foreground windows");
            }
            recorder.Start();
            var wait=Stopwatch.StartNew();
            while(recorder.Elapsed==TimeSpan.Zero && wait.ElapsedMilliseconds<4000)Pump(5);
            Check(recorder.Elapsed>TimeSpan.Zero,"recording did not start");
            Pump(450);
            Drag(frame,Center(frame.MoveHandle),308,0,10);
            var moved=new Rectangle(area.X+308,area.Y,size.Width,size.Height);
            Check(recorder.Source==moved,"moving the grip did not update source");Pump(450);
            CheckVisibleOutline(moved);
            Drag(frame,new Point(moved.Right,moved.Top+size.Height/2),64,0,6);
            var wide=recorder.Source;
            Check(wide==new Rectangle(moved.X,moved.Y,size.Width+64,size.Height),"right edge resize");Pump(450);
            Drag(frame,new Point(wide.Right,wide.Bottom),-120,80,8);
            var tall=recorder.Source;
            Check(tall==new Rectangle(moved.X,moved.Y,wide.Width-120,wide.Height+80),"corner resize");Pump(450);
            // Reverse direction while holding the same handle. Release outside the original window.
            Point start=Center(frame.MoveHandle);Mouse(frame,0x201,start);
            foreach(int delta in new[]{-8,-32,10,-45,20,0}){Mouse(frame,0x200,new Point(start.X+delta,start.Y));Pump(12);}
            Mouse(frame,0x202,start);Check(recorder.Source==tall&&!frame.Capture,"rapid reversal or release drifted");
            // A lost capture must not apply a stray mouse-up. Stopping mid-drag must release capture and finalize once.
            Mouse(frame,0x201,start);frame.Capture=false;
            Mouse(frame,0x200,new Point(start.X+18,start.Y));Mouse(frame,0x202,new Point(start.X+18,start.Y));
            Check(recorder.Source==tall,"lost mouse capture changed source");
            Mouse(frame,0x201,start);IntPtr guideHandle=frame.Handle;
            recorder.Stop();Mouse(frame,0x200,new Point(start.X+16,start.Y));recorder.Stop();recorder.Wait();hud.End();
            Check(recorder.Source==tall&&GetCapture()!=guideHandle,"stopping while dragging left a captured guide");
            if(recorder.Error!=null)throw recorder.Error;
            Check(recorder.Output!=null&&File.Exists(recorder.Output),"recording was not finalized");
            string name=gif?"gif":odd?"odd":"even";
            if(keep!=null)File.WriteAllText(Path.Combine(keep,"frame-"+name+".path"),recorder.Output);
            string decoded=recorder.Output;
            if(!gif){
                var task=Task.Run(async delegate{
                    using(var clip=await GifClipExport.Open(recorder.Output))
                        return await clip.Save(storage,TimeSpan.Zero,clip.Duration,null,CancellationToken.None);
                });
                wait.Restart();while(!task.IsCompleted&&wait.ElapsedMilliseconds<30000)Pump(5);
                Check(task.IsCompleted,"video decoding timed out");decoded=task.GetAwaiter().GetResult();
            }
            InspectGif(decoded,size);
            Console.WriteLine("PASS "+recorder.Format+" decoded moving, wide and tall crops; clear frame, pass-through interior, exact output"+(exteriorOnly?" (outside-only fallback)":""));
        }
    }
    private static void CheckVisibleOutline(Rectangle area,Color? expectedBackground=null){
        var sample=Rectangle.Inflate(area,5,5);
        Native.DwmFlush();
        using(var screen=Native.GrabScreen(sample)){
            int left=5,top=5,right=left+area.Width,bottom=top+area.Height;
            foreach(var p in new[]{new Point(left-1,(top+bottom)/2),new Point(right,(top+bottom)/2),
                new Point((left+right)/2,top-1),new Point((left+right)/2,bottom)}){
                Color c=screen.GetPixel(p.X,p.Y);
                Check(c.G>190&&c.G-c.R>100,"green line is missing on the live desktop at "+p+" ("+c+")");
            }
            foreach(var p in new[]{new Point(left,top),new Point(right-1,top),new Point(left,bottom-1),new Point(right-1,bottom-1)}){
                Color c=screen.GetPixel(p.X,p.Y);
                Check(expectedBackground.HasValue?c.ToArgb()==expectedBackground.Value.ToArgb():c.G<65,"live outline covers a selected pixel");
            }
        }
    }
    private static void Extremes(ShotStorage storage,Rectangle screen){
        // Verify full-monitor hit targets without ever recording the user's desktop.
        foreach(bool exteriorOnly in new[]{false,true}){
            using(var recorder=new RegionRecording(storage,screen,true,null))
            using(var hud=new RecordingHud(recorder,screen,recorder.Stop,exteriorOnly)){
                hud.Begin();Pump(50);var frame=FrameOf(hud);
                Check(hud.NeedsGripSpace,"missing full-screen fallback");
                hud.MakeGripSpace();Pump(45);
                Check(!hud.NeedsGripSpace&&screen.Contains(recorder.Source)&&WindowFromPoint(Center(frame.MoveHandle))==frame.Handle,
                    "full-screen grip recovery");
                hud.End();
            }
        }
        var tiny=new Rectangle(screen.Left+30,screen.Top+35,1,1);
        using(var recorder=new RegionRecording(storage,tiny,true,null))
        using(var hud=new RecordingHud(recorder,tiny,recorder.Stop)){
            hud.Begin();Pump(40);var frame=FrameOf(hud);
            Drag(frame,Center(frame.MoveHandle),24,13,3);
            Check(recorder.Source==new Rectangle(tiny.Left+24,tiny.Top+13,1,1),"one-pixel source remains movable");
            hud.End();
        }
        Console.WriteLine("PASS eight resize anchors, monitor limits, full-screen grip recovery, one-pixel source");
    }
    private static void LargeRecording(ShotStorage storage,Rectangle work,string keep){
        Size output=new Size(Math.Min(1920,work.Width-96)&~1,Math.Min(1080,work.Height-160)&~1);
        if(output.Width<320||output.Height<240)return;
        var area=new Rectangle(work.Left+32,work.Top+48,output.Width,output.Height);
        using(var scene=new Form{FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,
            TopMost=true,ShowInTaskbar=false,Bounds=Rectangle.Inflate(area,24,30),BackColor=Color.Blue})
        using(var recorder=new RegionRecording(storage,area,false,null))
        using(var hud=new RecordingHud(recorder,area,recorder.Stop)){
            scene.Paint+=delegate(object s,PaintEventArgs e){e.Graphics.FillRectangle(Brushes.Red,0,0,scene.Width/2,scene.Height);};
            scene.Show();scene.Update();hud.Begin();Pump(100);Native.DwmFlush();recorder.Start();
            var wait=Stopwatch.StartNew();
            while(recorder.Elapsed==TimeSpan.Zero && wait.ElapsedMilliseconds<8000)Pump(5);
            Check(recorder.Elapsed>TimeSpan.Zero,"large recording failed to start");
            Pump(400);
            var frame=FrameOf(hud);Point grip=new Point(area.Right,area.Bottom);
            Check(WindowFromPoint(grip)==frame.Handle,"large corner not reachable");
            Mouse(frame,0x201,grip);
            for(int i=0;i<90;i++){
                int dx=(i%30<15?i%30:30-i%30)*output.Width/80;
                int dy=(i%20<10?i%20:20-i%20)*output.Height/36;
                Mouse(frame,0x200,new Point(grip.X-dx,grip.Y-dy));Pump(16);
                Check(recorder.Source==new Rectangle(area.X,area.Y,area.Width-dx,area.Height-dy),"live source diverged from cursor on update "+i);
            }
            Mouse(frame,0x202,grip);Pump(350);recorder.Stop();recorder.Wait();hud.End();
            if(recorder.Error!=null)throw recorder.Error;
            Check(recorder.Source==area && recorder.Output!=null,"large resize reversals failed");
            File.WriteAllLines(Path.Combine(keep,"frame-large.path"),new[]{recorder.Output,output.Width.ToString(),output.Height.ToString()});
            Console.WriteLine("PASS "+output.Width+"x"+output.Height+" recording through 90 live resize updates");
        }
    }
    internal static void Run(ShotStorage storage,string keep){
        Point oldCursor=Cursor.Position;
        try{RunWithPointer(storage,keep);}
        finally{if(buttonDown)mouse_event(4,0,0,0,UIntPtr.Zero);buttonDown=false;Cursor.Position=oldCursor;}
    }
    private static void RunWithPointer(ShotStorage storage,string keep){
        Geometry();
        var monitor=Screen.FromPoint(Cursor.Position);Extremes(storage,monitor.Bounds);var work=monitor.WorkingArea;
        using(var scene=new Form{Text="FrameCut recording fixture",FormBorderStyle=FormBorderStyle.None,TopMost=true,
                ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(work.Left+48,work.Top+85,620,320)}){
            scene.Paint+=delegate(object sender,PaintEventArgs e){e.Graphics.Clear(Color.Red);e.Graphics.FillRectangle(Brushes.Blue,310,0,310,320);};
            scene.Show();scene.Update();Pump(130);Native.DwmFlush();
            Record(storage,scene,false,false,false,keep);
            Record(storage,scene,false,true,false,keep);
            Record(storage,scene,true,false,true,keep);
        }
        if(keep!=null)LargeRecording(storage,work,keep);
    }
}

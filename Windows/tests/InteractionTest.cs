using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Threading;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using FrameCutDesktop;
class InteractionTest {
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr w,int msg,IntPtr wp,IntPtr lp);
    static void Wheel(Control c,Point screen,int delta){
        SendMessage(c.Handle,0x20a,new IntPtr(delta<<16),new IntPtr((screen.Y<<16)|(screen.X & 65535)));
    }
    static void Present() {Application.DoEvents();Native.DwmFlush();}
    static int[] Pixels(Bitmap bmp){
        var data=bmp.LockBits(new Rectangle(Point.Empty,bmp.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
        try {var values=new int[bmp.Width*bmp.Height];Marshal.Copy(data.Scan0,values,0,values.Length);return values;}
        finally {bmp.UnlockBits(data);}
    }
    static int Zoom(){
        var backdrop=new Rectangle(100,110,920,670);
        using(var scene=new Form{StartPosition=FormStartPosition.Manual,FormBorderStyle=FormBorderStyle.None,
            Bounds=backdrop,TopMost=true,BackColor=Color.FromArgb(21,31,42)})
        using(var ink=new Bitmap(245,155)){
            scene.Show();
            using(var g=Graphics.FromImage(ink))g.Clear(Color.FromArgb(53,96,140));
            using(var pin=new PinnedShot((Bitmap)ink.Clone(),new Rectangle(350,315,245,155),()=>{},()=>{})){
                pin.Show();pin.SetSelected(true);WaitForScene(pin,backdrop);
                int bad=0,total=0,wrong=0;
                var anchor=new Point(434,376);
                for(int cycle=0;cycle<3;cycle++)for(int i=0;i<12;i++){
                    Wheel(pin,anchor,i<6?120:-120);
                    Present();
                    if (BadFrame(pin,backdrop,ref wrong)) bad++;
                    total++;
                }
                Console.WriteLine("zoom: "+bad+" bad composite frames / "+total+"; bad samples="+wrong);return bad;
            }
        }
    }
    // The sampler runs independently of wheel input; no DwmFlush between input and sampling.
    static int RapidZoom(){
        var area=new Rectangle(100,110,920,670);
        using(var scene=new Form{StartPosition=FormStartPosition.Manual,FormBorderStyle=FormBorderStyle.None,
            Bounds=area,TopMost=true,BackColor=Color.FromArgb(21,31,42)})
        using(var image=new Bitmap(250,160)){
            using(var g=Graphics.FromImage(image)){
                g.Clear(Color.FromArgb(53,96,140));
                using(var other=new SolidBrush(Color.FromArgb(70,145,103)))
                    g.FillRectangle(other,125,0,125,160);
            }
            scene.Show();
            using(var pin=new PinnedShot((Bitmap)image.Clone(),new Rectangle(350,315,250,160),()=>{},()=>{}))
            using(var stop=new ManualResetEvent(false)){
                pin.Show();pin.SetSelected(true);Present();
                Thread.Sleep(250);Present();
                var anchor=new Point(460,390);
                int samples=0,bad=0,states=0;
                Exception failure=null;
                var sampler=new Thread(delegate(){
                    try{
                        Rectangle last=Rectangle.Empty;
                        while(!stop.WaitOne(0)){
                            using(var capture=Native.GrabScreen(area)){
                                var pixels=Pixels(capture);
                                // Find both red edges on a line through the anchor, and measure the centered bitmap seam.
                                int row=anchor.Y-area.Y, col=anchor.X-area.X, w=capture.Width;
                                int l=-1,r=-1,t=-1,b=-1;
                                for(int x=0;x<w;x++)if((pixels[row*w+x]&0xffffff)==0xe64251){if(l<0)l=x;r=x;}
                                for(int y=0;y<capture.Height;y++)if((pixels[y*w+col]&0xffffff)==0xe64251){if(t<0)t=y;b=y;}
                                var rect=Rectangle.FromLTRB(l,t,r+1,b+1);
                                bool clean=l>0 && t>0 && rect.Width>=100 && rect.Height>=60;
                                for(int y=6;clean && y<capture.Height;y+=8)for(int x=6;x<w;x+=8){
                                    bool inside=x>=l+10 && x<=r-10 && y>=t+10 && y<=b-10;
                                    bool outside=x<l-2 || x>r+2 || y<t-2 || y>b+2;
                                    int mid=(l+r+1)/2;
                                    if((!inside&&!outside)||(inside&&Math.Abs(x-mid)<3))continue;
                                    int expected=outside?0x151f2a:(x<mid?0x35608c:0x469167);
                                    if((pixels[y*w+x]&0xffffff)!=expected){clean=false;break;}
                                }
                                if(!clean)bad++;
                                if(last!=rect){states++;last=rect;}
                                samples++;
                            }
                        }
                    }catch(Exception e){failure=e;}
                });
                sampler.Start();
                try {
                    var clock=Stopwatch.StartNew();
                    for(int i=0;i<240;i++){
                        // Mix fractional wheel messages and full detents; reverse every ~80 ms.
                        int tick=(i%40)<20?1:-1;
                        Wheel(pin,anchor,tick*(i%10==0?120:24));
                        double until=(i+1)*1000.0/240;
                        do{Application.DoEvents();Thread.Yield();}while(clock.Elapsed.TotalMilliseconds<until);
                    }
                }finally{stop.Set();sampler.Join();}
                if(failure!=null)throw failure;
                Require(samples>=12 && states>=5,"sampled intermediate geometries during rapid reversals");
                Console.WriteLine("rapid zoom: "+bad+" mixed/stale samples / "+samples+", "+states+" distinct consecutive geometries");
                return bad;
            }
        }
    }
    static void WaitForScene(Form pin, Rectangle background)
    {
        // Let the OS show/close animations for the fixture finish before the first input.
        // After this point, every input gets exactly one DWM present and exactly one sample.
        var deadline = Stopwatch.StartNew();
        int consecutive = 0;
        while (consecutive < 3 && deadline.ElapsedMilliseconds < 4000) {
            Present();
            int wrong = 0;
            consecutive = BadFrame(pin, background, ref wrong) ? 0 : consecutive + 1;
            Thread.Sleep(12);
        }
        if (consecutive != 3) throw new Exception("The synthetic capture surface is obscured.");
    }
    static bool BadFrame(Form pin,Rectangle backdrop,ref int wrong) {
        using(var screen=Native.GrabScreen(backdrop)) {
            int[] pixels=Pixels(screen);
            bool bad=false;
            Rectangle inside=Rectangle.Inflate(pin.Bounds,-12,-12), outside=Rectangle.Inflate(pin.Bounds,4,4);
            for(int y=3;y<screen.Height;y+=3) for(int x=3;x<screen.Width;x+=3) {
                int xx=x+backdrop.X, yy=y+backdrop.Y;
                bool image=inside.Contains(xx,yy);
                if(!image && outside.Contains(xx,yy)) continue;
                if((pixels[y*screen.Width+x]&0xffffff)!=(image?0x35608c:0x151f2a)){bad=true;wrong++;}
            }
            return bad;
        }
    }
    static int Corner() {
        var backdrop=new Rectangle(100,110,920,670);
        Point saved=Cursor.Position;
        try {
            using(var scene=new Form{StartPosition=FormStartPosition.Manual,FormBorderStyle=FormBorderStyle.None,Bounds=backdrop,TopMost=true,BackColor=Color.FromArgb(21,31,42)})
            using(var image=new Bitmap(245,155)) {
                using(var g=Graphics.FromImage(image))g.Clear(Color.FromArgb(53,96,140));
                scene.Show();
                using(var pin=new PinnedShot((Bitmap)image.Clone(),new Rectangle(245,255,245,155),()=>{},()=>{})){
                    pin.Show();pin.SetSelected(true);WaitForScene(pin,backdrop);
                    Point corner=new Point(pin.Right-3,pin.Bottom-3);
                    Cursor.Position=corner;Application.DoEvents();
                    Point here=pin.PointToClient(corner);
                    SendMessage(pin.Handle,0x201,new IntPtr(1),new IntPtr((here.Y<<16)|here.X));
                    int bad=0,wrong=0,total=0;
                    for(int j=0;j<2;j++)for(int i=1;i<=9;i++){
                        int d=j==0?i:9-i;
                        Cursor.Position=new Point(corner.X+22*d,corner.Y+14*d);
                        here=pin.PointToClient(Cursor.Position);
                        SendMessage(pin.Handle,0x200,new IntPtr(1),new IntPtr((here.Y<<16)|here.X));
                        Present();if(BadFrame(pin,backdrop,ref wrong))bad++;total++;
                    }
                    SendMessage(pin.Handle,0x202,IntPtr.Zero,new IntPtr((here.Y<<16)|here.X));
                    Console.WriteLine("corner: "+bad+" bad composite frames / "+total);return bad;
                }
            }
        }finally {Cursor.Position=saved;}
    }
    [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
    [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr w,int id);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool SetWindowText(IntPtr h,string text);
    static object Field(object o,string name){return o.GetType().GetField(name,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(o);}
    static void Require(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
    static void Until(Func<bool> ok,int ms=3000){
        var sw=Stopwatch.StartNew();while(!ok()&&sw.ElapsedMilliseconds<ms){Application.DoEvents();Thread.Sleep(4);}
        if(!ok())throw new Exception("Timed out");
    }
    [StructLayout(LayoutKind.Sequential)] struct Rect {public int l,t,r,b;}
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr w,out Rect r);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    static Point CellCenter(IntPtr dialog,int slot){
        Rect r;GetWindowRect(GetDlgItem(dialog,721),out r);
        return new Point(r.l+(2*(slot%8)+1)*(r.r-r.l)/16,r.t+(2*(slot/8)+1)*(r.b-r.t)/4);
    }
    static void Mix(IntPtr h,Color c){
        SetWindowText(GetDlgItem(h,706),c.R.ToString());
        SetWindowText(GetDlgItem(h,707),c.G.ToString());
        SetWindowText(GetDlgItem(h,708),c.B.ToString());
    }
    static void Press(IntPtr button){SendMessage(button,0xf5,IntPtr.Zero,IntPtr.Zero);}
    static Color reopenedColor(ShotStorage storage,int slot){return ColorTranslator.FromWin32(storage.Palette[slot]);}
    static void Palette(){
        string root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"FrameCut-color-"+Guid.NewGuid().ToString("N"));
        var storage=new ShotStorage(root,root);var saved=new Color[16];
        using(var editor=new CaptureOverlay(new Bitmap(600,480),new Rectangle(110,110,600,480),storage)){
            editor.Show();Application.DoEvents();
            var menu=(ContextMenuStrip)Field(editor,"brushMenu");
            for(int pass=0;pass<2;pass++){
                int stage=0;bool done=false;Exception failure=null;
                using(var timer=new System.Windows.Forms.Timer{Interval=45}){
                    timer.Tick+=delegate{
                        IntPtr h=GetActiveWindow();
                        if(GetDlgItem(h,712)==IntPtr.Zero)return;
                        try{
                            if(stage++==0)return; // allow the mixer to finish its first layout
                            if(pass==0 && stage<=17){
                                int slot=((stage-2)*7+1)%16; // start at the second slot, cross both rows
                                var child=WindowFromPoint(CellCenter(h,slot));
                                if(!(Control.FromHandle(child) is Button))throw new Exception("Custom swatch is not clickable: "+slot);
                                Press(child);
                                Color color=Color.FromArgb(19+slot*9,55+slot*4,237-slot*7);
                                saved[slot]=color;Mix(h,color);Press(GetDlgItem(h,712));return;
                            }
                            if(pass==0 && stage==18){
                                Press(WindowFromPoint(CellCenter(h,15)));
                                saved[15]=Color.White;Mix(h,Color.White);Press(GetDlgItem(h,712));return;
                            }
                            if(pass==1 && stage<7)return;
                            if(pass==1 && stage==7){
                                Native.DwmFlush();
                                for(int i=0;i<16;i++){
                                    using(var pixel=Native.GrabScreen(new Rectangle(CellCenter(h,i),new Size(1,1))))
                                        if(pixel.GetPixel(0,0).ToArgb()!=saved[i].ToArgb())throw new Exception("Reopened visible swatch differs: "+i+" display="+pixel.GetPixel(0,0)+" expected="+saved[i]+" stored="+reopenedColor(storage,i)+" mask="+storage.PaletteMask);
                                }
                                Press(WindowFromPoint(CellCenter(h,9)));
                                Mix(h,Color.Magenta);Press(GetDlgItem(h,712));
                            }
                            timer.Stop();Press(GetDlgItem(h,pass==0?1:2));done=true;
                        }catch(Exception e){failure=e;timer.Stop();Press(GetDlgItem(h,2));done=true;}
                    };
                    timer.Start();menu.Items[4].PerformClick();Until(()=>done);
                    if(failure!=null)throw failure;
                }
            }
            var reopened=new ShotStorage(root,root);
            for(int i=0;i<16;i++)
                if(reopened.Palette[i]!=ColorTranslator.ToWin32(saved[i]))throw new Exception("Wrong saved destination: "+i);
            Require(reopened.PaletteMask==65535,"all 16 individually selected slots, including white, persist; cancel preserves them");
        }
        System.IO.File.Delete(System.IO.Path.Combine(root,"settings.txt"));
        System.IO.Directory.Delete(root,false);
    }
    static void MouseAt(Control c,int msg,int x,int y,int buttons){
        SendMessage(c.Handle,msg,new IntPtr(buttons),new IntPtr((y<<16)|(x&65535)));
    }
    static void Drag(Control c,Point a,Point b){
        MouseAt(c,0x201,a.X,a.Y,1);MouseAt(c,0x200,b.X,b.Y,1);MouseAt(c,0x202,b.X,b.Y,0);
    }
    static void SelectWidth(CaptureOverlay editor, int width){
        ((Button)Field(editor,"sizeButton")).PerformClick();
        var menu=(ToolStripDropDown)Field(editor,"sizeMenu");
        var picker=(StrokeWidthPanel)((ToolStripControlHost)menu.Items[0]).Control;
        var slider=(TrackBar)Field(picker,"slider");
        slider.Value=width-1;
        SendMessage(slider.Handle,0x100,new IntPtr((int)Keys.Right),IntPtr.Zero);
        SendMessage(slider.Handle,0x101,new IntPtr((int)Keys.Right),IntPtr.Zero);
        Require(slider.Value==width,"size control updates during adjustment");
        var sample=(Panel)Field(picker,"sample");
        using(var preview=new Bitmap(sample.Width,sample.Height)){
            sample.DrawToBitmap(preview,sample.ClientRectangle);
            int solid=0;
            for(int y=0;y<preview.Height;y++){
                Color a=preview.GetPixel(preview.Width/2,y),b=sample.BackColor;
                if(Math.Abs(a.R-b.R)+Math.Abs(a.G-b.G)+Math.Abs(a.B-b.B)>28)solid++;
            }
            Require(Math.Abs(solid-width)<=1,"preview width "+solid+"px for "+width+"px tool");
        }
        menu.Close();Application.DoEvents();
    }
    static void StrokeWidths(){
        string profile=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"FrameCut-width-"+Guid.NewGuid().ToString("N"));
        var storage=new ShotStorage(profile,profile);
        var area=new Rectangle(110,110,620,420);
        using(var shot=new Bitmap(area.Width,area.Height)){
            using(var pattern=new Bitmap(2,2)){
                pattern.SetPixel(0,0,Color.White);pattern.SetPixel(1,1,Color.White);
                pattern.SetPixel(0,1,Color.Black);pattern.SetPixel(1,0,Color.Black);
                using(var g=Graphics.FromImage(shot))using(var tiles=new System.Drawing.TextureBrush(pattern))g.FillRectangle(tiles,0,0,shot.Width,shot.Height);
            }
            using(var editor=new CaptureOverlay((Bitmap)shot.Clone(),area,storage)){
                editor.Show();Application.DoEvents();Drag(editor,new Point(30,40),new Point(520,320));
                SelectWidth(editor,17);Drag(editor,new Point(70,100),new Point(230,100));
                var menu=(ContextMenuStrip)Field(editor,"brushMenu");
                menu.Items[5].PerformClick();SelectWidth(editor,42);
                Drag(editor,new Point(70,217),new Point(230,217));
                editor.Run(Command.SaveCapture);
                using(var result=editor.Result.Image){
                    for(int k=0;k<2;k++){
                        int x=150,center=k==0?100:217,covered=0;
                        for(int y=center-45;y<=center+45;y++){
                            Color c=result.GetPixel(x-30,y-40);
                            if(k==0 ? c.R-c.G>48 : c.R>12 && c.R<243)covered++;
                        }
                        int expected=k==0?17:42;
                        Require(Math.Abs(covered-expected)<=1,"exported "+(k==0?"brush":"mosaic")+" width "+covered+"px");
                    }
                }
            }
        }
        var loaded=new ShotStorage(profile,profile);
        Require(loaded.BrushWidth==17 && loaded.MosaicWidth==42,"independent widths persist after reopening");
        System.IO.File.Delete(System.IO.Path.Combine(profile,"settings.txt"));System.IO.Directory.Delete(profile,false);
    }
    static void Recognition(){
        using(var form=new WindowHolder{Window=new System.Windows.Window{Left=125,Top=125,Width=660,Height=390,WindowStartupLocation=System.Windows.WindowStartupLocation.Manual,Topmost=true}}){
            var win=form.Window;
            var grid=new System.Windows.Controls.Grid();
            var group=new System.Windows.Controls.GroupBox{Header="Tools",Width=420,Height=240,HorizontalAlignment=System.Windows.HorizontalAlignment.Center,VerticalAlignment=System.Windows.VerticalAlignment.Center};
            var button=new System.Windows.Controls.Button{Content="Example",Width=140,Height=56};
            group.Content=button;grid.Children.Add(group);win.Content=grid;win.Show();win.UpdateLayout();Present();
            var origin=button.PointToScreen(new System.Windows.Point(0,0));var bottom=button.PointToScreen(new System.Windows.Point(button.ActualWidth,button.ActualHeight));
            Rectangle expected=Rectangle.FromLTRB((int)origin.X,(int)origin.Y,(int)bottom.X,(int)bottom.Y);
            Point at=new Point(expected.Left+expected.Width/2,expected.Top+expected.Height/2);
            var bounds=Screen.FromPoint(at).Bounds;var local=new Point(at.X-bounds.X,at.Y-bounds.Y);
            using(var overlay=new Form()){IntPtr handle=overlay.Handle;
                Rectangle observed=Rectangle.Empty;WindowRegions regions=null;
                using(regions=new WindowRegions(bounds,overlay,()=>observed=regions.At(local))){
                    regions.At(local);
                    Until(()=>Math.Abs(observed.Width-expected.Width)<3 && Math.Abs(observed.Height-expected.Height)<3);
                    Require(true,"windowless WPF button refined under pointer");
                    var parent=regions.Step(local,observed,1);
                    Require(parent.Contains(observed)&&parent!=observed,"wheel selects larger enclosing region");
                    Require(regions.Step(local,parent,-1)==observed,"wheel returns to the original child");
                }
            }
        }
        using(var canvas=new Bitmap(640,420)){using(var g=Graphics.FromImage(canvas)){
            g.Clear(Color.FromArgb(28,30,32));g.FillRectangle(Brushes.SlateGray,80,80,360,230);g.FillRectangle(Brushes.AliceBlue,114,118,156,80);
        }
        var pixels=new VisualRegions(canvas);var hit=pixels.At(new Point(175,145),new Rectangle(Point.Empty,canvas.Size));
        Require(hit==new Rectangle(114,118,156,80),"inner painted card on a windowless canvas");
        Require(pixels.At(new Point(490,320),new Rectangle(Point.Empty,canvas.Size)).IsEmpty,"no phantom rectangle on blank canvas");
        }
    }
    sealed class WindowHolder:IDisposable {public System.Windows.Window Window;public void Dispose(){Window.Close();}}
    [STAThread] public static int Main(string[] args){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try {
            GifColorTest.Run();
            if(Environment.GetEnvironmentVariable("FRAMECUT_GIF_ONLY")=="1")return 0;
            if(Environment.GetEnvironmentVariable("FRAMECUT_LONG_RECORD_TEST")=="1" || Environment.GetEnvironmentVariable("FRAMECUT_RECORD_ONLY")=="1"){RecordingTest.Run();return 0;}
            CaptureShortcutTest.Run();
            if(Environment.GetEnvironmentVariable("FRAMECUT_SHORTCUT_ONLY")=="1")return 0;
            RecordingTest.Run();
            FavoriteImageTest.Run();
            LibraryTest.Run();
            ShelfTest.Run();
            Palette();
            Recognition();
            StrokeWidths();
            return Zoom() + Corner() + RapidZoom();
        } catch(Exception e) {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}

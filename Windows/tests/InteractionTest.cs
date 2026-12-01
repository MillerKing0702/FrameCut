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
    static Color FirstSlot(IntPtr dialog){
        Rect r;GetWindowRect(GetDlgItem(dialog,721),out r);
        using(var pixel=Native.GrabScreen(new Rectangle(r.l+(r.r-r.l)/16,r.t+(r.b-r.t)/4,1,1)))return pixel.GetPixel(0,0);
    }
    static void Palette(){
        string root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"FrameCut-color-"+Guid.NewGuid().ToString("N"));
        var storage=new ShotStorage(root,root);
        var area=new Rectangle(110,110,600,480);
        using(var editor=new CaptureOverlay(new Bitmap(area.Width,area.Height),area,storage)){
            editor.Show();Application.DoEvents();
            var menu=(ContextMenuStrip)Field(editor,"brushMenu");
            for(int pass=0;pass<2;pass++){
                int stage=0;bool done=false;Color slot=Color.Empty;
                using(var timer=new System.Windows.Forms.Timer{Interval=80}){
                    timer.Tick+=delegate{
                        IntPtr h=GetActiveWindow();
                        if(GetDlgItem(h,712)==IntPtr.Zero)return;
                        if(pass==0 && stage++==0){
                            SetWindowText(GetDlgItem(h,706),"42");SetWindowText(GetDlgItem(h,707),"120");SetWindowText(GetDlgItem(h,708),"179");
                            SendMessage(GetDlgItem(h,712),0xf5,IntPtr.Zero,IntPtr.Zero);return;
                        }
                        if(pass==1 && stage++==0)return;Native.DwmFlush();slot=FirstSlot(h);timer.Stop();
                        SendMessage(GetDlgItem(h,pass==0?1:2),0xf5,IntPtr.Zero,IntPtr.Zero);done=true;
                    };
                    timer.Start();menu.Items[4].PerformClick();Until(()=>done);
                }
                Require(slot.ToArgb()==Color.FromArgb(42,120,179).ToArgb(),"native swatch visible on "+(pass==0?"Add":"reopen")+" "+slot);
            }
            Require(((Color)Field(editor,"ink")).ToArgb()==Color.FromArgb(42,120,179).ToArgb(),"native picker applied brush");
            Require(new ShotStorage(root,root).Palette[0]==0xb3782a,"swatch persisted to disk");
        }
        System.IO.File.Delete(System.IO.Path.Combine(root,"settings.txt"));
        System.IO.Directory.Delete(root,false);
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
            Palette();
            Recognition();
            return Zoom() + Corner();
        } catch(Exception e) {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }
}

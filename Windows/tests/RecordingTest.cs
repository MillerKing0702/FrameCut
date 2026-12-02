using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using FrameCutDesktop;

internal static class RecordingTest
{
    private static void Require(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS "+message);}
    [DllImport("user32.dll")]private static extern IntPtr SendMessage(IntPtr window,int msg,IntPtr w,IntPtr l);
    private const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
    private static void Pump(int ms){var wait=Stopwatch.StartNew();while(wait.ElapsedMilliseconds<ms){Application.DoEvents();Thread.Sleep(3);}}
    private static object Field(object value,string name){return value.GetType().GetField(name,Private).GetValue(value);}
    private static void ManualFlow(ShotStorage storage,Form scene){
        int before=storage.Favorites.List().Count;
        using(var app=new FrameCutApp(storage,true)){
            var run=typeof(FrameCutApp).GetMethod("Run",Private);
            run.Invoke(app,new object[]{Command.RecordGif});Pump(40);
            var selector=(CaptureOverlay)Field(app,"editor");selector.Run(Command.CancelCapture);Pump(30);
            Require(Field(app,"recording")==null&&storage.Favorites.List().Count==before,"cancelling area selection creates no recording");
            run.Invoke(app,new object[]{Command.RecordGif});Pump(40);selector=(CaptureOverlay)Field(app,"editor");
            Point screen=scene.PointToScreen(new Point(10,10));var p=selector.PointToClient(screen);
            SendMessage(selector.Handle,0x201,(IntPtr)1,(IntPtr)((p.Y<<16)|(p.X&65535)));
            p.Offset(121,79);
            SendMessage(selector.Handle,0x200,(IntPtr)1,(IntPtr)((p.Y<<16)|(p.X&65535)));
            SendMessage(selector.Handle,0x202,IntPtr.Zero,(IntPtr)((p.Y<<16)|(p.X&65535)));
            selector.Run(Command.SaveCapture);Pump(350);
            var active=(RegionRecording)Field(app,"recording");Require(active!=null,"record shortcut and selection confirmation start a live GIF");
            var hud=(Form)Field(app,"hud");
            Require(hud.Visible && !hud.Bounds.IntersectsWith(new Rectangle(screen,new Size(121,79))),"visible stop control outside selected pixels");
            run.Invoke(app,new object[]{Command.StopRecording});
            var wait=Stopwatch.StartNew();while(Field(app,"recording")!=null&&wait.ElapsedMilliseconds<6000)Pump(8);
            Require(active.Output!=null&&storage.Favorites.List().Count==before+1,"manual stop finalizes once and adds a favorite");
            using(var image=Image.FromFile(active.Output))Require(image.Size==new Size(121,79),"manual recording keeps exact drag dimensions");
        }
    }
    internal static void Run(){
        string keep=Environment.GetEnvironmentVariable("FRAMECUT_RECORD_TEST_OUTPUT");
        bool longRun=Environment.GetEnvironmentVariable("FRAMECUT_LONG_RECORD_TEST")=="1";
        string root=keep??Path.Combine(Path.GetTempPath(),"FrameCut-record-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);var storage=new ShotStorage(Path.Combine(root,"profile"),root);
        var prefs=storage.Recording.Copy();prefs.VideoFolder=Path.Combine(root,"video");prefs.GifFolder=Path.Combine(root,"animation");
        prefs.GifMinutes=90;prefs.VideoMinutes=0;
        storage.SaveSettings(storage.Shortcuts,100,root,"zh",true,false,storage.Palette,bubble:false,recording:prefs,shelfSize:new Size(900,710));
        var loaded=new ShotStorage(storage.DataFolder,root);
        Require(loaded.Recording.VideoMinutes==0 && loaded.Recording.GifMinutes==90 && loaded.ShelfSize==new Size(900,710),"shelf dimensions, independent recording paths and limits persist");
        loaded.SaveSettings(loaded.Shortcuts,100,root,"zh",true,false,loaded.Palette,bubble:false,shelfEnabled:false,shelfTuck:false,shelfTargets:false);
        using(var standalone=new FrameCutApp(loaded,true)){
            var can=typeof(FrameCutApp).GetMethod("CanRun",Private);
            Require(!(bool)can.Invoke(standalone,new object[]{Command.Collect}) && (bool)can.Invoke(standalone,new object[]{Command.RecordVideo})
                && (bool)can.Invoke(standalone,new object[]{Command.Capture}),"disabled shelf leaves capture/video available and releases the shelf shortcut");
        }
        using(var panel=new TransferPanel(storage,SystemIcons.Application,delegate{})){
            var work=new Rectangle(0,0,700,570);
            ShelfSizing.Apply(panel,new Size(5000,5000),work);Require(work.Contains(panel.Bounds),"large shelf stays inside the work area");
            ShelfSizing.Apply(panel,new Size(3,2),work);Require(panel.Size==panel.MinimumSize,"shelf minimum is enforced");
        }
        // Only a controlled synthetic window is recorded; the test output contains colored bands and a moving square.
        using(var scene=new Form{FormBorderStyle=FormBorderStyle.None,TopMost=true,ShowInTaskbar=false,
                StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(160,180,400,260),BackColor=Color.Navy}){
            int phase=0;
            scene.Paint+=delegate(object sender,PaintEventArgs e){
                e.Graphics.Clear(Color.RoyalBlue);e.Graphics.FillRectangle(Brushes.OrangeRed,0,0,scene.ClientSize.Width,90);
                e.Graphics.FillRectangle(Brushes.Lime,32+phase%118,95,12,16);
            };
            scene.Show();scene.Update();Application.DoEvents();Thread.Sleep(200);Native.DwmFlush();
            ManualFlow(storage,scene);
            foreach(string name in new[]{"even","odd","gif"}){
                bool gif=name=="gif";Size size=name=="even"?new Size(160,100):new Size(161,101);
                Rectangle area=new Rectangle(scene.PointToScreen(new Point(14,28)),size);
                using(var done=new ManualResetEvent(false))
                using(var rec=new RegionRecording(storage,area,gif,()=>done.Set(),
                    TimeSpan.FromSeconds(gif&&longRun?65.4:2.4))){
                    rec.Start();var timer=Stopwatch.StartNew();
                    while(!done.WaitOne(0)&&timer.Elapsed.TotalSeconds<(longRun?78:15)){
                        if((int)(timer.ElapsedMilliseconds/80)!=phase){phase=(int)(timer.ElapsedMilliseconds/80);scene.Invalidate();}
                        Application.DoEvents();Thread.Sleep(5);
                    }
                    if(!done.WaitOne(0))rec.Stop();
                    rec.Wait();
                    if(rec.Error!=null)throw new Exception("Recording failed ("+name+"): "+rec.Error);
                    Require(rec.Output!=null && File.Exists(rec.Output) && new FileInfo(rec.Output).Length>100,
                        name+" recorded ("+rec.Format+")");
                    Require(storage.Favorites.List().Any(f=>f.Value==rec.Output),"completed recording automatically favorited");
                    if(keep!=null)File.WriteAllText(Path.Combine(root,name+".path"),rec.Output);
                    if(!gif){
                        var job=System.Threading.Tasks.Task.Run(async delegate{
                            using(var clip=await GifClipExport.Open(rec.Output))
                                return await clip.Save(storage,TimeSpan.FromSeconds(.4),TimeSpan.FromSeconds(1.4),null,CancellationToken.None);
                        });
                        var wait=Stopwatch.StartNew();
                        while(!job.IsCompleted && wait.ElapsedMilliseconds<30000){Application.DoEvents();Thread.Sleep(4);}
                        if(!job.IsCompleted)throw new Exception("Video clip GIF conversion timed out");
                        string result=job.GetAwaiter().GetResult();
                        using(var decoded=Image.FromFile(result))Require(decoded.Size==size && storage.Favorites.List().Any(x=>x.Value==result),
                            "one-second GIF excerpt from "+rec.Format+" preserves size and is favorited");
                        if(keep!=null)File.WriteAllText(Path.Combine(root,name+"-clip.path"),result);
                    }
                }
            }
        }
        RecordingFrameTest.Run(storage,keep);
        if(keep==null){
            foreach(string f in Directory.GetFiles(root,"*",SearchOption.AllDirectories))File.Delete(f);
            foreach(string d in Directory.GetDirectories(root,"*",SearchOption.AllDirectories).OrderByDescending(x=>x.Length))Directory.Delete(d,false);
            Directory.Delete(root,false);
        }
    }
}

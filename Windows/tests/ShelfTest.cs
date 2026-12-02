using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using FrameCutDesktop;

internal static class ShelfTest
{
    private static void Check(bool pass,string name){if(!pass)throw new Exception(name);Console.WriteLine("PASS "+name);}
    private static object Field(object o,string name){return o.GetType().GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(o);}
    private static void Pump(int ms){var sw=Stopwatch.StartNew();while(sw.ElapsedMilliseconds<ms){Application.DoEvents();Thread.Sleep(3);}}
    [DllImport("user32.dll")]private static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(IntPtr w,out uint p);
    [DllImport("user32.dll")]private static extern void mouse_event(uint flags,uint dx,uint dy,uint value,UIntPtr extra);
    [DllImport("user32.dll")]private static extern IntPtr SendMessage(IntPtr w,int m,IntPtr a,IntPtr b);
    private static bool TestWindow(Point p){uint id;GetWindowThreadProcessId(WindowFromPoint(p),out id);return id==Process.GetCurrentProcess().Id;}
    private static void Drag(Point from,Point to){
        if(!TestWindow(from)||!TestWindow(to))throw new Exception("Test drop surface is obscured");
        var saved=Cursor.Position;bool done=false;
        var driver=new Thread(delegate(){
            try{
                Cursor.Position=from;Thread.Sleep(50);mouse_event(2,0,0,0,UIntPtr.Zero);
                for(int i=1;i<=16;i++){Cursor.Position=new Point(from.X+(to.X-from.X)*i/16,from.Y+(to.Y-from.Y)*i/16);Thread.Sleep(16);}
                Thread.Sleep(120);
            }finally{mouse_event(4,0,0,0,UIntPtr.Zero);Thread.Sleep(60);done=true;}
        });
        driver.Start();
        var watch=Stopwatch.StartNew();while(!done&&watch.ElapsedMilliseconds<6000){Application.DoEvents();Thread.Sleep(2);}
        driver.Join();Cursor.Position=saved;Pump(80);
    }

    private static void DropOnBottom(TransferPanel panel,ListView list,string contents){
        var row=list.Items.Cast<ListViewItem>().Single(i=>((Favorite)i.Tag).Value==contents);
        row.EnsureVisible();Point from=list.PointToScreen(new Point(54,row.Bounds.Top+row.Bounds.Height/2));
        Point destination=Point.Empty,saved=Cursor.Position;
        using(var ready=new ManualResetEvent(false))
        using(var timer=new System.Windows.Forms.Timer{Interval=35}){
            bool viewed=false;int finished=0;
            timer.Tick+=delegate{
                var strip=Application.OpenForms.OfType<DropStrip>().FirstOrDefault();
                if(strip!=null&&!ready.WaitOne(0)){
                    var bar=strip.Controls.OfType<FlowLayoutPanel>().Single();
                    var button=bar.Controls.OfType<Button>().Last();
                    destination=button.PointToScreen(new Point(button.Width/2,button.Height/2));ready.Set();
                }
                var preview=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Controls.OfType<TextBox>().Any(t=>t.Text==contents));
                if(preview!=null){viewed=true;preview.Close();}
            };
            timer.Start();
            var driver=new Thread(delegate(){
                try{
                    if(!TestWindow(from))return;
                    Cursor.Position=from;Thread.Sleep(50);mouse_event(2,0,0,0,UIntPtr.Zero);
                    Cursor.Position=new Point(from.X+20,from.Y+3);
                    if(!ready.WaitOne(2500))return;
                    Cursor.Position=destination;Thread.Sleep(180);
                }finally{mouse_event(4,0,0,0,UIntPtr.Zero);Interlocked.Exchange(ref finished,1);}
            });
            driver.Start();var deadline=Stopwatch.StartNew();
            while((Interlocked.CompareExchange(ref finished,0,0)==0||!viewed)&&deadline.ElapsedMilliseconds<4500)Pump(10);
            driver.Join();Cursor.Position=saved;
            Check(viewed,"actual screen-bottom drop target opens the selected text");
        }
    }
    private static void CaptureExtras(ShotStorage storage){
        var area=new Rectangle(150,160,640,400);
        using(var frame=new Bitmap(area.Width,area.Height))using(var editor=new CaptureOverlay((Bitmap)frame.Clone(),area,storage)){
            editor.Show();Pump(50);
            Action<int,int,int,int> mouse=(m,x,y,flags)=>SendMessage(editor.Handle,m,(IntPtr)flags,(IntPtr)((y<<16)|x));
            mouse(0x201,50,55,1);mouse(0x200,235,185,1);mouse(0x202,235,185,0);
            Rectangle rect=(Rectangle)Field(editor,"selection");
            mouse(0x201,rect.Right-1,rect.Bottom-1,1);mouse(0x200,rect.Right+8,rect.Bottom+8,1);
            Check(!((Rectangle)Field(editor,"lens")).IsEmpty,"magnifier follows a dragged corner");
            mouse(0x202,rect.Right+8,rect.Bottom+8,0);
            Check(((Rectangle)Field(editor,"lens")).IsEmpty,"magnifier disappears on mouse release");
            var key=typeof(CaptureOverlay).GetMethod("ProcessCmdKey",BindingFlags.NonPublic|BindingFlags.Instance);
            var before=(Rectangle)Field(editor,"selection");var msg=new Message();
            key.Invoke(editor,new object[]{msg,Keys.Right});key.Invoke(editor,new object[]{msg,Keys.Shift|Keys.Down});
            var after=(Rectangle)Field(editor,"selection");
            Check(after.X==before.X+1&&after.Height==before.Height+1,"one-pixel move and resize");
            editor.Close();
        }
        using(var img=new Bitmap(80,45)){
            using(var g=Graphics.FromImage(img))g.Clear(Color.SeaGreen);
            var data=new DataObject();data.SetImage(img);
            using(var read=FrameCutApp.ClipboardBitmap(data))Check(read.Size==img.Size&&read.GetPixel(0,0).ToArgb()==Color.SeaGreen.ToArgb(),"clipboard image decoded independently");
        }
        using(var under=new Form{FormBorderStyle=FormBorderStyle.None,TopMost=true,StartPosition=FormStartPosition.Manual,Bounds=area,BackColor=Color.Black})
        using(var image=new Bitmap(120,80)){
            using(var g=Graphics.FromImage(image))g.Clear(Color.White);
            under.Show();var bounds=new Rectangle(area.Left+80,area.Top+85,120,80);
            using(var pin=new PinnedShot((Bitmap)image.Clone(),bounds,delegate{},delegate{})){
                pin.Show();Pump(200);
                var opacity=pin.ContextMenuStrip.Items.OfType<ToolStripMenuItem>().First(i=>i.DropDownItems.Count>0);
                opacity.DropDownItems.Cast<ToolStripMenuItem>().Single(i=>i.Text=="50%").PerformClick();Native.DwmFlush();
                Point middle=new Point(bounds.Left+50,bounds.Top+40);
                using(var pixel=Native.GrabScreen(new Rectangle(middle,new Size(1,1))))
                    Check(Math.Abs(pixel.GetPixel(0,0).R-127)<5,"50% opacity is composited over the underlying window");
                pin.SetPassThrough(true);Check(WindowFromPoint(middle)!=pin.Handle,"click-through hits the underlying window");
                pin.SetPassThrough(false);Check(WindowFromPoint(middle)==pin.Handle,"tray recovery makes pin interactive again");
            }
        }
    }

    private static void RecaptureAndPin(ShotStorage storage){
        var area=new Rectangle(220,180,140,100);
        using(var source=new Form{StartPosition=FormStartPosition.Manual,FormBorderStyle=FormBorderStyle.None,
            Bounds=Rectangle.Inflate(area,50,50),TopMost=true,BackColor=Color.Chocolate}){
            source.Show();Pump(160);
            using(var app=new FrameCutApp(storage,true)){
                var flags=BindingFlags.NonPublic|BindingFlags.Instance;
                var complete=typeof(FrameCutApp).GetMethod("CompleteCapture",flags);
                complete.Invoke(app,new object[]{new CaptureResult(new Bitmap(area.Width,area.Height),CaptureAction.Save,area)});
                source.BackColor=Color.SteelBlue;source.Refresh();Pump(80);
                typeof(FrameCutApp).GetMethod("RepeatCapture",flags).Invoke(app,null);
                var latest=storage.List()[0];
                using(var img=ShotStorage.Read(latest.Path)){
                    Check(img.Size==area.Size&&img.GetPixel(70,50).ToArgb()==Color.SteelBlue.ToArgb(),"recapture reads fresh pixels at the same desktop coordinates");
                }
                using(var viewer=new HistoryViewer(new[]{latest},0,area,x=>typeof(FrameCutApp).GetMethod("PinFromHistory",flags).Invoke(app,new object[]{x}),delegate{})){
                    viewer.Show();Pump(50);
                    var buttons=((FlowLayoutPanel)Field(viewer,"controls")).Controls.OfType<Button>();
                    buttons.Single(b=>b.Text==Words.Pick("贴到屏幕","Pin to screen")).PerformClick();
                    var pins=(List<PinnedShot>)Field(app,"pins");
                    Check(pins.Count==1 && pins[0].Visible,"history preview pins the saved image");
                    typeof(FrameCutApp).GetMethod("TogglePins",flags).Invoke(app,null);var original=pins[0].Bounds;
                    Check(!pins[0].Visible,"temporarily hide pins");
                    typeof(FrameCutApp).GetMethod("TogglePins",flags).Invoke(app,null);
                    Check(pins[0].Visible && pins[0].Bounds==original,"restore pin at its prior size and location");pins[0].Close();
                }
            }
        }
    }
    internal static void Run(){
        string root=Path.Combine(Path.GetTempPath(),"FrameCut-shelf-test-"+Guid.NewGuid().ToString("N"));
        string profile=Path.Combine(root,"profile");Directory.CreateDirectory(root);
        string file=Path.Combine(root,"example with spaces.bin");File.WriteAllBytes(file,new byte[]{1,2,3});
        string folder=Directory.CreateDirectory(Path.Combine(root,"folder")).FullName;
        var storage=new ShotStorage(profile,root);
        var favorites=storage.Favorites;
        var data=new DataObject();data.SetData(DataFormats.FileDrop,new[]{file,folder});
        Favorite[] entries=favorites.ReadDrop(data);favorites.Change(entries,true);favorites.Change(entries,true);
        var text=new Favorite(FavoriteKind.Text,"two lines\n第二行");favorites.Change(new[]{text},true);
        var paths=new Favorites(profile).List();
        Check(paths.Count==3 && paths.Any(x=>x.Kind==FavoriteKind.Folder&&x.Value==folder),"files, folder, multiline text, deduplication and persistence");
        Check(paths.First(x=>x.Kind==FavoriteKind.Folder).DragData().GetFileDropList()[0]==folder &&
            text.DragData().GetText()==text.Value,"folder CF_HDROP and Unicode text drag formats");
        Check(!Directory.EnumerateFiles(profile,"*.bin",SearchOption.AllDirectories).Any(),"no file contents copied into favorites");
        var old=storage.Shortcuts;storage.SaveSettings(old,1,root,"zh",true,false,storage.Palette,bubble:false);
        using(var sample=new Bitmap(42,34)){
            var protectedShot=storage.Save(sample);
            favorites.Change(new[]{Favorite.FromPath(protectedShot.Path)},true);
            var middle=storage.Save(sample);var latest=storage.Save(sample);
            Check(File.Exists(protectedShot.Path)&&!File.Exists(middle.Path)&&File.Exists(latest.Path),"favorite history survives automatic pruning");
        }
        var restored=new ShotStorage(profile,root);
        Check(!restored.ShowBubble && restored.Shortcuts[Command.RepeatCapture].Count==3,"bubble preference and recapture shortcut");
        string pdf=Path.Combine(root,"example.pdf");
        using(var panel=new TransferPanel(storage,SystemIcons.Application,delegate{}))
        using(var window=new Form{Text="Local drop receiver",TopMost=true,Bounds=new Rectangle(40,100,300,300),StartPosition=FormStartPosition.Manual})
        using(var source=new Button{Text="Test source",Dock=DockStyle.Top,Height=52,AllowDrop=true}){
            var options=ShellTargets.For(new Favorite(FavoriteKind.File,pdf),panel);
            Console.WriteLine("PDF associations: "+string.Join(", ",options.Select(x=>x.Label)));
            Check(options.Count>=2 && ShellTargets.For(Favorite.FromPath(folder),panel).Count==1,"system open-with choices and folder target");
            panel.Location=new Point(360,100);panel.Show();window.Controls.Add(source);window.Show();Pump(280);
            var list=(ListView)Field(panel,"favorites");
            var payload=new DataObject();payload.SetText("actual OLE shelf text");
            source.MouseDown+=delegate(object s,MouseEventArgs e){if(e.Button==MouseButtons.Left)source.DoDragDrop(payload,DragDropEffects.Copy);};
            string received=null;bool accepts=true;
            source.DragEnter+=delegate(object s,DragEventArgs e){e.Effect=accepts?DragDropEffects.Copy:DragDropEffects.None;};
            source.DragDrop+=delegate(object s,DragEventArgs e){received=favorites.ReadDrop(e.Data)[0].Value;};
            Point target=source.PointToScreen(new Point(80,20));
            Drag(target,list.PointToScreen(new Point(65,90)));
            Check(favorites.List().Any(f=>f.Value=="actual OLE shelf text"),"real OLE drop into favorites");
            var row=list.Items.Cast<ListViewItem>().Single(i=>((Favorite)i.Tag).Value==file);
            row.EnsureVisible();Point start=list.PointToScreen(new Point(40,row.Bounds.Top+row.Bounds.Height/2));
            Drag(start,target);
            Check(received==file && File.Exists(file),"drag-out sends the original path to a different drop target");
            accepts=false;received=null;Drag(start,target);
            Check(received==null && favorites.List().Any(f=>f.Value==file),"rejected drop leaves the favorite and original intact");
            var tabs=(GlassSwitch)Field(panel,"tabs");tabs.Choose(2);Pump(60);
            ((Button)Field(panel,"write")).PerformClick();
            var note=(TextNoteWindow)Field(panel,"note");note.Location=new Point(400,220);Pump(70);
            var composer=note.Composer;var input=(TextBox)Field(composer,"input");
            input.Text="One 一帧\r\nTwo 🌱";
            var dragButton=LibraryTest.AllButtons(composer).Single(b=>b.Text==Words.Pick("拖出文字","Drag text"));
            Point gripPoint=dragButton.PointToScreen(new Point(dragButton.Width/2,dragButton.Height/2));
            accepts=true;received=null;Drag(gripPoint,target);
            Check(received==input.Text,"draft drags directly into another window without saving");
            accepts=false;received=null;Drag(gripPoint,target);
            Check(received==null && input.Text=="One 一帧\r\nTwo 🌱","rejected text drag keeps the draft");
            note.Close();panel.Show();tabs.Choose(0);Pump(50);
            DropOnBottom(panel,list,"actual OLE shelf text");
            // Browser-style transfer: the source offers only a Unicode data URI, then the same item is dragged back out.
            using(var icon=new Bitmap(33,23))using(var bytes=new MemoryStream()){
                using(var g=Graphics.FromImage(icon))g.Clear(Color.Coral);
                icon.Save(bytes,System.Drawing.Imaging.ImageFormat.Png);byte[] originalImage=bytes.ToArray();
                payload=new DataObject();payload.SetText("data:image/png;base64,"+Convert.ToBase64String(originalImage));
                Drag(target,list.PointToScreen(new Point(65,40)));
                var imageRow=list.Items.Cast<ListViewItem>().First(i=>((Favorite)i.Tag).IsImage &&
                    Path.GetDirectoryName(((Favorite)i.Tag).Value)==Path.Combine(profile,"FavoriteImages"));
                imageRow.EnsureVisible();accepts=true;received=null;
                Drag(list.PointToScreen(new Point(45,imageRow.Bounds.Top+imageRow.Bounds.Height/2)),target);
                Check(received!=null && File.ReadAllBytes(received).SequenceEqual(originalImage),"browser image OLE in, original PNG file out");
            }
            favorites.Change(new[]{Favorite.FromPath(file)},false);
            Check(File.Exists(file),"unfavorite preserves original file");
        }
        CaptureExtras(storage);
        RecaptureAndPin(storage);
        // Only remove files inside our newly-created fixture.
        foreach(var path in Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories))File.Delete(path);
        foreach(var path in Directory.EnumerateDirectories(root,"*",SearchOption.AllDirectories).OrderByDescending(x=>x.Length))Directory.Delete(path,false);
        Directory.Delete(root,false);
    }
}

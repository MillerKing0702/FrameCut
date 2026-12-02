using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using FrameCutDesktop;

internal static class LibraryTest
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr h,int m,IntPtr wp,IntPtr lp);
    private const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    private static T Field<T>(object o,string name){return (T)o.GetType().GetField(name,Private).GetValue(o);}
    private static void Pump(int ms){var watch=Stopwatch.StartNew();while(watch.ElapsedMilliseconds<ms){Application.DoEvents();Thread.Sleep(3);}}
    private static void Check(bool ok,string what){if(!ok)throw new Exception(what);Console.WriteLine("PASS "+what);}
    private static void Picture(Form form,string name){
        string folder=Environment.GetEnvironmentVariable("FRAMECUT_UI_PREVIEWS");if(string.IsNullOrEmpty(folder))return;
        Directory.CreateDirectory(folder);form.TopMost=true;form.BringToFront();form.Activate();Pump(220);Native.DwmFlush();
        using(var image=Native.GrabScreen(form.RectangleToScreen(form.ClientRectangle)))image.Save(Path.Combine(folder,name+".png"),ImageFormat.Png);
    }
    private static void CheckBrandArtwork(){
        using(var stream=typeof(LibraryTest).Assembly.GetManifestResourceStream("FrameCut.ico"))
        using(var original=new Icon(stream,128,128))
        using(var reference=original.ToBitmap())
        using(var badge=new BrandIcon{Size=reference.Size})
        using(var actual=new Bitmap(reference.Width,reference.Height)){
            badge.DrawToBitmap(actual,badge.ClientRectangle);
            int opaque=0,match=0;
            for(int y=0;y<actual.Height;y++)for(int x=0;x<actual.Width;x++){
                Color a=actual.GetPixel(x,y),b=reference.GetPixel(x,y);
                if(b.A!=255)continue;
                opaque++;
                if(Math.Abs(a.R-b.R)+Math.Abs(a.G-b.G)+Math.Abs(a.B-b.B)<6)match++;
            }
            Check(opaque>1000 && match>=opaque*.99,"brand badge matches embedded original icon artwork");
        }
    }
    private static void ExampleImages(ShotStorage storage){
        for(int i=0;i<6;i++)using(var image=new Bitmap(340,185))using(var g=Graphics.FromImage(image)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var colors=new[]{Color.FromArgb(105,143,177),Color.FromArgb(93,148,147),Color.FromArgb(137,118,170)};
            using(var bg=new LinearGradientBrush(new Rectangle(0,0,340,185),colors[i%3],Color.FromArgb(227,236,246),35f))
                g.FillRectangle(bg,0,0,340,185);
            using(var light=new SolidBrush(Color.FromArgb(125,255,255,255)))g.FillEllipse(light,200-i*12,22,55,55);
            using(var hills=new SolidBrush(Color.FromArgb(180,colors[(i+1)%3])))g.FillPolygon(hills,new[]{new Point(0,118),new Point(90,65+i*8),new Point(191,136),new Point(271,90),new Point(340,115),new Point(340,185),new Point(0,185)});
            storage.Save(image);
        }
    }
    internal static void Run(){
        CheckBrandArtwork();
        string dir=Path.Combine(Path.GetTempPath(),"FrameCut-layout-"+Guid.NewGuid().ToString("N"));
        var storage=new ShotStorage(dir,dir);
        string original=string.Join("\n",Enumerable.Range(1,12).Select(i=>"第 "+i+" 段　可在此处阅读收藏的完整文字，拖动滚动条继续阅读。"))+"\nEND-最后一行";
        var entry=new Favorite(FavoriteKind.Text,original);
        storage.Favorites.Change(new[]{new Favorite(FavoriteKind.Folder,Path.Combine(Path.GetPathRoot(dir),"FrameCut Samples","Projects")),
            new Favorite(FavoriteKind.File,Path.Combine(Path.GetPathRoot(dir),"FrameCut Samples","Design notes.pdf")),entry},true);
        ExampleImages(storage);
        // Start the real UI pair against an isolated profile without starting another system-wide helper.
        storage.SaveSettings(storage.Shortcuts,storage.Limit,dir,"zh",true,false,storage.Palette,bubble:false);
        using(var host=new ShelfHost(Process.GetCurrentProcess().Id,dir,dir))
        using(var app=new FrameCutApp(storage,true)){
            var client=Field<ShelfClient>(app,"shelf");typeof(ShelfClient).GetField("child",Private).SetValue(client,Process.GetCurrentProcess().Id);
            storage.SaveSettings(storage.Shortcuts,storage.Limit,dir,"zh",true,false,storage.Palette,bubble:true);
            client.Send(ShelfCommand.Sync);Pump(70);
            var home=Field<HomeWindow>(app,"home");var gallery=Field<HistoryGallery>(home,"gallery");
            var favPage=Field<LibraryFavorites>(home,"favoritePage");var nav=Field<GlassSwitch>(home,"pages");
            var panel=Field<TransferPanel>(host,"panel");var bubble=Field<EdgeBubble>(host,"bubble");
            home.Location=new Point(85,95);home.Show();Pump(450);
            Check(gallery.Visible&&!favPage.Visible,"home shows history only");Picture(home,"history");
            ((Button)nav.Controls[1]).PerformClick();
            Check(favPage.Visible&&!gallery.Visible&&favPage.Total==3,"favorites replaces history in the same home window");
            var list=Field<ShelfList>(favPage,"list");
            list.Items[0].Selected=true;Pump(60);
            var body=Field<TextBox>(Field<FavoritePreview>(favPage,"preview"),"body");
            Check(body.Visible&&body.WordWrap&&body.Text==FavoritePreview.WindowsLines(original),"wrapped inline home preview retains every line");
            body.Select(body.TextLength,0);body.ScrollToCaret();Check(body.GetCharIndexFromPosition(new Point(4,body.Height-2))>=body.Text.IndexOf("END-"),"last line can scroll into view");
            body.Select(0,0);body.ScrollToCaret();Picture(home,"favorites");
            ((Button)nav.Controls[0]).PerformClick();
            Action summon=delegate{
                home.Show();home.Activate();Pump(50);
                AllButtons(home).Single(b=>b.Text==Words.Pick("中转站","Shelf")).PerformClick();Pump(80);
                Check(panel.Visible&&panel.WindowState==FormWindowState.Normal,"home button summons shelf");
            };
            summon();panel.Close();Check(!panel.Visible&&!panel.IsDisposed,"close preserves shelf host");
            summon();panel.WindowState=FormWindowState.Minimized;summon();
            var picks=Field<ShelfList>(panel,"favorites");picks.Items[0].Selected=true;Pump(60);
            Check(Field<TextBox>(Field<FavoritePreview>(panel,"preview"),"body").Text==FavoritePreview.WindowsLines(original),"shelf inline preview preserves full text");
            Picture(panel,"shelf");
            var shelfTabs=Field<GlassSwitch>(panel,"tabs");
            shelfTabs.Choose(2);Pump(30);
            Field<Button>(panel,"write").PerformClick();Pump(35);
            var note=Field<TextNoteWindow>(panel,"note");var composer=note.Composer;
            var input=Field<TextBox>(composer,"input");
            var saveText=AllButtons(composer).Single(b=>b.Text==Words.Pick("收藏","Favorite"));
            input.Text="  \r\n";Check(composer.Visible&&!saveText.Enabled,"empty text actions remain disabled");
            string draft="  Hello 一帧 🌿\r\n  Second line  ";
            input.Text=draft;shelfTabs.Choose(1);shelfTabs.Choose(2);Pump(30);
            Check(input.Text==draft&&saveText.Enabled,"switching tabs preserves the exact draft");
            saveText.PerformClick();saveText.PerformClick();
            var stored=storage.Favorites.List().Single(f=>f.Value==draft);
            Check(stored.Kind==FavoriteKind.Text&&stored.DragData().GetText(TextDataFormat.UnicodeText)==draft,"repeated save keeps one full Unicode text favorite and drag payload");
            var oldCursor=Cursor.Position;
            using(var backdrop=new Form{FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,TopMost=true,StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(100,100,800,490),BackColor=Color.FromArgb(118,203,192)}){
                backdrop.Show();note.Location=new Point(180,170);note.BringToFront();note.Activate();Pump(140);
                var noteArea=note.Bounds;var textArea=composer.TextBounds;Cursor.Position=new Point(noteArea.Right+5,noteArea.Bottom+5);
                typeof(FrameCutApp).GetMethod("CaptureNow",Private).Invoke(app,null);Pump(45);
                var capture=Field<CaptureOverlay>(app,"editor");var image=Field<Bitmap>(capture,"frame");
                var origin=Screen.FromPoint(Cursor.Position).Bounds.Location;
                int letters=0,chrome=0;
                for(int y=noteArea.Top;y<noteArea.Bottom;y++)for(int x=noteArea.Left;x<noteArea.Right;x++){
                    Color c=image.GetPixel(x-origin.X,y-origin.Y);
                    if(Math.Abs(c.R-118)+Math.Abs(c.G-203)+Math.Abs(c.B-192)<8)continue;
                    if(textArea.Contains(x,y)&&c.G<200&&c.R<=118&&c.B<=192)letters++;
                    else chrome++;
                }
                Check(letters>60&&letters<noteArea.Width*10&&chrome<5,"frozen capture contains glyphs over the desktop with no editor chrome ("+letters+", "+chrome+")");
                var crop=new Rectangle(noteArea.X-origin.X,noteArea.Y-origin.Y,noteArea.Width,noteArea.Height);
                using(var expected=image.Clone(crop,PixelFormat.Format24bppRgb)){
                    typeof(CaptureOverlay).GetField("selection",Private).SetValue(capture,crop);
                    capture.Run(Command.SaveCapture);Pump(100);
                    using(var saved=new Bitmap(storage.List().First().Path)){
                        Check(expected.Size==saved.Size,"saved text screenshot has exact crop size");
                        for(int y=0;y<saved.Height;y++)for(int x=0;x<saved.Width;x++)
                            if(expected.GetPixel(x,y)!=saved.GetPixel(x,y))throw new Exception("Text screenshot changed during export");
                    }
                }
                Check(note.Visible&&input.Text==draft&&note.Bounds==noteArea,"saving screenshot restores the same floating note");
            }
            Cursor.Position=oldCursor;
            storage.SaveSettings(storage.Shortcuts,storage.Limit,dir,"zh",true,false,storage.Palette,bubble:false,shelfEnabled:false);
            client.Disable();Pump(40);
            Check(note.Visible&&!panel.Visible&&!bubble.Visible,"disabling the shelf leaves the existing note on screen");
            typeof(FrameCutApp).GetMethod("CaptureNow",Private).Invoke(app,null);Pump(40);
            Field<CaptureOverlay>(app,"editor").Close();Pump(70);
            Check(note.Visible&&input.Text==draft,"cancelling capture retains note with shelf disabled");
            storage.SaveSettings(storage.Shortcuts,storage.Limit,dir,"zh",true,false,storage.Palette,bubble:true,shelfEnabled:true);
            client.Send(ShelfCommand.Sync);Pump(40);
            SendMessage(note.Handle,0x0112,(IntPtr)0xf060,IntPtr.Zero);Pump(30);
            Check(note.IsDisposed&&storage.Favorites.List().Any(f=>f.Same(stored)),"explicit close removes only the floating draft");
            panel.Show();Field<Button>(panel,"write").PerformClick();var nextNote=Field<TextNoteWindow>(panel,"note");
            SendMessage(nextNote.Handle,0x100,(IntPtr)Keys.Escape,IntPtr.Zero);
            if(!nextNote.IsDisposed){Message esc=Message.Create(nextNote.Handle,0x100,(IntPtr)Keys.Escape,IntPtr.Zero);nextNote.PreProcessMessage(ref esc);}
            Check(nextNote.IsDisposed,"Escape closes the focused floating note");
            storage.Favorites.Change(new[]{stored},false);panel.Show();shelfTabs.Choose(0);
            typeof(FrameCutApp).GetMethod("CaptureNow",Private).Invoke(app,null);Pump(40);
            Check(!bubble.Visible&&!panel.Visible,"capture hides both shelf surfaces");
            Field<CaptureOverlay>(app,"editor").Close();Pump(130);
            Check(bubble.Visible&&panel.Visible,"cancelling capture restores the edge handle and open shelf");
            panel.Close();summon();panel.Close();
            client.Send(ShelfCommand.Locate);Pump(100);Picture(bubble,"edge-expanded");
            var savedPointer=Cursor.Position;Cursor.Position=Screen.FromControl(bubble).WorkingArea.Location+new Size(80,90);bubble.Arm();Pump(2000);
            Check(bubble.Visible&&bubble.Width>=28&&bubble.Width<bubble.Height&&Screen.FromControl(bubble).WorkingArea.Contains(bubble.Bounds),"idle handle remains visible and fully on screen");
            Picture(bubble,"edge-folded");
            Cursor.Position=savedPointer;panel.ShowFavorites();panel.Show();Pump(40);var row=picks.Items.Cast<ListViewItem>().First(r=>((Favorite)r.Tag).Kind==FavoriteKind.File);
            picks.Items[0].Selected=true;row.EnsureVisible();
            int coords=((row.Bounds.Top+row.Bounds.Height/2)<<16)|28;
            Native.PostMessage(picks.Handle,0x204,(IntPtr)2,(IntPtr)coords);
            Native.PostMessage(picks.Handle,0x205,IntPtr.Zero,(IntPtr)coords);Pump(30);
            Check(picks.SelectedItems.Count==1 && picks.SelectedItems[0]==row,"right click targets the row under the pointer");
            picks.ContextMenuStrip.Items[picks.ContextMenuStrip.Items.Count-1].PerformClick();
            Check(storage.Favorites.List().Count==2&&storage.Favorites.List().Any(f=>f.Same(entry)),"right-click menu removes only the selected favorite");
            picks.ContextMenuStrip.Close();client.Send(ShelfCommand.Quit);
        }
        foreach(string f in Directory.GetFiles(dir,"*",SearchOption.AllDirectories))File.Delete(f);
        foreach(string folder in Directory.GetDirectories(dir,"*",SearchOption.AllDirectories).OrderByDescending(x=>x.Length))Directory.Delete(folder,false);
        Directory.Delete(dir,false);
    }
    internal static System.Collections.Generic.IEnumerable<Button> AllButtons(Control root){
        foreach(Control c in root.Controls){if(c is Button)yield return (Button)c;foreach(var b in AllButtons(c))yield return b;}
    }
}

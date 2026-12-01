using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("一帧截图")]
[assembly: AssemblyProduct("FrameCut for Windows")]
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyInformationalVersion("1.2")]
[assembly: AssemblyFileVersion("1.2.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace FrameCutDesktop
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (Startup.HandleConfiguration(args)) return;
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FrameCut");
            string pictures = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),"FrameCut");
            if(args.Length==2 && args[0]=="--shelf"){
                int parent;
                if(!int.TryParse(args[1],out parent))return;
                Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                try{using(var shelf=new ShelfHost(parent,root,pictures))Application.Run(shelf);}
                catch(Exception e){MessageBox.Show(e.Message,"FrameCut");}
                return;
            }
            bool trayOnly = Array.IndexOf(args, "--tray") >= 0;
            bool first;
            using (var instance = new Mutex(true, @"Local\FrameCut.Windows", out first)) {
                if (!first) {
                    if (!trayOnly) Native.PostMessage(new IntPtr(0xffff), ShortcutWindow.OpenMessage, IntPtr.Zero, IntPtr.Zero);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try {
                    var storage = new ShotStorage(root, pictures);
                    Words.Use(storage.Language);
                    using (var context = new FrameCutApp(storage, trayOnly)) {
                        Application.Run(context);
                    }
                } catch (Exception error) {
                    MessageBox.Show(Words.Pick("一帧截图无法运行。", "FrameCut could not start.") + Environment.NewLine + error.Message, Words.Pick("一帧截图", "FrameCut"),
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
    }

    internal sealed class FrameCutApp : ApplicationContext
    {
        private readonly ShotStorage storage;
        private readonly Icon appIcon;
        private readonly HomeWindow home;
        private readonly ShortcutWindow hotkey;
        private readonly NotifyIcon tray;
        private readonly ContextMenuStrip trayMenu;
        private readonly ToolStripMenuItem captureItem;
        private readonly ToolStripMenuItem closeSelectedItem;
        private readonly ToolStripMenuItem closeAllItem;
        private readonly List<PinnedShot> pins = new List<PinnedShot>();
        private CaptureOverlay editor;
        private SettingsWindow settings;
        private bool exiting, pinsHidden;
        private readonly ShelfClient shelf = new ShelfClient();
        private Rectangle lastBounds;
        private string lastMonitor;
        private Rectangle lastScreen;
        private CaptureAction lastAction;

        internal FrameCutApp(ShotStorage storage, bool trayOnly)
        {
            this.storage = storage;
            using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("FrameCut.ico"))
            using (var loaded = new Icon(resource)) appIcon = (Icon)loaded.Clone();

            home = new HomeWindow(storage, appIcon, CaptureNow, ShowSettings, ()=>Shelf(ShelfCommand.Reveal,true), key=>Shelf(ShelfCommand.SelectFavorite,true,key), PinFromHistory, RefreshShelf);
            hotkey = new ShortcutWindow(storage.Shortcuts, CanRun, Run, ShowHistory);
            hotkey.HistoryPin += PinRequested;
            trayMenu = new ContextMenuStrip();
            captureItem = trayMenu.Items.Add("", null, delegate { CaptureNow(); }) as ToolStripMenuItem;
            trayMenu.Items.Add(Words.Pick("截图历史", "History"), null, delegate { ShowHistory(); });
            trayMenu.Items.Add(Words.Pick("收藏夹 / 中转站","Favorites / shelf"),null,delegate{Shelf(ShelfCommand.Reveal,true);});
            trayMenu.Items.Add(Words.Pick("原区域再截一次","Recapture last area"),null,delegate{RepeatCapture();});
            trayMenu.Items.Add(Words.Pick("剪贴板图片贴屏","Pin clipboard image"),null,delegate{ClipboardPin();});
            trayMenu.Items.Add(Words.Pick("隐藏 / 恢复全部贴图","Hide / restore all pins"),null,delegate{TogglePins();});
            trayMenu.Items.Add(Words.Pick("恢复贴图鼠标交互","Restore pin interaction"),null,delegate{foreach(var pin in pins)pin.SetPassThrough(false);});
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(Words.Pick("找回侧边按钮","Locate edge handle"),null,delegate{LocateBubble();});
            closeSelectedItem = trayMenu.Items.Add(Words.Pick("取消选中贴图", "Close selected pins"), null, delegate { CloseSelectedPins(); }) as ToolStripMenuItem;
            closeAllItem = trayMenu.Items.Add(Words.Pick("一键取消全部贴图", "Close all pins"), null, delegate { CloseAllPins(); }) as ToolStripMenuItem;
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(Words.Pick("设置", "Settings"), null, delegate { ShowSettings(); });
            trayMenu.Items.Add(Words.Pick("退出", "Quit"), null, delegate { ExitThread(); });
            tray = new NotifyIcon { Icon = appIcon, Text = Words.Pick("一帧截图", "FrameCut"), ContextMenuStrip = trayMenu, Visible = true };
            tray.DoubleClick += delegate { ShowHistory(); };
            RefreshTray();
            shelf.Failed+=()=>Inform("FrameCut",Words.Pick("中转站启动失败，可从主窗口的收藏夹重试。","Shelf startup failed. Open Favorites to retry."),ToolTipIcon.Warning);
            if (storage.ShowBubble) Shelf(ShelfCommand.Sync,true);
            ReadLastCapture();
            if (!trayOnly) ShowHistory();
        }

        private void RefreshTray()
        {
            captureItem.Text = CaptionFor(Words.Pick("截图", "Capture"), Command.Capture);
            closeSelectedItem.Enabled = pins.Any(pin => pin.SelectedPin);
            closeAllItem.Enabled = pins.Count > 0;
            closeSelectedItem.Text = CaptionFor(Words.Pick("取消选中贴图", "Close selected pins"), Command.CloseSelectedPins);
            closeAllItem.Text = CaptionFor(Words.Pick("一键取消全部贴图", "Close all pins"), Command.CloseAllPins);
            home.UpdateShortcut(hotkey.Registered);
        }

        private string CaptionFor(string title, Command command)
        {
            Shortcut chord = storage.Shortcuts[command];
            return hotkey.Registered && chord.Count > 0 ? title + "    " + chord : title;
        }

        private bool CanRun(Command action)
        {
            if (exiting || settings != null) return false;
            if (editor != null) return Native.IsForeground(editor) && editor.CanRun(action);
            if (action==Command.Collect) return true;
            if (home.Viewing) return home.CanRun(action);
            switch (action) {
                case Command.RepeatCapture: return true;
                case Command.PinClipboard: return true;
                case Command.TogglePins: return pins.Count!=0;
                case Command.Capture: return true;
                case Command.CloseSelectedPins: return pins.Any(pin => pin.Visible && pin.SelectedPin);
                case Command.CloseAllPins: return pins.Any(pin => pin.Visible);
                default: return home.CanRun(action);
            }
        }

        private void Run(Command action)
        {
            if (editor != null) { editor.Run(action); return; }
            switch (action) {
                case Command.Collect: if(!home.FavoriteSelection())Shelf(ShelfCommand.Collect,true);break;
                case Command.PinClipboard: ClipboardPin();break;
                case Command.TogglePins: TogglePins();break;
                case Command.RepeatCapture: RepeatCapture();break;
                case Command.Capture: CaptureNow(); break;
                case Command.CloseSelectedPins: CloseSelectedPins(); break;
                case Command.CloseAllPins: CloseAllPins(); break;
                default: home.Run(action); break;
            }
        }

        private void ShowHistory()
        {
            if (exiting) return;
            if (editor != null) { editor.Activate(); return; }
            if (!home.Visible) home.Show();
            if (home.WindowState == FormWindowState.Minimized) home.WindowState = FormWindowState.Normal;
            home.Activate();
        }

        private void ShowSettings()
        {
            if (exiting || editor != null) return;
            if (settings != null) { settings.Activate(); return; }
            ShowHistory();
            using (var dialog = new SettingsWindow(storage, ApplySettings, appIcon, hotkey)) {
                settings = dialog;
                dialog.ShowDialog(home);
                settings = null;
            }
        }

        private string ApplySettings(ShortcutMap requested, int limit, string folder, string language, bool smart, bool circles, bool bubble)
        {
            try {
                storage.SaveSettings(requested, limit, folder, language, smart, circles, storage.Palette, bubble:bubble);
                Shelf(ShelfCommand.Sync,bubble);
                hotkey.Apply(storage.Shortcuts);
                home.Reload();
                RefreshTray();
                return null;
            } catch (Exception e) {
                RefreshTray();
                return Words.Pick("无法保存设置。", "Could not save settings. ") + e.Message;
            }
        }

        private void CaptureNow()
        {
            if (exiting || settings != null) return;
            if (editor != null) { editor.Activate(); return; }
            Point cursor = Cursor.Position;
            Rectangle screen = Screen.FromPoint(cursor).Bounds;
            bool reopen = home.Visible;
            home.HideForCapture();
            foreach (PinnedShot pin in pins) pin.Hide();
            Bitmap frame = null;
            try {
                shelf.Send(ShelfCommand.HideForCapture);
                Native.DwmFlush();
                frame = Native.GrabScreen(screen);
                var overlay = new CaptureOverlay(frame, screen, storage);
                frame = null;
                editor = overlay;
                overlay.FormClosed += delegate { try { CompleteCapture(overlay.Result); } finally { Shelf(ShelfCommand.Restore); } };
                overlay.Show();
            } catch (Exception error) {
                if (frame != null) frame.Dispose();
                if (editor != null) { editor.Dispose(); editor = null; }
                Shelf(ShelfCommand.Restore);
                RestorePins();
                if (reopen) ShowHistory();
                Inform(Words.Pick("截图失败", "Capture failed"), error.Message, ToolTipIcon.Warning);
            }
        }

        private void CompleteCapture(CaptureResult result)
        {
            editor = null;
            if (result == null) { if (!exiting) RestorePins(); return; }
            Screen display=Screen.FromRectangle(result.Bounds);
            lastBounds=result.Bounds;lastMonitor=display.DeviceName;lastScreen=display.Bounds;lastAction=result.Action;
            try{using(UserFiles.Enter())AtomicText.Write(Path.Combine(storage.DataFolder,"last-region.txt"),
                new[]{lastMonitor,RectText(lastScreen),RectText(lastBounds),lastAction.ToString()});}catch(IOException){}catch(UnauthorizedAccessException){}
            using (result.Image) {
                if (exiting) return;
                string title = Words.Pick("截图已保存", "Screenshot saved");
                string detail = Words.Pick("可在截图历史中查看。", "Open History to view it.");
                try {
                    SavedShot saved = storage.Save(result.Image);
                    home.Reload();
                    try {
                        if (result.Action == CaptureAction.Save) {
                            storage.Export(saved);
                            detail = storage.Pictures;
                        } else if (result.Action == CaptureAction.Copy) {
                            ShotStorage.CopyBitmap(result.Image);
                            title = Words.Pick("已复制图片", "Image copied");
                            detail = Words.Pick("截图副本已存入应用历史。", "A copy is available in History.");
                        } else {
                            Pin(result.Image, result.Bounds);
                            title = null;
                        }
                    } catch (Exception error) {
                        Inform(Words.Pick("已存入历史，输出未完成", "Saved to History; output failed"), error.Message, ToolTipIcon.Warning);
                        title = null;
                    }
                    if (title != null) Inform(title, detail, ToolTipIcon.Info);
                } catch (Exception error) {
                    // Copy and pin still work if storage is unavailable.
                    try {
                        if (result.Action == CaptureAction.Copy) ShotStorage.CopyBitmap(result.Image);
                        else if (result.Action == CaptureAction.Pin) Pin(result.Image, result.Bounds);
                    } catch (Exception) { }
                    Inform(Words.Pick("无法保存截图历史", "Could not save to History"), error.Message, ToolTipIcon.Warning);
                } finally {
                    RestorePins();
                }
            }
        }

        private void Pin(Bitmap source, Rectangle area)
        {
            var copy = source.Clone(new Rectangle(Point.Empty, source.Size), source.PixelFormat);
            try {
                var pin = new PinnedShot(copy, area, CloseSelectedPins, CloseAllPins);
                pinsHidden=false;
                pins.Add(pin);
                pin.SelectionChanged += delegate { RefreshTray(); };
                pin.FormClosed += delegate {
                    pins.Remove(pin);
                    if (!exiting) RefreshTray();
                };
                RefreshTray();
            } catch {
                copy.Dispose();
                throw;
            }
        }

        private void Shelf(ShelfCommand cmd,bool launch=false,int arg=0)
        {
            if(editor!=null && (cmd==ShelfCommand.Reveal || cmd==ShelfCommand.Favorites || cmd==ShelfCommand.Locate ||
                cmd==ShelfCommand.SelectFavorite || cmd==ShelfCommand.Collect))return;
            try{shelf.Send(cmd,launch,arg);}catch(Exception e){Inform(Words.Pick("中转站","Shelf"),e.Message,ToolTipIcon.Warning);}
        }
        private void LocateBubble(){
            try{
                if(!storage.ShowBubble)storage.SaveSettings(storage.Shortcuts,storage.Limit,storage.Pictures,storage.Language,
                    storage.DetectWindows,storage.SmoothCircles,storage.Palette,bubble:true);
                Shelf(ShelfCommand.Locate,true);
            }catch(Exception e){Inform("FrameCut",e.Message,ToolTipIcon.Warning);}
        }
        private void RefreshShelf(){Shelf(ShelfCommand.Sync);}
        private void TogglePins(){
            if(pins.Count==0)return;pinsHidden=!pinsHidden;
            foreach(var pin in pins)if(pinsHidden)pin.Hide();else pin.Show();
        }
        private static string RectText(Rectangle r){return string.Join(",",new[]{r.X,r.Y,r.Width,r.Height});}
        private static Rectangle ParseRect(string text){
            var p=text.Split(',');int x,y,w,h;
            if(p.Length!=4||!int.TryParse(p[0],out x)||!int.TryParse(p[1],out y)||!int.TryParse(p[2],out w)||!int.TryParse(p[3],out h)||w<1||h<1)
                return Rectangle.Empty;
            return new Rectangle(x,y,w,h);
        }
        private void ReadLastCapture(){
            try{using(UserFiles.Enter()){
                string path=Path.Combine(storage.DataFolder,"last-region.txt");if(!File.Exists(path))return;
                string[] lines=File.ReadAllLines(path);CaptureAction action;
                if(lines.Length!=4||!Enum.TryParse(lines[3],out action)||!Enum.IsDefined(typeof(CaptureAction),action))return;
                var bounds=ParseRect(lines[2]);var display=ParseRect(lines[1]);if(bounds.IsEmpty||!display.Contains(bounds))return;
                lastMonitor=lines[0];lastScreen=display;lastBounds=bounds;lastAction=action;
            }}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        private void RepeatCapture(){
            if(settings!=null || editor!=null)return;
            Screen display=Screen.AllScreens.FirstOrDefault(d=>d.DeviceName==lastMonitor && d.Bounds==lastScreen);
            if(display==null || !display.Bounds.Contains(lastBounds)){
                Inform("FrameCut",Words.Pick("请先在当前屏幕框选并完成一次截图。","Finish a capture on this display first."),ToolTipIcon.Info);return;
            }
            bool reopen=home.Visible;
            home.HideForCapture();foreach(var pin in pins)pin.Hide();
            try{
                shelf.Send(ShelfCommand.HideForCapture);Native.DwmFlush();
                CompleteCapture(new CaptureResult(Native.GrabScreen(lastBounds),lastAction,lastBounds));
            }catch(Exception e){RestorePins();Inform("FrameCut",e.Message,ToolTipIcon.Warning);}
            finally{Shelf(ShelfCommand.Restore);if(reopen)ShowHistory();}
        }
        private void PinCentered(Bitmap image){
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            double scale=Math.Min(1,Math.Min(.9*area.Width/image.Width,.9*area.Height/image.Height));
            int width=Math.Max(1,(int)(image.Width*scale)),height=Math.Max(1,(int)(image.Height*scale));
            Pin(image,new Rectangle(area.Left+(area.Width-width)/2,area.Top+(area.Height-height)/2,width,height));
            RestorePins();
        }
        private void PinFromHistory(SavedShot shot){
            try{using(var image=ShotStorage.Read(shot.Path))PinCentered(image);}
            catch(Exception e){Inform("FrameCut",e.Message,ToolTipIcon.Warning);}
        }
        private void PinRequested(int low,int high){
            if(exiting||editor!=null||settings!=null)return;
            var shot=storage.List().FirstOrDefault(x=>{
                var key=ShelfHost.HistoryKey(x.Path);
                return key!=null && BitConverter.ToInt32(key,0)==low && BitConverter.ToInt32(key,4)==high;
            });
            if(shot!=null)PinFromHistory(shot);
        }
        internal static Bitmap ClipboardBitmap(IDataObject data)
        {
            if(data==null)return null;
            using(var png=data.GetData("PNG",false) as Stream){
                if(png!=null){
                    if(png.CanSeek)png.Position=0;
                    using(var image=Image.FromStream(png))return new Bitmap(image);
                }
            }
            var bitmap=data.GetData(DataFormats.Bitmap) as Image;
            if(bitmap!=null)return new Bitmap(bitmap);
            var paths=data.GetData(DataFormats.FileDrop,false) as string[];
            return paths!=null && paths.Length==1 ? ShotStorage.Read(paths[0]) : null;
        }
        private void ClipboardPin(){
            try{
                using(var image=ClipboardBitmap(Clipboard.GetDataObject())){
                    if(image!=null){PinCentered(image);return;}
                }
                Inform("FrameCut",Words.Pick("剪贴板中没有可贴的图片。","The clipboard contains no image."),ToolTipIcon.Info);
            }catch(Exception e){Inform("FrameCut",e.Message,ToolTipIcon.Warning);}
        }

        private void RestorePins()
        {
            if(!pinsHidden)foreach (PinnedShot pin in pins.ToArray()) if (!pin.IsDisposed) pin.Show();
        }

        private void CloseSelectedPins()
        {
            foreach (PinnedShot pin in pins.Where(pin => pin.SelectedPin).ToArray()) pin.Close();
        }

        private void CloseAllPins()
        {
            foreach (PinnedShot pin in pins.ToArray()) pin.Close();
        }

        private void Inform(string title, string detail, ToolTipIcon icon)
        {
            tray.ShowBalloonTip(1600, title, detail, icon);
        }

        protected override void ExitThreadCore()
        {
            exiting = true;
            if (editor != null) editor.Close();
            if (settings != null) settings.Close();
            CloseAllPins();
            tray.Visible = false;
            home.AllowClose = true;
            home.Close();
            base.ExitThreadCore();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                shelf.Dispose();
                hotkey.Dispose();
                tray.Dispose();
                trayMenu.Dispose();
                home.Dispose();
                appIcon.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

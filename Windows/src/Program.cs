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
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyInformationalVersion("1.0.0")]
[assembly: AssemblyFileVersion("1.0.0.2")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace FrameCutDesktop
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool first;
            using (var instance = new Mutex(true, @"Local\FrameCut.Windows", out first)) {
                if (!first) {
                    Native.PostMessage(new IntPtr(0xffff), ShortcutWindow.OpenMessage, IntPtr.Zero, IntPtr.Zero);
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "FrameCut");
                string pictures = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "FrameCut");
                try {
                    using (var context = new FrameCutApp(new ShotStorage(root, pictures))) {
                        Application.Run(context);
                    }
                } catch (Exception error) {
                    MessageBox.Show("一帧截图无法运行。" + Environment.NewLine + error.Message, "一帧截图",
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
        private int nextPinSlot;
        private bool exiting;

        internal FrameCutApp(ShotStorage storage)
        {
            this.storage = storage;
            using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("FrameCut.ico"))
            using (var loaded = new Icon(resource)) appIcon = (Icon)loaded.Clone();

            home = new HomeWindow(storage, appIcon, CaptureNow, ShowSettings);
            hotkey = new ShortcutWindow(storage.Shortcuts, CanRun, Run, ShowHistory);
            trayMenu = new ContextMenuStrip();
            captureItem = trayMenu.Items.Add("", null, delegate { CaptureNow(); }) as ToolStripMenuItem;
            trayMenu.Items.Add("截图历史", null, delegate { ShowHistory(); });
            trayMenu.Items.Add(new ToolStripSeparator());
            closeSelectedItem = trayMenu.Items.Add("取消选中贴图", null, delegate { CloseSelectedPins(); }) as ToolStripMenuItem;
            closeAllItem = trayMenu.Items.Add("一键取消全部贴图", null, delegate { CloseAllPins(); }) as ToolStripMenuItem;
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("设置", null, delegate { ShowSettings(); });
            trayMenu.Items.Add("退出", null, delegate { ExitThread(); });
            tray = new NotifyIcon { Icon = appIcon, Text = "一帧截图", ContextMenuStrip = trayMenu, Visible = true };
            tray.DoubleClick += delegate { ShowHistory(); };
            RefreshTray();
            ShowHistory();
        }

        private void RefreshTray()
        {
            captureItem.Text = CaptionFor("截图", Command.Capture);
            closeSelectedItem.Enabled = pins.Any(pin => pin.SelectedPin);
            closeAllItem.Enabled = pins.Count > 0;
            closeSelectedItem.Text = CaptionFor("取消选中贴图", Command.CloseSelectedPins);
            closeAllItem.Text = CaptionFor("一键取消全部贴图", Command.CloseAllPins);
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
            if (home.Viewing) return home.CanRun(action);
            switch (action) {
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
            using (var dialog = new SettingsWindow(storage.Shortcuts, storage.Limit, ApplySettings, appIcon, hotkey)) {
                settings = dialog;
                dialog.ShowDialog(home);
                settings = null;
            }
        }

        private string ApplySettings(ShortcutMap requested, int limit)
        {
            try {
                storage.SaveSettings(requested, limit);
                hotkey.Apply(storage.Shortcuts);
                home.Reload();
                RefreshTray();
                return null;
            } catch (Exception e) {
                RefreshTray();
                return "无法保存设置。" + e.Message;
            }
        }

        private void CaptureNow()
        {
            if (exiting || settings != null) return;
            if (editor != null) { editor.Activate(); return; }
            Point cursor = Cursor.Position;
            Rectangle screen = Screen.FromPoint(cursor).Bounds;
            bool reopen = home.Visible;
            bool waitForHiddenWindows = reopen || pins.Any(pin => pin.Visible);
            home.HideForCapture();
            foreach (PinnedShot pin in pins) pin.Hide();
            Bitmap frame = null;
            try {
                if (waitForHiddenWindows) Native.DwmFlush();
                frame = Native.GrabScreen(screen);
                var overlay = new CaptureOverlay(frame, screen);
                frame = null;
                editor = overlay;
                overlay.FormClosed += delegate { CompleteCapture(overlay.Result, Screen.FromPoint(cursor).WorkingArea); };
                overlay.Show();
            } catch (Exception error) {
                if (frame != null) frame.Dispose();
                if (editor != null) { editor.Dispose(); editor = null; }
                RestorePins();
                if (reopen) ShowHistory();
                Inform("截图失败", error.Message, ToolTipIcon.Warning);
            }
        }

        private void CompleteCapture(CaptureResult result, Rectangle area)
        {
            editor = null;
            if (result == null) { if (!exiting) RestorePins(); return; }
            using (result.Image) {
                if (exiting) return;
                string title = "截图已保存";
                string detail = "可在截图历史中查看。";
                try {
                    SavedShot saved = storage.Save(result.Image);
                    home.Reload();
                    try {
                        if (result.Action == CaptureAction.Save) {
                            storage.Export(saved);
                            detail = "已存放到图片文件夹和应用历史。";
                        } else if (result.Action == CaptureAction.Copy) {
                            ShotStorage.CopyBitmap(result.Image);
                            title = "已复制图片";
                            detail = "截图副本已存入应用历史。";
                        } else {
                            Pin(result.Image, area);
                            title = null;
                        }
                    } catch (Exception error) {
                        Inform("已存入历史，输出未完成", error.Message, ToolTipIcon.Warning);
                        title = null;
                    }
                    if (title != null) Inform(title, detail, ToolTipIcon.Info);
                } catch (Exception error) {
                    // Copy and pin still work if storage is unavailable.
                    try {
                        if (result.Action == CaptureAction.Copy) ShotStorage.CopyBitmap(result.Image);
                        else if (result.Action == CaptureAction.Pin) Pin(result.Image, area);
                    } catch (Exception) { }
                    Inform("无法保存截图历史", error.Message, ToolTipIcon.Warning);
                } finally {
                    RestorePins();
                }
            }
        }

        private void Pin(Bitmap source, Rectangle area)
        {
            Rectangle fit = Theme.Fit(source.Size, new Rectangle(0, 0,
                Math.Min(source.Width, 2048), Math.Min(source.Height, 2048)));
            var copy = new Bitmap(fit.Width, fit.Height, PixelFormat.Format32bppRgb);
            try {
                using (var g = Graphics.FromImage(copy)) {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(source, new Rectangle(Point.Empty, copy.Size));
                }
                var pin = new PinnedShot(copy, area, nextPinSlot++, CloseSelectedPins, CloseAllPins);
                pins.Add(pin);
                pin.SelectionChanged += delegate { RefreshTray(); };
                pin.FormClosed += delegate {
                    pins.Remove(pin);
                    if (pins.Count == 0) nextPinSlot = 0;
                    if (!exiting) RefreshTray();
                };
                RefreshTray();
            } catch {
                copy.Dispose();
                throw;
            }
        }

        private void RestorePins()
        {
            foreach (PinnedShot pin in pins.ToArray()) if (!pin.IsDisposed) pin.Show();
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

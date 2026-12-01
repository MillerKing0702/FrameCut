using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    // Capture the Z order before the overlay takes focus (especially important for floating IME windows).
    internal sealed class WindowRegions
    {
        [StructLayout(LayoutKind.Sequential)] private struct Rect { public int L, T, R, B; }
        private delegate bool Visitor(IntPtr hwnd, IntPtr data);
        [DllImport("user32.dll")] private static extern bool EnumWindows(Visitor callback, IntPtr data);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, Visitor callback, IntPtr data);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect bounds);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
        [DllImport("dwmapi.dll", EntryPoint="DwmGetWindowAttribute")]
        private static extern int FrameBounds(IntPtr hwnd, int attribute, out Rect value, int size);

        private sealed class Window
        {
            internal Rectangle Bounds;
            internal IntPtr Handle;
            internal ControlType AccessibleRegion;
            internal Rectangle Content;
            internal bool Probed;
            internal bool CheckedEdges;
            internal readonly List<Rectangle> Children = new List<Rectangle>();
        }
        private readonly List<Window> windows = new List<Window>();
        private readonly Rectangle screen;
        private readonly Control overlay;
        private readonly Bitmap frame;
        private readonly Action refined;
        private static int probing;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int length);

        internal WindowRegions(Rectangle screen, Control overlay, Action refined, Bitmap frame = null)
        {
            this.screen = screen;
            this.overlay = overlay;
            this.frame = frame;
            this.refined = refined;
            EnumWindows(delegate(IntPtr hwnd, IntPtr unused) {
                if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
                int cloaked;
                if (DwmGetWindowAttribute(hwnd, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                Rect rect;
                if (FrameBounds(hwnd, 9, out rect, 16) != 0 && !GetWindowRect(hwnd, out rect)) return true;
                var window = new Window { Bounds = Clip(rect, screen) };
                if (window.Bounds.Width < 2 || window.Bounds.Height < 2) return true;
                window.Handle = hwnd;
                var className = new StringBuilder(128);
                GetClassName(hwnd, className, className.Capacity);
                string name = className.ToString();
                if (name.StartsWith("Chrome_WidgetWin", StringComparison.Ordinal) || name == "MozillaWindowClass")
                    window.AccessibleRegion = ControlType.Document;
                else if (name.IndexOf("ime", StringComparison.OrdinalIgnoreCase) >= 0)
                    window.AccessibleRegion = ControlType.ToolBar;
                // Child HWNDs include Chromium render surfaces and native controls. No calls to remote window procedures.
                EnumChildWindows(hwnd, delegate(IntPtr child, IntPtr ignored) {
                    Rect cr;
                    if (IsWindowVisible(child) && GetWindowRect(child, out cr)) {
                        Rectangle part = Clip(cr, window.Bounds);
                        if (part != window.Bounds && part.Width >= 4 && part.Height >= 4)
                            window.Children.Add(part);
                    }
                    return window.Children.Count < 256;
                }, IntPtr.Zero);
                windows.Add(window);
                return true;
            }, IntPtr.Zero);
        }

        private static Rectangle Clip(Rect rect, Rectangle bounds)
        {
            return Rectangle.Intersect(bounds, Rectangle.FromLTRB(rect.L, rect.T, rect.R, rect.B));
        }

        // Providers in another process can be slow. At most one lookup runs across all capture sessions.
        // The worker never blocks mouse events; native bounds stay usable if a provider is missing or hung.
        private void Probe(Window window)
        {
            if (window.AccessibleRegion == null || window.Probed || !overlay.IsHandleCreated ||
                Interlocked.CompareExchange(ref probing, 1, 0) != 0) return;
            window.Probed = true;
            ThreadPool.QueueUserWorkItem(delegate {
                Rectangle bounds = Rectangle.Empty;
                try {
                    var root = AutomationElement.FromHandle(window.Handle);
                    var match = root.FindFirst(TreeScope.Descendants, new AndCondition(
                        new PropertyCondition(AutomationElement.ControlTypeProperty, window.AccessibleRegion),
                        new PropertyCondition(AutomationElement.IsOffscreenProperty, false)));
                    if (match != null) {
                        var rect = match.Current.BoundingRectangle;
                        if (!rect.IsEmpty && rect.Width >= 4 && rect.Height >= 4)
                            bounds = Rectangle.Intersect(window.Bounds, Rectangle.FromLTRB(
                                (int)Math.Ceiling(rect.Left), (int)Math.Ceiling(rect.Top),
                                (int)Math.Floor(rect.Right), (int)Math.Floor(rect.Bottom)));
                    }
                } catch (Exception) {
                    // Accessibility providers can disappear or fail while the desktop is frozen.
                    // Keep the native hit rectangle for this session.
                } finally {
                    Interlocked.Exchange(ref probing, 0);
                }
                try {
                    if (overlay.IsHandleCreated && !overlay.IsDisposed)
                        overlay.BeginInvoke((Action)delegate {
                            if (overlay.IsDisposed) return;
                            window.Content = bounds;
                            refined();
                        });
                } catch (InvalidOperationException) { }
            });
        }

        internal Rectangle At(Point local)
        {
            Point at = new Point(local.X + screen.X, local.Y + screen.Y);
            foreach (Window window in windows) {
                if (!window.Bounds.Contains(at)) continue;
                if (!window.CheckedEdges && window.AccessibleRegion == ControlType.ToolBar && frame != null) {
                    window.CheckedEdges = true;
                    Rectangle localBounds = window.Bounds;
                    localBounds.Offset(-screen.X,-screen.Y);
                    Rectangle visible = ToolbarEdges.Find(frame, localBounds);
                    visible.Offset(screen.X,screen.Y);
                    if (visible != window.Bounds) { window.Content = visible; window.Probed = true; }
                }
                if (window.CheckedEdges && !window.Content.IsEmpty && !window.Content.Contains(at)) continue;
                Probe(window);
                Rectangle hit = window.Bounds;
                // EnumChildWindows visits front siblings first. Refine inside that branch only.
                foreach (Rectangle child in window.Children)
                    if (child.Contains(at) && hit.Contains(child)) hit = child;
                if (window.Content.Contains(at) && hit.Contains(window.Content)) hit = window.Content;
                hit.Offset(-screen.X, -screen.Y);
                return hit;
            }
            return Rectangle.Empty;
        }
    }
}

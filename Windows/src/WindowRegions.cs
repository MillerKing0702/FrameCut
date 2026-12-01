using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Linq;
using System.Windows.Automation;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    // Capture the Z order before the overlay takes focus (especially important for floating IME windows).
    internal sealed class WindowRegions : IDisposable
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
            internal bool InputToolbar;
            internal bool CheckedEdges;
            internal Rectangle VisibleToolbar;
            internal AccessibleRegions Reader;
            internal bool ProviderUnavailable;
            internal Point? LastProbe;
            internal int Slices;
            internal List<Rectangle> Details = new List<Rectangle>();
            internal readonly List<Rectangle> Children = new List<Rectangle>();
        }
        private readonly List<Window> windows = new List<Window>();
        private readonly Rectangle screen;
        private readonly Control overlay;
        private readonly Bitmap frame;
        private readonly Action refined;
        private static int probing;
        private readonly System.Windows.Forms.Timer settle = new System.Windows.Forms.Timer { Interval = 45 };
        private VisualRegions visual;
        private Window current;
        private Point cursor;
        private bool disposed, retry;
        private Rectangle chosen;
        private Point choicePoint;
        private List<Rectangle> trail = new List<Rectangle>();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int length);

        internal WindowRegions(Rectangle screen, Control overlay, Action refined, Bitmap frame = null)
        {
            this.screen = screen;
            this.overlay = overlay;
            this.frame = frame;
            this.refined = refined;
            settle.Tick += ReadPending;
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
                window.InputToolbar = name.IndexOf("ime", StringComparison.OrdinalIgnoreCase) >= 0;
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

        private static bool Near(Point a, Point b, int distance)
        {
            return Math.Abs(a.X-b.X)<=distance && Math.Abs(a.Y-b.Y)<=distance;
        }

        private void ReadPending(object sender, EventArgs e)
        {
            if (disposed || current == null || !overlay.IsHandleCreated) { settle.Stop(); return; }
            var window = current;
            Point local = cursor;
            if (!retry && window.LastProbe.HasValue && Near(window.LastProbe.Value,local,2)) { settle.Stop(); return; }
            if (Interlocked.CompareExchange(ref probing, 1, 0) != 0) return;
            settle.Stop();
            retry=false;
            try {
                if (visual == null && frame != null) visual = new VisualRegions(frame);
            } catch { Interlocked.Exchange(ref probing,0); throw; }
            var snapshot = visual;
            ThreadPool.QueueUserWorkItem(delegate {
                Point at = new Point(screen.X+local.X,screen.Y+local.Y);
                var details = new List<Rectangle>();
                bool deferred = false;
                try {
                    if (!window.ProviderUnavailable) {
                        try {
                            if (window.Reader == null) window.Reader = new AccessibleRegions(window.Handle);
                            details = window.Reader.Under(at,window.Bounds);
                            deferred = window.Reader.Deferred;
                        } catch (Exception) { window.ProviderUnavailable=true; }
                    }
                    if (snapshot != null && window.VisibleToolbar.IsEmpty) {
                        Rectangle bounds=window.Bounds;
                        bounds.Offset(-screen.X,-screen.Y);
                        Rectangle pixel=snapshot.At(local,bounds);
                        if (!pixel.IsEmpty) { pixel.Offset(screen.Location); details.Add(pixel); }
                    }
                } finally { Interlocked.Exchange(ref probing,0); }
                try {
                    if (overlay.IsHandleCreated && !overlay.IsDisposed)
                        overlay.BeginInvoke((Action)delegate {
                            if (disposed || overlay.IsDisposed) return;
                            if (!window.LastProbe.HasValue || !Near(window.LastProbe.Value,local,2)) window.Slices=0;
                            window.LastProbe=local;
                            if (window==current && Near(cursor,local,5)) {
                                window.Details=details;
                                refined();
                                if (deferred && ++window.Slices < 5) {
                                    // Revisit now-cached upper levels, so a slow provider cannot strand a still cursor at its root.
                                    retry=true; settle.Start();
                                }
                            } else if (current!=null) settle.Start();
                        });
                } catch (InvalidOperationException) { }
            });
        }

        internal Rectangle At(Point local)
        {
            if (disposed) return Rectangle.Empty;
            if (!Near(local,choicePoint,5)) chosen=Rectangle.Empty;
            cursor=local;
            Point at=new Point(screen.X+local.X,screen.Y+local.Y);
            foreach (Window window in windows) {
                if (!window.Bounds.Contains(at)) continue;
                if (window.InputToolbar && frame!=null && !window.CheckedEdges) {
                    window.CheckedEdges=true;
                    Rectangle box=window.Bounds;
                    box.Offset(-screen.X,-screen.Y);
                    Rectangle visible=ToolbarEdges.Find(frame,box);
                    if (visible!=box) { visible.Offset(screen.Location); window.VisibleToolbar=visible; }
                }
                if (!window.VisibleToolbar.IsEmpty && !window.VisibleToolbar.Contains(at)) continue;
                if (current!=window) { chosen=Rectangle.Empty; current=window; }
                var choices = new List<Rectangle> {window.Bounds};
                // Follow the first (frontmost) native child branch at overlapping siblings.
                Rectangle parent=window.Bounds;
                foreach (Rectangle child in window.Children)
                    if (child.Contains(at) && parent.Contains(child)) { choices.Add(child); parent=child; }
                if (!window.VisibleToolbar.IsEmpty) choices.Add(window.VisibleToolbar);
                else {
                    choices.AddRange(window.Details.Where(r=>r.Contains(at) && (parent.Contains(r) || r.Contains(parent))));
                    if (overlay.IsHandleCreated && (!window.LastProbe.HasValue || !Near(window.LastProbe.Value,local,2)))
                        settle.Start();
                }
                choices=choices.Distinct().OrderBy(r=>(long)r.Width*r.Height).ToList();
                trail.Clear();
                foreach (Rectangle rect in choices) {
                    if (trail.Count==0 || rect.Contains(trail[trail.Count-1]) &&
                        (rect.Width-trail[trail.Count-1].Width>=4 || rect.Height-trail[trail.Count-1].Height>=4))
                        trail.Add(rect);
                }
                Rectangle hit=trail.Contains(chosen)?chosen:trail[0];
                hit.Offset(-screen.X,-screen.Y);
                return hit;
            }
            current=null; trail.Clear(); settle.Stop();
            return Rectangle.Empty;
        }

        internal Rectangle Step(Point local, Rectangle displayed, int direction)
        {
            Rectangle hit=At(local);
            if (trail.Count==0) return hit;
            displayed.Offset(screen.Location);
            int index=trail.IndexOf(displayed);
            chosen=trail[Theme.Clamp(Math.Max(0,index)+direction,0,trail.Count-1)];
            choicePoint=local;
            hit=chosen; hit.Offset(-screen.X,-screen.Y); return hit;
        }

        public void Dispose()
        {
            disposed=true; settle.Dispose();
        }
    }
}

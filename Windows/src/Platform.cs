using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal static class Native
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("dwmapi.dll")] internal static extern int DwmFlush();
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr device);
        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool BitBlt(IntPtr target, int x, int y, int w, int h,
            IntPtr source, int sourceX, int sourceY, uint rasterOp);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(IntPtr window, int index, int value);

        // A normal desktop shortcut may reopen a copy already running as administrator.
        // Only this parameter-free "show home" message crosses integrity levels.
        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool ChangeWindowMessageFilterEx(IntPtr window, uint message, uint action, IntPtr details);

        internal static bool IsForeground(Form form)
        {
            return form != null && form.IsHandleCreated && form.Handle == GetForegroundWindow();
        }

        internal static void ClickThrough(IntPtr handle,bool enabled){
            int style=GetWindowLong(handle,-20);
            SetWindowLong(handle,-20,enabled?style|0x20:style&~0x20);
        }

        internal static void MakeOpaque(IntPtr window)
        {
            const int extendedStyle = -20;
            const int layered = 0x00080000;
            int style = GetWindowLong(window, extendedStyle);
            if ((style & layered) != 0) SetWindowLong(window, extendedStyle, style & ~layered);
        }

        internal static int DpiForWindow(IntPtr window)
        {
            try {
                uint dpi = GetDpiForWindow(window);
                return dpi == 0 ? 96 : (int)dpi;
            } catch (EntryPointNotFoundException) { return 96; }
        }

        [DllImport("user32.dll")]internal static extern bool DestroyIcon(IntPtr icon);

        internal static Bitmap GrabScreen(Rectangle screen)
        {
            IntPtr source = GetDC(IntPtr.Zero);
            if (source == IntPtr.Zero) throw new Win32Exception();
            Bitmap snapshot = null;
            try {
                snapshot = new Bitmap(screen.Width, screen.Height, PixelFormat.Format32bppRgb);
                using (var graphics = Graphics.FromImage(snapshot)) {
                    IntPtr destination = graphics.GetHdc();
                    try {
                        const uint sourceCopy = 0x00cc0020;
                        const uint captureLayeredWindows = 0x40000000;
                        if (!BitBlt(destination, 0, 0, screen.Width, screen.Height,
                            source, screen.X, screen.Y, sourceCopy | captureLayeredWindows)) throw new Win32Exception();
                    } finally {
                        graphics.ReleaseHdc(destination);
                    }
                }
                return snapshot;
            } catch {
                if (snapshot != null) snapshot.Dispose();
                throw;
            } finally {
                ReleaseDC(IntPtr.Zero, source);
            }
        }
    }

    internal static class Theme
    {
        internal static readonly Color Paper = Color.FromArgb(244, 247, 244);
        internal static readonly Color Green = Color.FromArgb(23, 66, 55);
        internal static readonly Color Mint = Color.FromArgb(199, 245, 142);
        internal static readonly Color Ink = Color.FromArgb(24, 42, 35);
        internal static readonly Color Muted = Color.FromArgb(80, 102, 94);
        internal static readonly Color Stroke = Color.FromArgb(216, 227, 220);
        internal static readonly Color Red = Color.FromArgb(230, 66, 81);

        internal static Font Font(float size, FontStyle style = FontStyle.Regular)
        {
            return new Font("Microsoft YaHei UI", size, style);
        }

        internal static Button Button(string text, Action click, bool primary = false)
        {
            var button = new Button {
                Text = text, Cursor = Cursors.Hand, FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                BackColor = primary ? Green : Color.White, ForeColor = primary ? Color.White : Ink,
                Margin = new Padding(5), Padding = new Padding(10, 0, 10, 0),
                AutoSize = true, MinimumSize = new Size(68, 34)
            };
            button.FlatAppearance.BorderColor = primary ? Green : Stroke;
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(41, 91, 75) : Color.FromArgb(235, 245, 239);
            button.Click += delegate { click(); };
            return button;
        }

        internal static Rectangle Fit(Size source, Rectangle area)
        {
            if (area.Width < 1 || area.Height < 1) return Rectangle.Empty;
            double scale = Math.Min((double)area.Width / source.Width, (double)area.Height / source.Height);
            int w = Math.Max(1, (int)Math.Round(source.Width * scale));
            int h = Math.Max(1, (int)Math.Round(source.Height * scale));
            return new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
        }

        internal static int Clamp(int value, int left, int right)
        {
            return Math.Max(left, Math.Min(right, value));
        }
    }
}

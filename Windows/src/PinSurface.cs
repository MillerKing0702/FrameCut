using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace FrameCutDesktop
{
    // A retained 32-bit surface. UpdateLayeredWindow commits the new bounds and their pixels in one call.
    internal sealed class PinSurface : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapHeader
        {
            internal uint Size;
            internal int Width, Height;
            internal ushort Planes, Depth;
            internal uint Compression, Bytes;
            internal int PixelsPerMeterX, PixelsPerMeterY;
            internal uint Colors, ImportantColors;
        }

        [DllImport("gdi32.dll", SetLastError = true)] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll", SetLastError = true)] private static extern IntPtr CreateDIBSection(IntPtr dc,
            ref BitmapHeader header, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr bitmap);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool UpdateLayeredWindow(IntPtr hwnd,
            IntPtr screen, ref Point destination, ref Size size, IntPtr source, ref Point origin, uint key, ref Blend blend, uint flags);

        [StructLayout(LayoutKind.Sequential,Pack=1)]
        private struct Blend {internal byte Operation,Flags,Alpha,Format;}
        private IntPtr dc, bitmap, original;
        private Size capacity;

        internal void Present(IntPtr hwnd, Rectangle bounds, Action<Graphics,Rectangle> paint,byte alpha=255)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            EnsureCapacity(bounds.Size);
            using (var graphics = Graphics.FromHdc(dc)) {
                paint(graphics, new Rectangle(Point.Empty, bounds.Size));
                graphics.Flush(FlushIntention.Sync);
            }
            Point destination = bounds.Location, origin = Point.Empty;
            Size size = bounds.Size;
            var blend=new Blend {Alpha=alpha};
            if (!UpdateLayeredWindow(hwnd,IntPtr.Zero,ref destination,ref size,dc,ref origin,0,ref blend,2))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        private void EnsureCapacity(Size size)
        {
            if (size.Width <= capacity.Width && size.Height <= capacity.Height) return;
            if (dc == IntPtr.Zero) {
                dc = CreateCompatibleDC(IntPtr.Zero);
                if (dc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            var next = new Size((size.Width+63)/64*64, (size.Height+63)/64*64);
            var header = new BitmapHeader { Size = (uint)Marshal.SizeOf(typeof(BitmapHeader)),
                Width = next.Width, Height = -next.Height, Planes = 1, Depth = 32 };
            IntPtr bits;
            IntPtr replacement = CreateDIBSection(dc,ref header,0,out bits,IntPtr.Zero,0);
            if (replacement == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            IntPtr previous = SelectObject(dc,replacement);
            if (previous == IntPtr.Zero || previous == new IntPtr(-1)) {
                DeleteObject(replacement);
                throw new InvalidOperationException("Could not allocate the pin surface.");
            }
            if (bitmap == IntPtr.Zero) original = previous;
            else DeleteObject(bitmap);
            bitmap = replacement;
            capacity = next;
        }

        public void Dispose()
        {
            if (bitmap != IntPtr.Zero) { SelectObject(dc,original); DeleteObject(bitmap); bitmap=IntPtr.Zero; }
            if (dc != IntPtr.Zero) { DeleteDC(dc); dc=IntPtr.Zero; }
        }
    }
}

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
        private IntPtr dc, bitmap, original, pixels;
        private Size capacity;

        internal void Present(IntPtr hwnd, Rectangle bounds, Action<Graphics,Rectangle> paint,byte alpha=255)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            EnsureCapacity(bounds.Size);
            using (var graphics = Graphics.FromHdc(dc)) {
                paint(graphics, new Rectangle(Point.Empty, bounds.Size));
                graphics.Flush(FlushIntention.Sync);
            }
            Commit(hwnd,bounds,alpha,0);
        }

        internal void PresentText(IntPtr hwnd, Rectangle bounds, Bitmap mask)
        {
            EnsureCapacity(bounds.Size);
            var data=mask.LockBits(new Rectangle(0,0,bounds.Width,bounds.Height),
                System.Drawing.Imaging.ImageLockMode.ReadOnly,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try{
                var row=new int[bounds.Width];
                for(int y=0;y<bounds.Height;y++){
                    Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),row,0,row.Length);
                    for(int x=0;x<row.Length;x++){
                        int pixel=row[x];
                        int light=((pixel&255)*19+((pixel>>8)&255)*183+((pixel>>16)&255)*54)>>8;
                        row[x]=(255-light)<<24; // premultiplied black glyph over a transparent desktop
                    }
                    Marshal.Copy(row,0,IntPtr.Add(pixels,y*capacity.Width*4),row.Length);
                }
            }finally{mask.UnlockBits(data);}
            Commit(hwnd,bounds,255,1);
        }

        private void Commit(IntPtr hwnd,Rectangle bounds,byte alpha,byte format){
            Point destination = bounds.Location, origin = Point.Empty;
            Size size = bounds.Size;
            var blend=new Blend {Alpha=alpha,Format=format};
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
            pixels = bits;
            capacity = next;
        }

        public void Dispose()
        {
            if (bitmap != IntPtr.Zero) { SelectObject(dc,original); DeleteObject(bitmap); bitmap=IntPtr.Zero; }
            if (dc != IntPtr.Zero) { DeleteDC(dc); dc=IntPtr.Zero; }
        }
    }
}

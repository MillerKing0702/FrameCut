using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace FrameCutDesktop
{
    // A top-down desktop DIB is reused throughout the recording. Nothing captures while the recorder is idle.
    internal sealed class RegionFrames : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Header {public uint Size; public int Width,Height;public ushort Planes,Depth;public uint Compression,Bytes;
            public int X,Y;public uint Colors,Important;}
        [DllImport("user32.dll",SetLastError=true)]private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")]private static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
        [DllImport("gdi32.dll",SetLastError=true)]private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll",SetLastError=true)]private static extern IntPtr CreateDIBSection(IntPtr dc,ref Header header,uint usage,out IntPtr bits,IntPtr section,uint offset);
        [DllImport("gdi32.dll")]private static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32.dll")]private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")]private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll",SetLastError=true)]private static extern bool BitBlt(IntPtr dst,int x,int y,int w,int h,IntPtr src,int sx,int sy,uint rop);
        [DllImport("gdi32.dll")]private static extern bool GdiFlush();
        [DllImport("kernel32.dll",EntryPoint="RtlMoveMemory")]internal static extern void Copy(IntPtr dst,IntPtr src,UIntPtr bytes);
        [DllImport("msvcrt.dll",CallingConvention=CallingConvention.Cdecl)]internal static extern int memcmp(IntPtr a,IntPtr b,UIntPtr bytes);

        private IntPtr dc,dib,previous;
        internal readonly Rectangle Area;
        internal readonly int Bytes;
        internal IntPtr Pixels {get;private set;}
        internal Bitmap Image {get;private set;}
        internal RegionFrames(Rectangle area){
            Area=area;Bytes=checked(checked(area.Width*area.Height)*4);
            try{
                dc=CreateCompatibleDC(IntPtr.Zero);if(dc==IntPtr.Zero)throw new Win32Exception();
                var header=new Header{Size=(uint)Marshal.SizeOf(typeof(Header)),Width=area.Width,Height=-area.Height,Planes=1,Depth=32};
                IntPtr pixels;dib=CreateDIBSection(dc,ref header,0,out pixels,IntPtr.Zero,0);
                if(dib==IntPtr.Zero)throw new Win32Exception();
                previous=SelectObject(dc,dib);if(previous==IntPtr.Zero||previous==new IntPtr(-1))throw new Win32Exception();
                Pixels=pixels;Image=new Bitmap(area.Width,area.Height,area.Width*4,PixelFormat.Format32bppRgb,pixels);
            }catch{Dispose();throw;}
        }
        internal void Read(){
            IntPtr desktop=GetDC(IntPtr.Zero);if(desktop==IntPtr.Zero)throw new Win32Exception();
            try{
                if(!BitBlt(dc,0,0,Area.Width,Area.Height,desktop,Area.Left,Area.Top,0x40cc0020))throw new Win32Exception();
                GdiFlush();
            }finally{ReleaseDC(IntPtr.Zero,desktop);}
        }
        public void Dispose(){
            if(Image!=null){Image.Dispose();Image=null;}
            if(previous!=IntPtr.Zero&&previous!=new IntPtr(-1))SelectObject(dc,previous);
            if(dib!=IntPtr.Zero){DeleteObject(dib);dib=IntPtr.Zero;}
            if(dc!=IntPtr.Zero){DeleteDC(dc);dc=IntPtr.Zero;}
        }
    }

    internal interface IRecordingWriter : IDisposable
    {
        void Write(RegionFrames frame,long start,long duration);
        void Finish();
    }
}

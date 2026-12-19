using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using FrameCutDesktop;

internal static class GifColorTest
{
    static void Require(bool pass, string reason) { if (!pass) throw new Exception(reason); }
    internal static void Run()
    {
        const int w = 256, h = 8;
        int[] colors = new int[w*h];
        var palette = new GifPixels(w,h);
        for (int i=0; i<colors.Length; i++) colors[i]=(i%w)*65793;
        Require(palette.Update(colors), "missing first frame");
        for (int i=0; i<w; i++) Require(palette.palette[palette.indices[i]]==colors[i], "gray cast");
        colors[0]=0x979797; colors[w-1]=0x808080;
        Require(palette.Update(colors) && palette.transparent && palette.indices[100]==0, "transparent holes");
        Require(!palette.Update(colors), "duplicate frame");
        var size = new Size(w,h);
        using (var data = new MemoryStream())
        using (var region = new RegionFrames(new Rectangle(Point.Empty,size)))
        using (var writer = new GifRecordingWriter(data,size)) {
            for (int k=0; k<12; k++) {
                for (int i=0; i<colors.Length; i++) colors[i]=0x808080;
                colors[w+k*10]=0x979797;
                Marshal.Copy(colors,0,region.Pixels,colors.Length);
                writer.Write(region, k*1000000L,1000000L);
            }
            writer.Finish();
            data.Position=0;
            using (var gif = (Bitmap)Image.FromStream(data)) {
                Require(gif.GetFrameCount(FrameDimension.Time)==12, "12 frames of movement expected");
                for (int k=0; k<12; k++) {
                    gif.SelectActiveFrame(FrameDimension.Time,k);
                    for (int i=0; i<w; i++)
                        Require((gif.GetPixel(i,1).ToArgb() & 0xffffff)==(i==k*10?0x979797:0x808080),"motion or flicker");
                }
            }
        }
        Console.WriteLine("PASS: GIF grays, transparency, motion, identical frames and background stability");
    }
}

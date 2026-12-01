using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace FrameCutDesktop
{
    // For canvases with no accessible children, look for coherent edges on all four sides.
    // The frozen frame is sampled only once; moving the mouse never reads the live desktop.
    internal sealed class VisualRegions
    {
        private const int Step = 2;
        private readonly int width, height;
        private readonly int[] pixels;
        internal VisualRegions(Bitmap frame)
        {
            width = (frame.Width+Step-1)/Step; height = (frame.Height+Step-1)/Step;
            using (var small = new Bitmap(width,height,PixelFormat.Format32bppRgb)) {
                using (var g = Graphics.FromImage(small)) {
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(frame,new Rectangle(0,0,width,height),new Rectangle(0,0,width*Step,height*Step),GraphicsUnit.Pixel);
                }
                var data = small.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,small.PixelFormat);
                try { pixels = new int[width*height]; Marshal.Copy(data.Scan0,pixels,0,pixels.Length); }
                finally { small.UnlockBits(data); }
            }
        }

        private bool Edge(bool vertical,int line,int along)
        {
            int index = vertical ? along*width+line : line*width+along;
            int a=pixels[index], b=pixels[index-(vertical ? 1 : width)];
            return Math.Abs((a&255)-(b&255))+Math.Abs(((a>>8)&255)-((b>>8)&255))+
                Math.Abs(((a>>16)&255)-((b>>16)&255)) >= 54;
        }

        private List<int> Lines(bool vertical, int start, int end, int direction, int along, int from, int to)
        {
            var hits = new List<int>();
            int first = Math.Max(from,along-5), last = Math.Min(to,along+5);
            if (last-first < 4) return hits;
            for (int n=start; direction*(end-n)>=0 && hits.Count<6; n+=direction) {
                int count=0;
                for (int p=first;p<=last;p++) if (Edge(vertical,n,p)) count++;
                if (count*4 >= (last-first+1)*3) {
                    hits.Add(n);
                    n+=direction; // One thick border should yield one candidate on this side.
                }
            }
            return hits;
        }

        private bool Supported(bool vertical,int line,int begin,int end)
        {
            int samples=0, hits=0;
            for (int i=begin+2;i<end-2;i+=Math.Max(1,(end-begin)/20)) {
                samples++; if (Edge(vertical,line,i)) hits++;
            }
            return samples>=3 && hits*4>=samples*3;
        }

        internal Rectangle At(Point p,Rectangle limit)
        {
            int x=p.X/Step,y=p.Y/Step;
            int l=Math.Max(1,limit.Left/Step), t=Math.Max(1,limit.Top/Step);
            int r=Math.Min(width-1,(limit.Right-1)/Step), b=Math.Min(height-1,(limit.Bottom-1)/Step);
            if (x<l || x>=r || y<t || y>=b) return Rectangle.Empty;
            var left=Lines(true,x,Math.Max(l,x-520),-1,y,t,b);
            var right=Lines(true,x+1,Math.Min(r,x+520),1,y,t,b);
            if (left.Count==0 || right.Count==0) return Rectangle.Empty;
            var top=Lines(false,y,Math.Max(t,y-360),-1,x,l,r);
            var bottom=Lines(false,y+1,Math.Min(b,y+360),1,x,l,r);
            Rectangle best=Rectangle.Empty;
            foreach(int a in left) foreach(int z in right) foreach(int u in top) foreach(int v in bottom) {
                int w=z-a,h=v-u;
                if (w<12 || h<9 || (best.Width>0 && w*h >= best.Width*best.Height)) continue;
                if (Supported(true,a,u,v) && Supported(true,z,u,v) && Supported(false,u,a,z) && Supported(false,v,a,z))
                    best=Rectangle.FromLTRB(a,u,z,v);
            }
            return best.IsEmpty ? Rectangle.Empty : new Rectangle(best.X*Step,best.Y*Step,best.Width*Step,best.Height*Step);
        }
    }
}

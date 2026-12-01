using System;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace FrameCutDesktop
{
    // Layered input toolbars sometimes report a much larger transparent host and no accessible children.
    // Check the frozen pixels once, and only for small, toolbar-shaped IME windows.
    internal static class ToolbarEdges
    {
        internal static Rectangle Find(Bitmap desktop, Rectangle box)
        {
            if (desktop == null || box.Width < 70 || box.Height < 18 || box.Width < box.Height * 1.5 ||
                box.Width > 1100 || box.Height > 240) return box;
            int w = box.Width, h = box.Height;
            int[] pixels = new int[w*h];
            using (var crop = desktop.Clone(box, PixelFormat.Format32bppRgb)) {
                var data = crop.LockBits(new Rectangle(0,0,w,h), ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
                try { Marshal.Copy(data.Scan0, pixels, 0, pixels.Length); }
                finally { crop.UnlockBits(data); }
            }
            // Use coherent long edges, so glyphs and rounded corners do not define the crop.
            var horizontal = new double[h+1];
            for (int y = 1; y < h; y++) {
                int hits = 0;
                for (int x = 4; x < w-4; x += 3)
                    if (Contrast(pixels[y*w+x],pixels[(y-1)*w+x]) >= 12) hits++;
                horizontal[y] = 3.0 * hits/(w-8);
            }
            Rectangle best = box;
            double bestScore = 0;
            var edges = new List<int> { 0, h };
            foreach (int y in Enumerable.Range(1,h-1).Where(y => horizontal[y] >= .48).OrderByDescending(y => horizontal[y])) {
                if (edges.All(existing => Math.Abs(existing-y) >= 3)) edges.Add(y);
                if (edges.Count >= 9) break;
            }
            edges.Sort();
            foreach (int top in edges) {
                foreach (int bottom in edges) {
                    if (bottom-top < 15) continue;
                    if (top == 0 && bottom == h) continue;
                    int left = 0, right = w;
                    double leftStrength = 0, rightStrength = 0;
                    for (int x = 1; x < w; x++) {
                        if (x > w/4 && x < w*3/4) continue;
                        int hits = 0;
                        for (int y = top+3; y < bottom-3; y+=2)
                            if (Contrast(pixels[y*w+x],pixels[y*w+x-1]) >= 12) hits++;
                        double strength = Math.Min(1, hits*2.0/(bottom-top-6));
                        if (x <= w/4 && leftStrength < .72 && strength > leftStrength) { left = x; leftStrength = strength; }
                        if (x >= w*3/4 && (strength >= .72 || strength >= rightStrength)) { right = x; rightStrength = strength; }
                    }
                    if (leftStrength < .48 && rightStrength < .48) continue;
                    if (leftStrength < .48) left = 0;
                    if (rightStrength < .48) right = w;
                    if (right-left < 2*(bottom-top)) continue;
                    double score = (top == 0 ? .30 : horizontal[top]) + (bottom == h ? .30 : horizontal[bottom])
                        + leftStrength + rightStrength;
                    if (score <= bestScore) continue;
                    bestScore = score;
                    best = new Rectangle(box.X+left,box.Y+top,right-left,bottom-top);
                }
            }
            return bestScore >= 2.4 ? best : box;
        }

        private static int Contrast(int a, int b)
        {
            return Math.Max(Math.Abs((a & 255)-(b & 255)), Math.Max(Math.Abs(((a>>8)&255)-((b>>8)&255)),
                Math.Abs(((a>>16)&255)-((b>>16)&255))));
        }
    }
}

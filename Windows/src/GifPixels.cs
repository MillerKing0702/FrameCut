using System;

namespace FrameCutDesktop
{
    /* Exact colors for UI frames. For photographs, split a bounded RGB histogram by
     * population and range. Reuse the buffers and never remap unchanged pixels. */
    internal sealed class GifPixels {
        private const int RGB = 32768;
        private readonly int w, h;
        private int mask;
        private readonly int[] previous;
        internal readonly byte[] indices;
        internal readonly int[] palette = new int[256];
        private readonly int[] keys = new int[1024], values = new int[1024];
        private readonly int[] count = new int[RGB + 64], bins = new int[RGB];
        private readonly long[] red = new long[RGB + 64], green = new long[RGB + 64], blue = new long[RGB + 64];
        private readonly int[] first = new int[256], last = new int[256], axis = new int[256], pivot = new int[256];
        private readonly long[] priority = new long[256];
        private int used, colors;
        internal int left, top, right, bottom, depth;
        internal bool transparent;
        private bool started;

        internal GifPixels(int width, int height) {
            w = width;
            h = height;
            previous = new int[checked(w * h)];
            indices = new byte[previous.Length];
        }

        // Input is opaque RGB. A desktop DIB's spare byte is not part of the color.
        internal bool Update(int[] pixels) {
            left = w;
            top = h;
            right = bottom = 0;
            if (started) {
                for (int y = 0, row = 0; y < h; y++, row += w) {
                    int x = 0;
                    while (x < w && ((pixels[row+x] ^ previous[row+x]) & 0xffffff) == 0) x++;
                    if (x == w) continue;
                    if (x < left) left = x;
                    if (y < top) top = y;
                    bottom = y+1;
                    x = w;
                    while (x > right && ((pixels[row+x-1] ^ previous[row+x-1]) & 0xffffff) == 0) x--;
                    if (x > right) right = x;
                }
                if (right == 0) return false;
            } else {
                left = top = 0;
                right = w;
                bottom = h;
            }
            transparent = started;
            colors = transparent ? 1 : 0;
            if (!Exact(pixels)) Reduce(pixels);
            depth = 1;
            while ((1 << depth) < colors) depth++;
            for (int i=colors; i<(1 << depth); i++) palette[i]=0;
            if (transparent) palette[0]=0;
            for (int y = top; y < bottom; y++) {
                int p = y*w + left;
                Array.Copy(pixels, p, previous, p, right-left);
            }
            started = true;
            return true;
        }

        private bool Exact(int[] pixels) {
            for (int i = 0; i < keys.Length; i++) keys[i] = -1;
            int recent = -1, index = 0;
            for (int y = top; y < bottom; y++) {
                int end = y*w + right;
                for (int p = y*w + left; p < end; p++) {
                    int c = pixels[p] & 0xffffff;
                    if (transparent && c == (previous[p] & 0xffffff)) { indices[p] = 0; continue; }
                    if (c != recent) {
                        int slot = (int)(unchecked((uint)c * 0x9e3779b9u) >> 22);
                        while (keys[slot] >= 0 && keys[slot] != c) slot = (slot + 1) & 1023;
                        if (keys[slot] < 0) {
                            if (colors == 256) return false;
                            keys[slot] = c;
                            values[slot] = colors;
                            palette[colors++] = c;
                        }
                        index = values[slot];
                        recent = c;
                    }
                    indices[p] = (byte)index;
                }
            }
            return true;
        }

        private int Bin(int c) {
            int r = (c >> 16) & 255, g = (c >> 8) & 255, b = c & 255;
            if (r == g && g == b) return RGB + (r >> 2);
            return (((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3)) & mask;
        }

        private void Reduce(int[] pixels) {
            // Bound the split cost of large photographic frames to 4096 occupied bins.
            // Colors are still averaged at full precision. UI frames bypass this path.
            mask = (right-left)*(bottom-top) >= 262144 ? 0x7bde : 0x7fff;
            Array.Clear(count, 0, count.Length);
            used = 0;
            for (int y = top; y < bottom; y++) {
                int end = y*w + right;
                for (int p = y*w + left; p < end; p++) {
                    int c = pixels[p];
                    if (transparent && ((c ^ previous[p]) & 0xffffff) == 0) continue;
                    int k = Bin(c);
                    if (count[k]++ == 0) {
                        if (k < RGB) bins[used++] = k;
                        red[k] = green[k] = blue[k] = 0;
                    }
                    red[k] += (c >> 16) & 255;
                    green[k] += (c >> 8) & 255;
                    blue[k] += c & 255;
                }
            }
            // Keep neutrals out of colored boxes. Reuse count as a lookup table after splitting.
            colors = transparent ? 1 : 0;
            for (int k = RGB; k < RGB+64; k++) {
                if (count[k] == 0) continue;
                palette[colors] = (int)((red[k]+count[k]/2)/count[k]) * 0x010101;
                count[k] = colors++;
            }
            int boxes = 0;
            if (used > 0) {
                Measure(0, 0, used);
                boxes = 1;
            }
            while (boxes < used && boxes+colors < 256) {
                int best = 0;
                for (int i = 1; i < boxes; i++) if (priority[i] > priority[best]) best = i;
                int lo = first[best], hi = last[best], shift = axis[best], cut = pivot[best];
                int mid = lo;
                for (int i = lo; i < hi; i++) {
                    int k = bins[i];
                    if (((k >> shift) & 31) <= cut) {
                        bins[i] = bins[mid];
                        bins[mid++] = k;
                    }
                }
                Measure(best, lo, mid);
                Measure(boxes++, mid, hi);
            }
            for (int i = 0; i < boxes; i++) {
                long r = 0, g = 0, b = 0, n = 0;
                for (int j = first[i]; j < last[i]; j++) {
                    int k = bins[j];
                    r += red[k]; g += green[k]; b += blue[k]; n += count[k];
                    count[k] = colors;
                }
                palette[colors++] = ((int)((r+n/2)/n) << 16) | ((int)((g+n/2)/n) << 8) | (int)((b+n/2)/n);
            }
            for (int y = top; y < bottom; y++) {
                int end = y*w + right;
                for (int p = y*w + left; p < end; p++) {
                    int c = pixels[p];
                    indices[p] = (byte)(transparent && ((c ^ previous[p]) & 0xffffff) == 0 ? 0 : count[Bin(c)]);
                }
            }
        }

        // The pivot is strictly below the maximum, so both children are non-empty.
        private void Measure(int id, int lo, int hi) {
            first[id] = lo;
            last[id] = hi;
            priority[id] = 0;
            if (hi-lo < 2) return;
            int rMin=31, gMin=31, bMin=31, rMax=0, gMax=0, bMax=0;
            long rSum=0, gSum=0, bSum=0, total=0;
            for (int i=lo; i<hi; i++) {
                int k=bins[i], r=k>>10, g=(k>>5)&31, b=k&31;
                if (r<rMin) rMin=r;
                if (r>rMax) rMax=r;
                if (g<gMin) gMin=g;
                if (g>gMax) gMax=g;
                if (b<bMin) bMin=b;
                if (b>bMax) bMax=b;
                long n=count[k];
                rSum+=r*n; gSum+=g*n; bSum+=b*n; total+=n;
            }
            int dr=(rMax-rMin)*5, dg=(gMax-gMin)*6, db=(bMax-bMin)*4;
            int distance = dr>dg ? (dr>db?dr:db) : (dg>db?dg:db);
            priority[id] = distance*distance*total;
            axis[id] = distance==db ? 0 : distance==dg ? 5 : 10;
            pivot[id] = (int)((distance==db ? bSum : distance==dg ? gSum : rSum)/total);
        }
    }
}

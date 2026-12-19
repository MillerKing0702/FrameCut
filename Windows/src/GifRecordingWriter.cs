using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace FrameCutDesktop
{
    // The same palette and delta rules apply to live recordings and exported clips.
    internal sealed class GifRecordingWriter : IRecordingWriter
    {
        private readonly BinaryWriter output;
        private readonly GifPixels frame;
        private readonly int w;
        private readonly int[] current;
        private GCHandle pin;
        private readonly int[] keys = new int[8192], codes = new int[8192];
        private readonly byte[] block = new byte[256];
        private int used, bits, bitCount;
        private long delayPos = -1, startCs, endCs;
        private bool finished;
        private const long Centisecond = TimeSpan.TicksPerMillisecond * 10;

        internal GifRecordingWriter(Stream stream, Size size)
        {
            if (size.Width < 1 || size.Height < 1 || size.Width > 65535 || size.Height > 65535)
                throw new ArgumentOutOfRangeException("size");
            if (!stream.CanSeek) throw new ArgumentException("GIF output must support seeking.");
            w = size.Width;
            frame = new GifPixels(w, size.Height);
            current = new int[checked(w*size.Height)];
            output = new BinaryWriter(stream, Encoding.ASCII, true);
            output.Write(Encoding.ASCII.GetBytes("GIF89a"));
            Word(w); Word(size.Height);
            output.Write(new byte[]{0xf0,0,0,0,0,0,255,255,255,0x21,0xff,11});
            output.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
            output.Write(new byte[]{3,1,0,0,0});
            pin = GCHandle.Alloc(current, GCHandleType.Pinned);
        }

        private void Word(int n) { output.Write((ushort)n); }
        private void Delay(long cs)
        {
            if (delayPos < 0) return;
            long pos = output.BaseStream.Position;
            output.BaseStream.Position = delayPos;
            Word((int)Math.Max(1, cs-startCs));
            output.BaseStream.Position = pos;
        }

        private void Control(long cs, bool transparent)
        {
            Delay(cs);
            delayPos = output.BaseStream.Position + 4;
            startCs = cs;
            output.Write(new byte[]{0x21,0xf9,4,(byte)(transparent?5:4)});
            Word(1); Word(0);
            output.Write((byte)0x2c);
        }

        private void Extend(long cs)
        {
            while (delayPos >= 0 && cs-startCs > 65535) {
                Control(startCs+65535, true);
                Word(0); Word(0); Word(1); Word(1);
                output.Write(new byte[]{0,2,2,0x44,1,0});
            }
        }

        public void Write(RegionFrames source, long start, long duration)
        {
            long cs = (start+Centisecond/2)/Centisecond;
            endCs = (start+duration+Centisecond/2)/Centisecond;
            Extend(cs);
            if (delayPos >= 0 && RegionFrames.memcmp(source.Pixels, pin.AddrOfPinnedObject(),
                    (UIntPtr)(uint)source.Bytes) == 0) return;
            Marshal.Copy(source.Pixels, current, 0, current.Length);
            if (!frame.Update(current)) return;
            Control(cs, frame.transparent);
            Word(frame.left); Word(frame.top);
            Word(frame.right-frame.left); Word(frame.bottom-frame.top);
            output.Write((byte)(0x80 | (frame.depth-1)));
            for (int i = 0; i < (1 << frame.depth); i++) {
                int c = frame.palette[i];
                output.Write((byte)(c >> 16)); output.Write((byte)(c >> 8)); output.Write((byte)c);
            }
            int depth = Math.Max(2, frame.depth);
            output.Write((byte)depth);
            Compress(depth);
        }

        private void Compress(int depth) {
            int clear = 1 << depth, next = clear + 2, width = depth + 1;
            int prefix = -1;
            bits = bitCount = used = 0;
            for (int i = 0; i < keys.Length; i++) keys[i] = -1;
            Code(clear, width);
            for (int y = frame.top; y < frame.bottom; y++) {
                int end = y*w + frame.right;
                for (int p = y*w + frame.left; p < end; p++) {
                    int k = frame.indices[p] & 255;
                    if (prefix < 0) { prefix = k; continue; }
                    int key = (prefix << 8) | k;
                    int slot = (int)(unchecked((uint)key * 0x9e3779b9u) >> 19);
                    while (keys[slot] != -1 && keys[slot] != key) slot = (slot + 1) & 8191;
                    if (keys[slot] == key) { prefix = codes[slot]; continue; }
                    Code(prefix, width);
                    if (next == (1 << width) && width < 12) width++;
                    if (next < 4096) {
                        keys[slot] = key;
                        codes[slot] = next++;
                    } else {
                        Code(clear, width);
                        for (int i = 0; i < keys.Length; i++) keys[i] = -1;
                        next = clear + 2;
                        width = depth + 1;
                    }
                    prefix = k;
                }
            }
            Code(prefix, width);
            if (next == (1 << width) && width < 12) width++;
            Code(clear + 1, width);
            if (bitCount > 0) Put(bits);
            FlushBlock();
            output.Write((byte)0);
        }

        private void Code(int value, int width) {
            bits |= value << bitCount;
            bitCount += width;
            while (bitCount >= 8) {
                Put(bits);
                bits >>= 8;
                bitCount -= 8;
            }
        }

        private void Put(int value) {
            block[++used] = (byte)value;
            if (used == 255) FlushBlock();
        }

        private void FlushBlock() {
            if (used == 0) return;
            block[0] = (byte)used;
            output.Write(block, 0, used+1);
            used = 0;
        }

        public void Finish()
        {
            if (finished) return;
            Extend(endCs);
            Delay(endCs);
            output.Write((byte)0x3b);
            output.Flush();
            finished = true;
        }

        public void Dispose()
        {
            if (pin.IsAllocated) pin.Free();
            output.Dispose();
        }
    }
}

package app.framecut;

import java.io.*;
import java.util.Arrays;

/** GIF89a with per-rectangle palettes, transparent holes and a bounded LZW dictionary. */
final class GifFile implements Closeable {
    private final RandomAccessFile file;
    private final BufferedOutputStream out;
    private final GifPixels frame;
    private final int w;
    private final int[] keys = new int[8192], codes = new int[8192];
    private final byte[] block = new byte[256];
    private int used, bits, bitCount;
    private long delayPos = -1, startCs;

    GifFile(File f, int w, int h) throws IOException {
        if (w < 1 || h < 1 || w > 65535 || h > 65535)
            throw new IOException(L.pick("GIF 尺寸不受支持", "Unsupported GIF dimensions"));
        this.w = w;
        frame = new GifPixels(w, h);
        file = new RandomAccessFile(f, "rw");
        out = new BufferedOutputStream(new OutputStream() {
            public void write(int b) throws IOException { file.write(b); }
            public void write(byte[] b, int offset, int n) throws IOException { file.write(b, offset, n); }
        }, 32768);
        try {
            file.setLength(0);
            file.writeBytes("GIF89a");
            word(w); word(h);
            out.write(new byte[]{(byte)0xf0,0,0,0,0,0,-1,-1,-1,0x21,-1,11});
            out.write("NETSCAPE2.0".getBytes(java.nio.charset.StandardCharsets.US_ASCII));
            out.write(new byte[]{3,1,0,0,0});
        } catch (IOException e) {
            file.close();
            throw e;
        }
    }

    private void word(int n) throws IOException { out.write(n); out.write(n >> 8); }

    private void control(long cs, boolean transparent) throws IOException {
        out.flush();
        long pos = file.getFilePointer();
        if (delayPos >= 0) {
            file.seek(delayPos);
            file.writeShort(Short.reverseBytes((short)Math.max(1, cs-startCs)));
            file.seek(pos);
        }
        delayPos = pos + 4;
        startCs = cs;
        out.write(0x21); out.write(0xf9); out.write(4); out.write(transparent ? 5 : 4);
        word(1); word(0);
        out.write(0x2c);
    }

    private void extend(long cs) throws IOException {
        while (delayPos >= 0 && cs-startCs > 65535) placeholder(startCs+65535);
    }

    private void placeholder(long cs) throws IOException {
        control(cs, true);
        word(0); word(0); word(1); word(1);
        out.write(new byte[]{0,2,2,0x44,1,0});
    }

    void hold(long millis) throws IOException {
        long cs = (millis+5)/10;
        extend(cs);
        if (delayPos >= 0 && cs-startCs >= 500) placeholder(cs);
    }

    void frame(int[] pixels, long millis) throws IOException {
        if (!frame.update(pixels)) { hold(millis); return; }
        long cs = delayPos < 0 ? 0 : (millis+5)/10;
        extend(cs);
        control(cs, frame.transparent);
        word(frame.left); word(frame.top);
        word(frame.right-frame.left); word(frame.bottom-frame.top);
        out.write(0x80 | (frame.depth-1));
        for (int i = 0; i < (1 << frame.depth); i++) {
            int c = frame.palette[i];
            out.write(c >> 16); out.write(c >> 8); out.write(c);
        }
        int depth = Math.max(2, frame.depth);
        out.write(depth);
        compress(depth);
    }

    private void compress(int depth) throws IOException {
        int clear = 1 << depth, next = clear + 2, width = depth + 1;
        int prefix = -1;
        bits = bitCount = used = 0;
        Arrays.fill(keys, -1);
        code(clear, width);
        for (int y = frame.top; y < frame.bottom; y++) {
            int end = y*w + frame.right;
            for (int p = y*w + frame.left; p < end; p++) {
                int k = frame.indices[p] & 255;
                if (prefix < 0) { prefix = k; continue; }
                int key = (prefix << 8) | k;
                int slot = (key * 0x9e3779b9) >>> 19;
                while (keys[slot] != -1 && keys[slot] != key) slot = (slot + 1) & 8191;
                if (keys[slot] == key) { prefix = codes[slot]; continue; }
                code(prefix, width);
                if (next == (1 << width) && width < 12) width++;
                if (next < 4096) {
                    keys[slot] = key;
                    codes[slot] = next++;
                } else {
                    code(clear, width);
                    Arrays.fill(keys, -1);
                    next = clear + 2;
                    width = depth + 1;
                }
                prefix = k;
            }
        }
        code(prefix, width);
        if (next == (1 << width) && width < 12) width++;
        code(clear + 1, width);
        if (bitCount > 0) put(bits);
        flushBlock();
        out.write(0);
    }

    private void code(int value, int width) throws IOException {
        bits |= value << bitCount;
        bitCount += width;
        while (bitCount >= 8) {
            put(bits);
            bits >>>= 8;
            bitCount -= 8;
        }
    }

    private void put(int value) throws IOException {
        block[++used] = (byte)value;
        if (used == 255) flushBlock();
    }

    private void flushBlock() throws IOException {
        if (used == 0) return;
        block[0] = (byte)used;
        out.write(block, 0, used+1);
        used = 0;
    }

    void finish(long ms) throws IOException {
        long cs = (ms+5)/10;
        extend(cs);
        out.write(0x3b);
        out.flush();
        if (delayPos >= 0) {
            file.seek(delayPos);
            file.writeShort(Short.reverseBytes((short)Math.max(1, cs-startCs)));
            file.seek(file.length());
        }
    }

    public void close() throws IOException {
        try { out.close(); } finally { file.close(); }
    }
}

package app.framecut;

import android.graphics.Bitmap;
import android.graphics.PixelFormat;
import android.hardware.display.DisplayManager;
import android.hardware.display.VirtualDisplay;
import android.media.Image;
import android.media.ImageReader;
import android.media.projection.MediaProjection;
import android.os.Handler;
import android.os.HandlerThread;
import android.util.Log;

import java.nio.ByteBuffer;

final class ProjectionFrames {
    interface Result {
        void accept(Bitmap bitmap);
    }

    private static final String TAG = "FrameCut";
    private final Handler main;
    private final VirtualDisplay display;
    private HandlerThread thread;
    private Handler readerHandler;
    private Request pending;

    ProjectionFrames(MediaProjection projection, int width, int height, int density, Handler main) {
        this.main = main;
        display = projection.createVirtualDisplay("FrameCut", width, height, density,
                DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR, null, null, main);
        if (display == null) throw new IllegalStateException("Virtual display unavailable");
    }

    void recordSurface(android.view.Surface surface,int width,int height,int density){
        suspend();display.resize(width,height,density);display.setSurface(surface);
    }
    void stopRecordingSurface(){try{display.setSurface(null);}catch(RuntimeException ignored){}}
    void capture(int width, int height, int density, Result result) {
        cancel();
        if (thread == null) {
            thread = new HandlerThread("screen-frame");
            thread.start();
            readerHandler = new Handler(thread.getLooper());
        }
        Request request = new Request(ImageReader.newInstance(width, height, PixelFormat.RGBA_8888, 2), result);
        pending = request;
        try {
            request.reader.setOnImageAvailableListener(reader -> onImage(request, reader), readerHandler);
            display.resize(width, height, density);
            display.setSurface(request.reader.getSurface());
            main.postDelayed(request.timeout, 2500);
        } catch (RuntimeException e) {
            Log.w(TAG, "Cannot attach capture surface", e);
            finish(request, null);
        }
    }

    private void onImage(Request request, ImageReader reader) {
        if (request.delivered) return;
        Bitmap bitmap;
        try (Image image = reader.acquireLatestImage()) {
            if (image == null) return;
            request.delivered = true;
            bitmap = readBitmap(image);
        } catch (RuntimeException | OutOfMemoryError e) {
            Log.w(TAG, "Cannot read screen frame", e);
            request.delivered = true;
            bitmap = null;
        }
        Bitmap frame = bitmap;
        main.post(() -> finish(request, frame));
    }

    private static Bitmap readBitmap(Image image) {
        int width = image.getWidth();
        int height = image.getHeight();
        Image.Plane plane = image.getPlanes()[0];
        int rowBytes = plane.getPixelStride() * width;
        ByteBuffer rgba = plane.getBuffer();
        if (plane.getRowStride() != rowBytes) {
            ByteBuffer packed = ByteBuffer.allocate(rowBytes * height);
            int initialOffset = rgba.position();
            for (int row = 0; row < height; row++) {
                int start = initialOffset + row * plane.getRowStride();
                rgba.limit(start + rowBytes);
                rgba.position(start);
                packed.put(rgba);
            }
            packed.flip();
            rgba = packed;
        }
        Bitmap bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888);
        bitmap.copyPixelsFromBuffer(rgba);
        return bitmap;
    }

    private void finish(Request request, Bitmap bitmap) {
        if (request != pending) {
            if (bitmap != null) bitmap.recycle();
            return;
        }
        cancel();
        request.result.accept(bitmap);
    }

    private void cancel() {
        if (pending == null) return;
        Request request = pending;
        pending = null;
        main.removeCallbacks(request.timeout);
        try {
            display.setSurface(null);
        } catch (RuntimeException e) {
            Log.w(TAG, "Cannot detach capture surface", e);
        }
        request.reader.setOnImageAvailableListener(null, null);
        // Serialize close with the worker so an image being copied stays valid.
        readerHandler.post(request.reader::close);
    }

    void suspend() {
        cancel();
        if (thread == null) return;
        thread.quitSafely();
        thread = null;
        readerHandler = null;
    }

    void close() {
        suspend();
        display.release();
    }

    private final class Request {
        final ImageReader reader;
        final Result result;
        final Runnable timeout = () -> finish(this, null);
        boolean delivered;

        Request(ImageReader reader, Result result) {
            this.reader = reader;
            this.result = result;
        }
    }
}

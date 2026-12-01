package app.framecut;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.Rect;
import android.graphics.RectF;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewConfiguration;

import java.util.ArrayList;

final class CropCanvas extends View {
    private static final int LEFT = 1;
    private static final int TOP = 2;
    private static final int RIGHT = 4;
    private static final int BOTTOM = 8;

    private enum Gesture { NONE, SELECT, MOVE, RESIZE, INK }

    private final Bitmap frame;
    private final Runnable selectionChanged;
    private final RectF image;
    private final RectF selection = new RectF();
    private final RectF beforeDrag = new RectF();
    private final RectF screenImage = new RectF();
    private final Paint bitmapPaint = new Paint(Paint.FILTER_BITMAP_FLAG);
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final ArrayList<Stroke> strokes = new ArrayList<>();
    private final int slop;
    private float scale = 1;
    private int pointer = MotionEvent.INVALID_POINTER_ID;
    private float startX;
    private float startY;
    private int edges;
    private boolean dragged;
    private boolean drawing;
    private int color = 0xffff4545;
    private Stroke active;
    private Gesture gesture = Gesture.NONE;

    CropCanvas(Context context, Bitmap frame, Runnable selectionChanged) {
        super(context);
        this.frame = frame;
        this.selectionChanged = selectionChanged;
        image = new RectF(0, 0, frame.getWidth(), frame.getHeight());
        slop = ViewConfiguration.get(context).getScaledTouchSlop();
        setContentDescription("定格画面");
    }

    boolean hasSelection() {
        return !selection.isEmpty();
    }

    float selectionTop() {
        return screenImage.top + selection.top * scale;
    }

    float selectionBottom() {
        return screenImage.top + selection.bottom * scale;
    }

    void setDrawing(boolean drawing) {
        this.drawing = drawing;
        invalidate();
    }

    void setColor(int color) {
        this.color = color;
    }

    void undo() {
        if (!strokes.isEmpty()) strokes.remove(strokes.size() - 1);
        invalidate();
    }

    @Override
    protected void onSizeChanged(int width, int height, int oldWidth, int oldHeight) {
        if (width == 0 || height == 0) return;
        scale = Math.min(width / image.width(), height / image.height());
        float left = (width - image.width() * scale) / 2;
        float top = (height - image.height() * scale) / 2;
        screenImage.set(left, top, left + image.width() * scale, top + image.height() * scale);
    }

    @Override
    protected void onDraw(Canvas canvas) {
        canvas.drawColor(Color.BLACK);
        canvas.drawBitmap(frame, null, screenImage, bitmapPaint);
        paint.setStyle(Paint.Style.FILL);
        paint.setColor(0x990e1613);
        if (!hasSelection()) {
            canvas.drawRect(screenImage, paint);
            return;
        }

        canvas.save();
        canvas.translate(screenImage.left, screenImage.top);
        canvas.scale(scale, scale);
        drawStrokes(canvas, selection);
        canvas.restore();

        RectF box = new RectF(screenImage.left + selection.left * scale, selectionTop(),
                screenImage.left + selection.right * scale, selectionBottom());
        canvas.drawRect(screenImage.left, screenImage.top, screenImage.right, box.top, paint);
        canvas.drawRect(screenImage.left, box.bottom, screenImage.right, screenImage.bottom, paint);
        canvas.drawRect(screenImage.left, box.top, box.left, box.bottom, paint);
        canvas.drawRect(box.right, box.top, screenImage.right, box.bottom, paint);
        paint.setStyle(Paint.Style.STROKE);
        paint.setStrokeWidth(Ui.dp(getContext(), 1.5f));
        paint.setColor(Ui.MINT);
        canvas.drawRect(box, paint);
        if (!drawing && gesture != Gesture.SELECT) {
            paint.setStyle(Paint.Style.FILL);
            float radius = Ui.dp(getContext(), 4);
            canvas.drawCircle(box.left, box.top, radius, paint);
            canvas.drawCircle(box.right, box.top, radius, paint);
            canvas.drawCircle(box.left, box.bottom, radius, paint);
            canvas.drawCircle(box.right, box.bottom, radius, paint);
        }
    }

    Bitmap renderSelection() {
        Rect crop = new Rect();
        selection.roundOut(crop);
        Bitmap output = Bitmap.createBitmap(crop.width(), crop.height(), Bitmap.Config.ARGB_8888);
        Canvas canvas = new Canvas(output);
        canvas.drawBitmap(frame, crop, new Rect(0, 0, crop.width(), crop.height()), bitmapPaint);
        canvas.translate(-crop.left, -crop.top);
        drawStrokes(canvas, new RectF(crop));
        return output;
    }

    private void drawStrokes(Canvas canvas, RectF clip) {
        canvas.save();
        canvas.clipRect(clip);
        for (Stroke stroke : strokes) stroke.draw(canvas, paint);
        if (active != null) active.draw(canvas, paint);
        canvas.restore();
        paint.setStyle(Paint.Style.FILL);
        paint.setColor(0x990e1613);
    }

    @Override
    public boolean onTouchEvent(MotionEvent event) {
        switch (event.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
                pointer = event.getPointerId(0);
                startX = x(event.getX());
                startY = y(event.getY());
                beforeDrag.set(selection);
                dragged = false;
                if (drawing) {
                    if (!selection.contains(startX, startY)) return true;
                    active = new Stroke(color, Ui.dp(getContext(), 3.5f) / scale, startX, startY);
                    gesture = Gesture.INK;
                } else {
                    edges = hitEdges(startX, startY);
                    if (edges != 0) gesture = Gesture.RESIZE;
                    else if (selection.contains(startX, startY)) gesture = Gesture.MOVE;
                    else gesture = Gesture.SELECT;
                }
                invalidate();
                return true;
            case MotionEvent.ACTION_MOVE:
                int index = event.findPointerIndex(pointer);
                if (index >= 0) {
                    if (active != null) {
                        for (int h = 0; h < event.getHistorySize(); h++) {
                            active.add(x(event.getHistoricalX(index, h)), y(event.getHistoricalY(index, h)));
                        }
                    }
                    update(x(event.getX(index)), y(event.getY(index)));
                }
                return true;
            case MotionEvent.ACTION_POINTER_UP:
                if (event.getPointerId(event.getActionIndex()) != pointer) return true;
                finish(event, event.getActionIndex());
                return true;
            case MotionEvent.ACTION_UP:
                if (pointer != MotionEvent.INVALID_POINTER_ID) finish(event, 0);
                return true;
            case MotionEvent.ACTION_CANCEL:
                if (pointer != MotionEvent.INVALID_POINTER_ID) selection.set(beforeDrag);
                resetGesture();
                selectionChanged.run();
                return true;
            default:
                return true;
        }
    }

    private void finish(MotionEvent event, int index) {
        update(x(event.getX(index)), y(event.getY(index)));
        if (active != null) {
            active.end();
            strokes.add(active);
        }
        if (gesture == Gesture.SELECT && dragged) {
            float minimum = Ui.dp(getContext(), 7) / scale;
            if (selection.width() < minimum || selection.height() < minimum) selection.set(beforeDrag);
            else strokes.clear();
        }
        if (!dragged) performClick();
        resetGesture();
        selectionChanged.run();
    }

    @Override
    public boolean performClick() {
        super.performClick();
        return true;
    }

    private void resetGesture() {
        pointer = MotionEvent.INVALID_POINTER_ID;
        gesture = Gesture.NONE;
        active = null;
        invalidate();
    }

    private void update(float x, float y) {
        if (active != null) {
            active.add(x, y);
        } else {
            float dx = x - startX;
            float dy = y - startY;
            if (!dragged && Math.hypot(dx, dy) * scale < slop) return;
            dragged = true;
            switch (gesture) {
                case SELECT:
                    selection.set(Math.min(startX, x), Math.min(startY, y), Math.max(startX, x), Math.max(startY, y));
                    break;
                case MOVE:
                    selection.set(beforeDrag);
                    selection.offset(clamp(dx, -beforeDrag.left, image.right - beforeDrag.right),
                            clamp(dy, -beforeDrag.top, image.bottom - beforeDrag.bottom));
                    break;
                case RESIZE:
                    resize(dx, dy);
                    break;
                default:
                    break;
            }
        }
        invalidate();
    }

    private void resize(float dx, float dy) {
        float minWidth = Math.min(beforeDrag.width(), Ui.dp(getContext(), 12) / scale);
        float minHeight = Math.min(beforeDrag.height(), Ui.dp(getContext(), 12) / scale);
        if ((edges & LEFT) != 0) selection.left = clamp(beforeDrag.left + dx, 0, beforeDrag.right - minWidth);
        if ((edges & TOP) != 0) selection.top = clamp(beforeDrag.top + dy, 0, beforeDrag.bottom - minHeight);
        if ((edges & RIGHT) != 0) selection.right = clamp(beforeDrag.right + dx, beforeDrag.left + minWidth, image.right);
        if ((edges & BOTTOM) != 0) selection.bottom = clamp(beforeDrag.bottom + dy, beforeDrag.top + minHeight, image.bottom);
    }

    private int hitEdges(float x, float y) {
        float distance = Ui.dp(getContext(), 15) / scale;
        if (!hasSelection() || x < selection.left - distance || x > selection.right + distance
                || y < selection.top - distance || y > selection.bottom + distance) return 0;
        float left = Math.abs(x - selection.left);
        float right = Math.abs(x - selection.right);
        float top = Math.abs(y - selection.top);
        float bottom = Math.abs(y - selection.bottom);
        int result = 0;
        if (Math.min(left, right) < distance) result |= left < right ? LEFT : RIGHT;
        if (Math.min(top, bottom) < distance) result |= top < bottom ? TOP : BOTTOM;
        return result;
    }

    private float x(float screenX) {
        return clamp((screenX - screenImage.left) / scale, 0, image.right);
    }

    private float y(float screenY) {
        return clamp((screenY - screenImage.top) / scale, 0, image.bottom);
    }

    static float clamp(float value, float min, float max) {
        return Math.max(min, Math.min(max, value));
    }

    private static final class Stroke {
        private final int color;
        private final float width;
        private final Path path = new Path();
        private float lastX;
        private float lastY;
        private boolean line;

        Stroke(int color, float width, float x, float y) {
            this.color = color;
            this.width = width;
            lastX = x;
            lastY = y;
            path.moveTo(x, y);
        }

        void add(float x, float y) {
            if (x == lastX && y == lastY) return;
            path.quadTo(lastX, lastY, (lastX + x) / 2, (lastY + y) / 2);
            lastX = x;
            lastY = y;
            line = true;
        }

        void end() {
            if (line) path.lineTo(lastX, lastY);
        }

        void draw(Canvas canvas, Paint paint) {
            paint.setColor(color);
            paint.setStyle(Paint.Style.FILL);
            canvas.drawCircle(lastX, lastY, width / 2, paint);
            if (line) {
                paint.setStyle(Paint.Style.STROKE);
                paint.setStrokeWidth(width);
                paint.setStrokeCap(Paint.Cap.ROUND);
                paint.setStrokeJoin(Paint.Join.ROUND);
                canvas.drawPath(path, paint);
            }
        }
    }
}

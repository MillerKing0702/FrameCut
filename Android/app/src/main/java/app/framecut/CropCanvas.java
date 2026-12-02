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
    private final RectF screenSelection = new RectF();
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
    private boolean drawing,mosaic;
    private android.graphics.BitmapShader tiles;
    private float lensX,lensY;
    private android.content.SharedPreferences brush(){return getContext().getSharedPreferences("brush",0);}
    int width(boolean blocks){return brush().getInt(blocks?"mosaicWidth":"penWidth",blocks?36:4);}
    void width(boolean blocks,int value){brush().edit().putInt(blocks?"mosaicWidth":"penWidth",value).apply();}
    void mosaic(boolean value){mosaic=value;}
    void selectAll(){selection.set(image);selectionChanged.run();invalidate();}
    Rect region(){Rect r=new Rect();region(r);return r;}
    void region(Rect r){selection.roundOut(r);r.intersect(0,0,frame.getWidth(),frame.getHeight());}
    private android.graphics.BitmapShader pattern(){
        if(tiles==null){
            int w=Math.max(1,frame.getWidth()/10), h=Math.max(1,frame.getHeight()/10);
            Bitmap small=Bitmap.createScaledBitmap(frame,w,h,true);
            tiles=new android.graphics.BitmapShader(small,android.graphics.Shader.TileMode.CLAMP,android.graphics.Shader.TileMode.CLAMP);
            android.graphics.Matrix m=new android.graphics.Matrix();m.setScale(frame.getWidth()/(float)w,frame.getHeight()/(float)h);tiles.setLocalMatrix(m);
        }
        return tiles;
    }
    private int color = 0xffff4545;
    private Stroke active;
    private Gesture gesture = Gesture.NONE;

    CropCanvas(Context context, Bitmap frame, Runnable selectionChanged) {
        super(context);
        this.frame = frame;
        this.selectionChanged = selectionChanged;
        image = new RectF(0, 0, frame.getWidth(), frame.getHeight());
        slop = ViewConfiguration.get(context).getScaledTouchSlop();
        setContentDescription(L.pick("定格画面","Frozen screen"));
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

        RectF box = screenSelection;
        box.set(screenImage.left + selection.left * scale, selectionTop(),
                screenImage.left + selection.right * scale, selectionBottom());
        canvas.drawRect(screenImage.left, screenImage.top, screenImage.right, box.top, paint);
        canvas.drawRect(screenImage.left, box.bottom, screenImage.right, screenImage.bottom, paint);
        canvas.drawRect(screenImage.left, box.top, box.left, box.bottom, paint);
        canvas.drawRect(box.right, box.top, screenImage.right, box.bottom, paint);
        paint.setStyle(Paint.Style.STROKE);
        paint.setStrokeWidth(Ui.dp(getContext(), 1.5f));
        paint.setColor(Ui.MINT);
        canvas.drawRect(box, paint);
        if(gesture==Gesture.RESIZE && getContext().getSharedPreferences("settings",0).getBoolean("lens",true)){
            int size=Ui.dp(getContext(),82);
            int l=(int)clamp(lensX-size/2f,0,getWidth()-size),t=(int)clamp(lensY-size-Ui.dp(getContext(),36),0,getHeight()-size);
            int span=Math.max(1,Math.min(24,Math.min(frame.getWidth(),frame.getHeight())));
            int sx=(int)clamp(x(lensX)-span/2f,0,frame.getWidth()-span),sy=(int)clamp(y(lensY)-span/2f,0,frame.getHeight()-span);
            paint.setStyle(Paint.Style.FILL);paint.setColor(Ui.GREEN);canvas.drawRect(l-2,t-2,l+size+2,t+size+2,paint);
            canvas.drawBitmap(frame,new Rect(sx,sy,sx+span,sy+span),new Rect(l,t,l+size,t+size),null);
            paint.setColor(Ui.MINT);canvas.drawCircle(l+size/2f,t+size/2f,2,paint);
        }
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
        lensX=event.getX();lensY=event.getY();
        switch (event.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
                pointer = event.getPointerId(0);
                startX = x(event.getX());
                startY = y(event.getY());
                beforeDrag.set(selection);
                dragged = false;
                if (drawing) {
                    if (!selection.contains(startX, startY)) return true;
                    active = new Stroke(color, width(mosaic), startX, startY,mosaic?pattern():null);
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

    enum Adjust { MOVE, TOP_LEFT, BOTTOM_RIGHT }

    boolean nudge(int dx, int dy, Adjust target) {
        if (selection.isEmpty()) return false;
        float x, y;
        switch (target) {
            case TOP_LEFT:
                x = clamp(dx, -selection.left, selection.width() - 1);
                y = clamp(dy, -selection.top, selection.height() - 1);
                selection.left += x;
                selection.top += y;
                break;
            case BOTTOM_RIGHT:
                x = clamp(dx, 1 - selection.width(), image.right - selection.right);
                y = clamp(dy, 1 - selection.height(), image.bottom - selection.bottom);
                selection.right += x;
                selection.bottom += y;
                break;
            default:
                x = clamp(dx, -selection.left, image.right - selection.right);
                y = clamp(dy, -selection.top, image.bottom - selection.bottom);
                selection.offset(x, y);
        }
        if (x == 0 && y == 0) return false;
        postInvalidateOnAnimation();
        return true;
    }
    private TapRegions tapRegions;
    private void finish(MotionEvent event, int index) {
        update(x(event.getX(index)), y(event.getY(index)));
        if (active != null) {
            active.end(getContext().getSharedPreferences("settings",0).getBoolean("circles",false));
            strokes.add(active);
        }
        if (gesture == Gesture.SELECT && dragged) {
            float minimum = Ui.dp(getContext(), 7) / scale;
            if (selection.width() < minimum || selection.height() < minimum) selection.set(beforeDrag);
            else strokes.clear();
        }
        if(!dragged && gesture==Gesture.SELECT && beforeDrag.isEmpty() && getContext().getSharedPreferences("settings",0).getBoolean("smartTap",true)){
            if(tapRegions==null)tapRegions=new TapRegions(frame);
            Rect found=tapRegions.find((int)startX,(int)startY);
            if(found!=null)selection.set(found);
        }
        if (!selection.isEmpty() && gesture != Gesture.INK) selection.set(region());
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
        private final android.graphics.Shader shader;
        private final float firstX,firstY;
        private long motionAt;
        private int points;

        Stroke(int color, float width, float x, float y,android.graphics.Shader shader) {
            this.shader=shader;firstX=x;firstY=y;motionAt=android.os.SystemClock.uptimeMillis();
            this.color = color;
            this.width = width;
            lastX = x;
            lastY = y;
            path.moveTo(x, y);
        }

        void add(float x, float y) {
            if (x == lastX && y == lastY) return;
            if(Math.hypot(x-lastX,y-lastY)>1)motionAt=android.os.SystemClock.uptimeMillis();points++;
            path.quadTo(lastX, lastY, (lastX + x) / 2, (lastY + y) / 2);
            lastX = x;
            lastY = y;
            line = true;
        }

        void end(boolean smooth) {
            if (line) path.lineTo(lastX, lastY);
            if(smooth&&shader==null&&points>9&&android.os.SystemClock.uptimeMillis()-motionAt>=320){
                RectF b=new RectF();path.computeBounds(b,true);
                if(Math.min(b.width(),b.height())>12 && Math.hypot(lastX-firstX,lastY-firstY)<Math.min(b.width(),b.height())*.24){
                    android.graphics.PathMeasure pm=new android.graphics.PathMeasure(path,false);float[] xy=new float[2];double error=0;
                    for(int i=0;i<32;i++){pm.getPosTan(pm.getLength()*i/32,xy,null);error+=Math.abs(Math.hypot((xy[0]-b.centerX())*2/b.width(),(xy[1]-b.centerY())*2/b.height())-1);}
                    if(error/32<.2){path.reset();path.addOval(b,Path.Direction.CW);lastX=b.right;lastY=b.centerY();}
                }
            }
        }

        void draw(Canvas canvas, Paint paint) {
            paint.setShader(shader);paint.setFilterBitmap(false);paint.setColor(shader==null?color:Color.WHITE);
            paint.setStyle(Paint.Style.FILL);
            canvas.drawCircle(lastX, lastY, width / 2, paint);
            if (line) {
                paint.setStyle(Paint.Style.STROKE);
                paint.setStrokeWidth(width);
                paint.setStrokeCap(Paint.Cap.ROUND);
                paint.setStrokeJoin(Paint.Join.ROUND);
                canvas.drawPath(path, paint);
            }
            paint.setShader(null);
        }
    }
}

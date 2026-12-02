package app.framecut;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Rect;
import android.graphics.RectF;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewConfiguration;
import android.view.WindowManager;

import java.util.function.Supplier;

final class PinWindow extends View {
    private static final int SELECTED_BORDER = 0xffff4555;
    private final Bitmap image;
    private final WindowManager windows;
    private final WindowManager.LayoutParams position;
    private final Supplier<Rect> workspace;
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
    private final RectF photo = new RectF();
    private final int cornerLength;
    private final int touchArea;
    private final int border;
    private final int touchSlop;
    private final Rect initial = new Rect();
    private Rect bounds;
    private float downX;
    private float downY;
    private int horizontal;
    private int vertical;
    private int pointer = MotionEvent.INVALID_POINTER_ID;
    private int number;
    private boolean dragged,scaling;
    private final android.view.ScaleGestureDetector pinch;

    PinWindow(Context context, Bitmap image, WindowManager windows, WindowManager.LayoutParams position,
              Supplier<Rect> workspace, int slot,Rect original) {
        super(context);
        this.image = image;
        this.windows = windows;
        this.position = position;
        this.workspace = workspace;
        cornerLength = Ui.dp(context, 10);
        touchArea = Ui.dp(context, 24);
        border = Ui.dp(context, 2);
        touchSlop = ViewConfiguration.get(context).getScaledTouchSlop();
        setBackground(Ui.outlined(context, Ui.INK, 3, Ui.MINT));
        setElevation(Ui.dp(context, 5));
        Rect area = workspace.get();
        float scale = Math.min(1f, Math.min(area.width() * 0.48f / image.getWidth(),
                area.height() * 0.42f / image.getHeight()));
        position.width = Math.min(area.width(), Math.max(touchArea * 2, Math.round(image.getWidth() * scale)));
        position.height = Math.min(area.height(), Math.max(touchArea * 2, Math.round(image.getHeight() * scale)));
        int offset = Ui.dp(context, 20) * slot;
        position.x = Math.min(area.right - position.width, area.left + offset);
        position.y = Math.min(area.bottom - position.height, area.top + Ui.dp(context, 42) + offset);
        if(original!=null&&area.contains(original)){position.width=original.width();position.height=original.height();position.x=original.left;position.y=original.top;}
        pinch=new android.view.ScaleGestureDetector(context,new android.view.ScaleGestureDetector.SimpleOnScaleGestureListener(){
            @Override public boolean onScaleBegin(android.view.ScaleGestureDetector d){scaling=true;dragged=true;pointer=MotionEvent.INVALID_POINTER_ID;return true;}
            @Override public boolean onScale(android.view.ScaleGestureDetector d){
                Rect a=workspace.get();float factor=d.getScaleFactor();
                float max=Math.min((a.width()*.94f)/position.width,(a.height()*.94f)/position.height);
                float min=Math.min(max,Math.min(1,Ui.dp(context,46)/(float)Math.max(position.width,position.height)));
                if(factor>1&&max<=1)return true;factor=Math.max(min,Math.min(max,factor));
                int oldW=position.width,oldH=position.height;
                position.width=Math.max(1,Math.round(oldW*factor));position.height=Math.max(1,Math.round(oldH*factor));
                position.x=Math.round(CropCanvas.clamp(position.x+d.getFocusX()*(1-factor),a.left,a.right-position.width));
                position.y=Math.round(CropCanvas.clamp(position.y+d.getFocusY()*(1-factor),a.top,a.bottom-position.height));
                windows.updateViewLayout(PinWindow.this,position);return true;
            }
        });
    }

    private float opacity=1;private boolean through;
    boolean isThrough(){return through;}
    void cycleAlpha(){opacity=opacity==1?.75f:opacity==.75f?.5f:opacity==.5f?.3f:1;position.alpha=through?Math.min(position.alpha,opacity):opacity;windows.updateViewLayout(this,position);}
    void passThrough(boolean enable,int count){through=enable;if(enable)position.flags|=WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE;
        else position.flags&=~WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE;
        position.alpha=enable?Math.min(opacity,(float)(1-Math.pow(.25,1.0/Math.max(1,count)))):opacity;windows.updateViewLayout(this,position);}
    void setNumber(int number) {
        this.number = number;
        updateDescription();
    }

    void toggleSelection() {
        setSelected(!isSelected());
        updateDescription();
        invalidate();
    }

    private void updateDescription() {
        setContentDescription(L.pick("贴图 ","Pin ") + number
                + (isSelected() ? L.pick("，已选中，点按取消选中",", selected; tap to deselect") : L.pick("，点按选中，拖动移动，四角缩放",", tap to select, drag to move or resize at a corner")));
    }

    void attach() {
        windows.addView(this, position);
    }

    void detach() {
        windows.removeViewImmediate(this);
    }

    void fitWorkspace() {
        Rect area = workspace.get();
        float fit = Math.min(1f, Math.min(area.width() / (float) position.width, area.height() / (float) position.height));
        position.width = Math.max(1, Math.round(position.width * fit));
        position.height = Math.max(1, Math.round(position.height * fit));
        position.x = (int) CropCanvas.clamp(position.x, area.left, area.right - position.width);
        position.y = (int) CropCanvas.clamp(position.y, area.top, area.bottom - position.height);
        pointer = MotionEvent.INVALID_POINTER_ID;
        windows.updateViewLayout(this, position);
    }

    @Override protected void onDraw(Canvas canvas) {
        int width = getWidth();
        int height = getHeight();
        float scale = Math.min((width - border * 2f) / image.getWidth(),
                (height - border * 2f) / image.getHeight());
        float padX = (width - image.getWidth() * scale) / 2;
        float padY = (height - image.getHeight() * scale) / 2;
        photo.set(padX, padY, width - padX, height - padY);
        paint.setColor(Ui.WHITE);
        canvas.drawBitmap(image, null, photo, paint);
        if (isSelected()) drawSelectedBorder(canvas, width, height);
        corner(canvas, border, border, 1, 1);
        corner(canvas, width - border, border, -1, 1);
        corner(canvas, border, height - border, 1, -1);
        corner(canvas, width - border, height - border, -1, -1);
    }

    private void corner(Canvas canvas, int x, int y, int dx, int dy) {
        drawCorner(canvas, x, y, dx, dy, Ui.INK, border * 2f);
        drawCorner(canvas, x, y, dx, dy, isSelected() ? SELECTED_BORDER : Ui.MINT, border);
    }

    private void drawSelectedBorder(Canvas canvas, int width, int height) {
        paint.setStyle(Paint.Style.STROKE);
        paint.setColor(0xff351119);
        paint.setStrokeWidth(border * 2f);
        canvas.drawRoundRect(border, border, width - border, height - border, border, border, paint);
        paint.setColor(SELECTED_BORDER);
        paint.setStrokeWidth(border);
        canvas.drawRoundRect(border, border, width - border, height - border, border, border, paint);
        paint.setStyle(Paint.Style.FILL);
    }

    private void drawCorner(Canvas canvas, int x, int y, int dx, int dy, int color, float weight) {
        paint.setColor(color);
        paint.setStrokeWidth(weight);
        canvas.drawLine(x, y, x + cornerLength * dx, y, paint);
        canvas.drawLine(x, y, x, y + cornerLength * dy, paint);
    }

    @Override public boolean onTouchEvent(MotionEvent event) {
        if(event.getActionMasked()==MotionEvent.ACTION_DOWN)scaling=false;
        pinch.onTouchEvent(event);if(scaling)return true;
        switch (event.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
                pointer = event.getPointerId(0);
                downX = event.getRawX();
                downY = event.getRawY();
                dragged = false;
                initial.set(position.x, position.y, position.x + position.width, position.y + position.height);
                bounds = workspace.get();
                horizontal = edge(event.getX(), position.width);
                vertical = edge(event.getY(), position.height);
                return true;
            case MotionEvent.ACTION_MOVE:
                int index = event.findPointerIndex(pointer);
                if (index >= 0) adjust(event.getRawX(index), event.getRawY(index));
                return true;
            case MotionEvent.ACTION_POINTER_UP:
                if (event.getPointerId(event.getActionIndex()) != pointer) return true;
                adjust(event.getRawX(event.getActionIndex()), event.getRawY(event.getActionIndex()));
                pointer = MotionEvent.INVALID_POINTER_ID;
                return true;
            case MotionEvent.ACTION_UP:
                if (pointer == MotionEvent.INVALID_POINTER_ID) return true;
                adjust(event.getRawX(), event.getRawY());
                pointer = MotionEvent.INVALID_POINTER_ID;
                if (!dragged) performClick();
                return true;
            case MotionEvent.ACTION_CANCEL:
                pointer = MotionEvent.INVALID_POINTER_ID;
                return true;
            default:
                return true;
        }
    }

    private int edge(float coordinate, int length) {
        if (coordinate < touchArea && coordinate < length / 2f) return -1;
        if (coordinate > length - touchArea && coordinate > length / 2f) return 1;
        return 0;
    }

    private void adjust(float x, float y) {
        float dx = x - downX;
        float dy = y - downY;
        if (!dragged && Math.hypot(dx, dy) < touchSlop) return;
        dragged = true;
        if (horizontal != 0 && vertical != 0) {
            resize(dx, dy);
        } else {
            position.x = Math.round(CropCanvas.clamp(initial.left + dx, bounds.left, bounds.right - position.width));
            position.y = Math.round(CropCanvas.clamp(initial.top + dy, bounds.top, bounds.bottom - position.height));
        }
        windows.updateViewLayout(this, position);
    }

    private void resize(float dx, float dy) {
        float width = initial.width();
        float height = initial.height();
        int anchorX = horizontal == 1 ? initial.left : initial.right;
        int anchorY = vertical == 1 ? initial.top : initial.bottom;
        float roomX = horizontal == 1 ? bounds.right - anchorX : anchorX - bounds.left;
        float roomY = vertical == 1 ? bounds.bottom - anchorY : anchorY - bounds.top;
        float maximum = Math.min(roomX / width, roomY / height);
        float minimum = Math.min(maximum, Math.max(touchArea * 2 / width, touchArea * 2 / height));
        float scale = 1 + (horizontal * width * dx + vertical * height * dy) / (width * width + height * height);
        scale = CropCanvas.clamp(scale, minimum, maximum);
        position.width = Math.max(1, Math.round(width * scale));
        position.height = Math.max(1, Math.round(height * scale));
        position.x = horizontal == 1 ? anchorX : anchorX - position.width;
        position.y = vertical == 1 ? anchorY : anchorY - position.height;
    }
}

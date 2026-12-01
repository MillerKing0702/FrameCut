package app.framecut;

import android.content.Context;
import android.os.SystemClock;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewConfiguration;
import android.widget.GridView;

final class HistoryGrid extends GridView {
    interface RangeSelection {
        boolean isActive();
        void begin();
        void include(int anchor, int endpoint);
        void end();
    }

    private final RangeSelection selection;
    private final int touchSlop;
    private int pointer = MotionEvent.INVALID_POINTER_ID;
    private int anchor = INVALID_POSITION;
    private int lastEndpoint = INVALID_POSITION;
    private float downX;
    private float downY;
    private float fingerX;
    private float fingerY;
    private boolean dragging;
    private boolean captured;
    private boolean scrollQueued;
    private long lastScrollTime;
    private final Runnable scrollFrame = this::advanceScroll;

    HistoryGrid(Context context, RangeSelection selection) {
        super(context);
        this.selection = selection;
        touchSlop = ViewConfiguration.get(context).getScaledTouchSlop();
    }

    @Override public boolean onTouchEvent(MotionEvent event) {
        switch (event.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
                cancelDrag();
                captured = false;
                pointer = event.getPointerId(0);
                downX = event.getX();
                downY = event.getY();
                anchor = pointToPosition((int) downX, (int) downY);
                break;
            case MotionEvent.ACTION_MOVE:
                int index = event.findPointerIndex(pointer);
                if (index >= 0) trackFinger(event, index);
                break;
            case MotionEvent.ACTION_POINTER_UP:
                int departing = event.getActionIndex();
                if (event.getPointerId(departing) == pointer) finishPointer(event, departing);
                break;
            case MotionEvent.ACTION_UP:
                finishPointer(event, 0);
                break;
            case MotionEvent.ACTION_CANCEL:
                cancelDrag();
                break;
            default:
                break;
        }
        return captured || super.onTouchEvent(event);
    }

    private void trackFinger(MotionEvent event, int index) {
        fingerX = event.getX(index);
        fingerY = event.getY(index);
        if (!dragging) {
            if (anchor == INVALID_POSITION || !selection.isActive()
                    || Math.hypot(fingerX - downX, fingerY - downY) < touchSlop) return;
            // Hand the gesture over from GridView once a selection drag starts.
            MotionEvent cancel = MotionEvent.obtain(event);
            cancel.setAction(MotionEvent.ACTION_CANCEL);
            super.onTouchEvent(cancel);
            cancel.recycle();
            dragging = true;
            captured = true;
            selection.begin();
        }
        selectAtFinger();
        scheduleScroll();
    }

    private void finishPointer(MotionEvent event, int index) {
        if (dragging) {
            fingerX = event.getX(index);
            fingerY = event.getY(index);
            selectAtFinger();
        }
        cancelDrag();
    }

    void cancelDrag() {
        if (dragging) selection.end();
        dragging = false;
        pointer = MotionEvent.INVALID_POINTER_ID;
        anchor = INVALID_POSITION;
        lastEndpoint = INVALID_POSITION;
        scrollQueued = false;
        removeCallbacks(scrollFrame);
    }

    @Override protected void onDetachedFromWindow() {
        cancelDrag();
        super.onDetachedFromWindow();
    }

    private void selectAtFinger() {
        int endpoint = positionAtFinger();
        if (endpoint != INVALID_POSITION && endpoint != lastEndpoint) {
            lastEndpoint = endpoint;
            selection.include(anchor, endpoint);
        }
    }

    private int positionAtFinger() {
        int bottom = getHeight() - getPaddingBottom();
        int top = getPaddingTop();
        if (fingerY >= bottom && !canScrollList(1)) return getCount() - 1;
        if (fingerY <= top && !canScrollList(-1)) return getCount() > 0 ? 0 : INVALID_POSITION;
        int x = Math.max(getPaddingLeft(), Math.min(getWidth() - getPaddingRight() - 1, (int) fingerX));
        int y = Math.max(top, Math.min(bottom - 1, (int) fingerY));
        int over = pointToPosition(x, y);
        if (over != INVALID_POSITION) return over;

        // Supply an endpoint when the finger falls in a gap or beside an incomplete row.
        int nearest = INVALID_POSITION;
        int distance = Integer.MAX_VALUE;
        for (int i = 0; i < getChildCount(); i++) {
            View child = getChildAt(i);
            int dx = Math.max(0, Math.max(child.getLeft() - x, x - child.getRight()));
            int dy = Math.max(0, Math.max(child.getTop() - y, y - child.getBottom()));
            int squared = dx * dx + dy * dy;
            if (squared < distance) {
                distance = squared;
                nearest = getFirstVisiblePosition() + i;
            }
        }
        return nearest;
    }

    private int scrollingSpeed() {
        int top = getPaddingTop();
        int bottom = getHeight() - getPaddingBottom();
        int zone = Math.min(Ui.dp(getContext(), 80), (bottom - top) / 3);
        if (zone <= 0) return 0;
        float upward = top + zone - fingerY;
        float downward = fingerY - (bottom - zone);
        float depth = Math.max(upward, downward);
        if (depth <= 0) return 0;
        float fraction = Math.min(1f, depth / zone);
        int speed = Ui.dp(getContext(), 140 + 760 * fraction * fraction);
        return upward > downward ? -speed : speed;
    }

    private void scheduleScroll() {
        int speed = scrollingSpeed();
        if (scrollQueued || speed == 0 || !canScrollList(Integer.signum(speed))) return;
        scrollQueued = true;
        lastScrollTime = SystemClock.uptimeMillis();
        postOnAnimation(scrollFrame);
    }

    private void advanceScroll() {
        scrollQueued = false;
        if (!dragging) return;
        int speed = scrollingSpeed();
        int direction = Integer.signum(speed);
        if (direction == 0 || !canScrollList(direction)) return;
        long now = SystemClock.uptimeMillis();
        long elapsed = Math.min(34, now - lastScrollTime);
        scrollListBy(direction * Math.max(1, Math.round(Math.abs(speed) * elapsed / 1000f)));
        selectAtFinger();
        scheduleScroll();
    }
}

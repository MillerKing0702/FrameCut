package app.framecut;

import android.content.Context;
import android.graphics.Rect;
import android.os.SystemClock;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.ViewConfiguration;
import android.widget.CheckBox;
import android.widget.LinearLayout;
import android.widget.TextView;
import java.util.function.IntPredicate;

final class SelectionControls extends LinearLayout {
    private final CropCanvas canvas;
    private final TextView geometry;
    private final CheckBox singlePixel;
    private final Rect current = new Rect(), displayed = new Rect();
    private CropCanvas.Adjust target = CropCanvas.Adjust.MOVE;

    SelectionControls(Context context, CropCanvas canvas) {
        super(context);
        this.canvas = canvas;
        setOrientation(VERTICAL);
        setMotionEventSplittingEnabled(false);
        int pad = Ui.dp(context, 6);
        setPadding(pad, pad, pad, pad);
        setBackground(Ui.outlined(context, 0xff192922, 16, 0xff435c50));

        LinearLayout modes = new LinearLayout(context);
        addView(modes);
        String[] labels = { L.pick("移动", "Move"), L.pick("左／上", "Left / top"), L.pick("右／下", "Right / bottom") };
        CropCanvas.Adjust[] targets = CropCanvas.Adjust.values();
        for (int i = 0; i < targets.length; i++) {
            final CropCanvas.Adjust mode = targets[i];
            TextView key = Ui.action(context, labels[i], Ui.WHITE, 0xff2b3d34);
            key.setTextSize(13);
            key.setPadding(pad, 0, pad, 0);
            modes.addView(key, cell());
            key.setOnClickListener(v -> selectMode(modes, mode));
        }
        selectMode(modes, target);
        LinearLayout arrows = new LinearLayout(context);
        arrows.setMotionEventSplittingEnabled(false);
        addView(arrows);
        singlePixel = new CheckBox(context);
        singlePixel.setText("1 px");
        singlePixel.setTextColor(Ui.WHITE);
        singlePixel.setButtonTintList(android.content.res.ColorStateList.valueOf(Ui.MINT));
        geometry = Ui.text(context, "", 13, Ui.WHITE);
        geometry.setGravity(Gravity.CENTER);
        LinearLayout info = new LinearLayout(context);
        info.setGravity(Gravity.CENTER_VERTICAL);
        addView(info);
        info.addView(singlePixel);
        info.addView(geometry, new LayoutParams(0, -2, 1));
        addArrow(arrows, "←", L.pick("向左", "Left"), -1, 0);
        addArrow(arrows, "↑", L.pick("向上", "Up"), 0, -1);
        addArrow(arrows, "↓", L.pick("向下", "Down"), 0, 1);
        addArrow(arrows, "→", L.pick("向右", "Right"), 1, 0);
        refresh();
    }

    private void selectMode(LinearLayout modes, CropCanvas.Adjust mode) {
        target = mode;
        for (int i = 0; i < modes.getChildCount(); i++) {
            TextView key = (TextView) modes.getChildAt(i);
            boolean selected = i == mode.ordinal();
            key.setSelected(selected);
            key.setTextColor(selected ? Ui.INK : Ui.WHITE);
            key.setBackground(Ui.ripple(getContext(), selected ? Ui.MINT : 0xff2b3d34, 12));
        }
    }

    private LayoutParams cell() {
        LayoutParams lp = new LayoutParams(0, -2, 1);
        int gap = Ui.dp(getContext(), 1);
        lp.setMargins(gap, gap, gap, gap);
        return lp;
    }

    private void addArrow(LinearLayout row, String symbol, String label, int dx, int dy) {
        Arrow button = new Arrow(getContext(), multiplier -> {
            int pixels = singlePixel.isChecked() ? 1 : 2 * multiplier;
            boolean changed = canvas.nudge(dx * pixels, dy * pixels, target);
            if (changed) refresh();
            return changed;
        });
        button.setText(symbol);
        button.setContentDescription(label);
        row.addView(button, cell());
    }

    void refresh() {
        canvas.region(current);
        if (displayed.equals(current)) return;
        displayed.set(current);
        geometry.setText("(" + current.left + ", " + current.top + ")   " + current.width() + " × " + current.height());
    }

    private static final class Arrow extends android.widget.Button {
        private final IntPredicate move;
        private final int slop;
        private int pointer = MotionEvent.INVALID_POINTER_ID;
        private long pressedAt;
        private boolean moved;
        private final Runnable repeat = new Runnable() {
            @Override public void run() {
                if (pointer == MotionEvent.INVALID_POINTER_ID) return;
                int multiplier = SystemClock.uptimeMillis() - pressedAt >= 950 ? 2 : 1;
                if (move.test(multiplier)) postDelayed(this, 60);
            }
        };

        Arrow(Context context, IntPredicate move) {
            super(context);
            this.move = move;
            slop = ViewConfiguration.get(context).getScaledTouchSlop();
            setPadding(0, 0, 0, 0);
            setMinWidth(0);
            setMinHeight(Ui.dp(context, 48));
            setMinimumWidth(0);
            setMinimumHeight(Ui.dp(context, 48));
            setTextSize(22);
            setTextColor(Ui.WHITE);
            setBackground(Ui.ripple(context, 0xff2b3d34, 12));
            setStateListAnimator(null);
            setOnClickListener(v -> moved = move.test(1));
        }

        @Override public boolean onTouchEvent(MotionEvent e) {
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_DOWN:
                    stop();
                    pointer = e.getPointerId(0);
                    pressedAt = SystemClock.uptimeMillis();
                    setPressed(true);
                    performClick();
                    if (moved) postDelayed(repeat, 300);
                    break;
                case MotionEvent.ACTION_MOVE:
                    int i = e.findPointerIndex(pointer);
                    if (i < 0 || !withinButton(e.getX(i), e.getY(i))) stop();
                    break;
                case MotionEvent.ACTION_POINTER_UP:
                    if (e.getPointerId(e.getActionIndex()) == pointer) stop();
                    break;
                case MotionEvent.ACTION_CANCEL:
                case MotionEvent.ACTION_UP:
                    stop();
                    break;
                default:
                    break;
            }
            return true;
        }

        private boolean withinButton(float x, float y) {
            return x >= -slop && x < getWidth() + slop && y >= -slop && y < getHeight() + slop;
        }

        private void stop() {
            pointer = MotionEvent.INVALID_POINTER_ID;
            removeCallbacks(repeat);
            setPressed(false);
        }

        @Override public void onWindowFocusChanged(boolean focused) {
            super.onWindowFocusChanged(focused);
            if (!focused) stop();
        }

        @Override protected void onDetachedFromWindow() {
            stop();
            super.onDetachedFromWindow();
        }
    }
}

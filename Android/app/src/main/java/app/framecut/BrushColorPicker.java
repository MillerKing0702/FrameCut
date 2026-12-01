package app.framecut;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.Shader;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.util.Locale;
import java.util.function.IntConsumer;

final class BrushColorPicker extends LinearLayout {
    private final float[] hsv = new float[3];
    private final Gradient plane;
    private final View swatch;
    private final TextView hex;

    BrushColorPicker(Context context, int color, IntConsumer selected) {
        super(context);
        Color.colorToHSV(color, hsv);
        setOrientation(VERTICAL);
        int padding = Ui.dp(context, 11);
        setPadding(padding, padding, padding, padding);
        plane = new Gradient(context, false);
        addView(plane, new LayoutParams(-1, Ui.dp(context, 110)));
        addView(new Gradient(context, true), new LayoutParams(-1, Ui.dp(context, 42)));

        LinearLayout row = new LinearLayout(context);
        row.setGravity(Gravity.CENTER_VERTICAL);
        addView(row, new LayoutParams(-1, -2));
        swatch = new View(context);
        int swatchSize = Ui.dp(context, 18);
        row.addView(swatch, new LayoutParams(swatchSize, swatchSize));
        hex = Ui.text(context, "", 12, Ui.WHITE);
        hex.setPadding(Ui.dp(context, 5), 0, 0, 0);
        row.addView(hex, new LayoutParams(0, -2, 1));
        TextView apply = Ui.action(context, "使用此颜色", Ui.INK, Ui.MINT);
        row.addView(apply);
        apply.setOnClickListener(v -> selected.accept(Color.HSVToColor(hsv)));
        refreshColor();
    }

    private void refreshColor() {
        int color = Color.HSVToColor(hsv);
        swatch.setBackground(Ui.round(getContext(), color, 16));
        hex.setText(String.format(Locale.ROOT, "#%06X", color & 0xffffff));
    }

    private final class Gradient extends View {
        private final boolean hueStrip;
        private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final float[] hue = {0, 1, 1};
        private Shader horizontal;
        private Shader vertical;
        private final int marker;

        Gradient(Context context, boolean hueStrip) {
            super(context);
            this.hueStrip = hueStrip;
            marker = Ui.dp(context, 5);
            setContentDescription(hueStrip ? "色相" : "饱和度和亮度");
        }

        @Override protected void onSizeChanged(int width, int height, int previousWidth, int previousHeight) {
            if (width < 1 || height < 1) return;
            if (hueStrip) {
                horizontal = new LinearGradient(0, 0, width, 0, new int[]{Color.RED, Color.YELLOW,
                        Color.GREEN, Color.CYAN, Color.BLUE, Color.MAGENTA, Color.RED}, null, Shader.TileMode.CLAMP);
            } else {
                updatePlane();
                vertical = new LinearGradient(0, 0, 0, height, Color.TRANSPARENT, Color.BLACK, Shader.TileMode.CLAMP);
            }
        }

        void updatePlane() {
            if (getWidth() < 1) return;
            hue[0] = hsv[0];
            horizontal = new LinearGradient(0, 0, getWidth(), 0, Color.WHITE, Color.HSVToColor(hue), Shader.TileMode.CLAMP);
            invalidate();
        }

        @Override protected void onDraw(Canvas canvas) {
            float width = getWidth();
            float height = getHeight();
            paint.setStyle(Paint.Style.FILL);
            paint.setColor(Color.WHITE);
            paint.setShader(horizontal);
            float margin = hueStrip ? height / 3 : 0;
            canvas.drawRect(0, margin, width, height - margin, paint);
            if (!hueStrip) {
                paint.setShader(vertical);
                canvas.drawRect(0, 0, width, height, paint);
            }
            paint.setShader(null);
            paint.setStyle(Paint.Style.STROKE);
            float x = hueStrip ? width * hsv[0] / 360 : width * hsv[1];
            float y = hueStrip ? height / 2 : height * (1 - hsv[2]);
            paint.setColor(Ui.INK);
            paint.setStrokeWidth(Ui.dp(getContext(), 3));
            canvas.drawCircle(x, y, marker, paint);
            paint.setColor(Color.WHITE);
            paint.setStrokeWidth(Ui.dp(getContext(), 1.5f));
            canvas.drawCircle(x, y, marker, paint);
        }

        @Override public boolean onTouchEvent(MotionEvent event) {
            switch (event.getActionMasked()) {
                case MotionEvent.ACTION_DOWN:
                case MotionEvent.ACTION_MOVE:
                case MotionEvent.ACTION_UP:
                    float x = CropCanvas.clamp(event.getX() / getWidth(), 0, 1);
                    if (hueStrip) {
                        hsv[0] = x * 359.99f;
                        plane.updatePlane();
                    } else {
                        hsv[1] = x;
                        hsv[2] = 1 - CropCanvas.clamp(event.getY() / getHeight(), 0, 1);
                    }
                    refreshColor();
                    invalidate();
                    if (event.getActionMasked() == MotionEvent.ACTION_UP) performClick();
                    return true;
                default:
                    return true;
            }
        }

        @Override public boolean performClick() {
            super.performClick();
            return true;
        }
    }
}

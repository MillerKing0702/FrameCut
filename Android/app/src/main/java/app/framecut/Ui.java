package app.framecut;

import android.content.Context;
import android.content.res.ColorStateList;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.ColorFilter;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.PixelFormat;
import android.graphics.Rect;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.view.Gravity;
import android.widget.ImageButton;
import android.widget.LinearLayout;
import android.widget.TextView;

final class Ui {
    static final int PAPER = 0xfff4f6f2;
    static final int INK = 0xff192b24;
    static final int MUTED = 0xff54675e;
    static final int GREEN = 0xff245544;
    static final int MINT = 0xffbff3d6;
    static final int WHITE = Color.WHITE;
    static final int LINE = 0xffdce6df;

    enum Symbol { CLOSE, LEFT, RIGHT, SETTINGS, CHECK, BRUSH, COPY, PIN, HISTORY }

    private Ui() {}

    static int dp(Context context, float value) {
        return Math.round(value * context.getResources().getDisplayMetrics().density);
    }

    static GradientDrawable round(Context context, int color, float radius) {
        GradientDrawable background = new GradientDrawable();
        background.setColor(color);
        background.setCornerRadius(dp(context, radius));
        return background;
    }

    static GradientDrawable outlined(Context context, int color, float radius, int stroke) {
        GradientDrawable background = round(context, color, radius);
        background.setStroke(dp(context, 1), stroke);
        return background;
    }

    static Drawable ripple(Context context, int color, float radius) {
        return new RippleDrawable(ColorStateList.valueOf(0x252b7c5d), round(context, color, radius),
                round(context, WHITE, radius));
    }

    static LinearLayout stack(Context context) {
        LinearLayout layout = new LinearLayout(context);
        layout.setOrientation(LinearLayout.VERTICAL);
        return layout;
    }

    static TextView text(Context context, String text, int size, int color) {
        TextView view = new TextView(context);
        view.setText(text);
        view.setTextSize(size);
        view.setTextColor(color);
        view.setIncludeFontPadding(false);
        return view;
    }

    static TextView action(Context context, String text, int foreground, int background) {
        TextView view = text(context, text, 15, foreground);
        view.setGravity(Gravity.CENTER);
        view.setPadding(dp(context, 16), 0, dp(context, 16), 0);
        view.setMinHeight(dp(context, 48));
        view.setBackground(ripple(context, background, 14));
        view.setFocusable(true);
        return view;
    }

    static ImageButton iconButton(Context context, Symbol symbol, String label, int foreground, int background) {
        ImageButton button = new ImageButton(context);
        button.setContentDescription(label);
        button.setTooltipText(label);
        button.setImageDrawable(icon(context, symbol, foreground));
        button.setScaleType(android.widget.ImageView.ScaleType.CENTER);
        button.setBackground(ripple(context, background, 14));
        return button;
    }

    static Drawable icon(Context context, Symbol symbol, int color) {
        return icon(context, symbol, color, 24);
    }

    static Drawable icon(Context context, Symbol symbol, int color, int sizeDp) {
        return new Glyph(symbol, color, dp(context, sizeDp));
    }

    private static final class Glyph extends Drawable {
        private final Symbol symbol;
        private final int size;
        private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Path path = new Path();

        Glyph(Symbol symbol, int color, int size) {
            this.symbol = symbol;
            this.size = size;
            paint.setColor(color);
            paint.setStrokeWidth(1.8f);
            paint.setStrokeCap(Paint.Cap.ROUND);
            paint.setStrokeJoin(Paint.Join.ROUND);
            paint.setStyle(Paint.Style.STROKE);
        }

        @Override public void draw(Canvas canvas) {
            Rect bounds = getBounds();
            canvas.save();
            canvas.translate(bounds.left, bounds.top);
            canvas.scale(bounds.width() / 24f, bounds.height() / 24f);
            switch (symbol) {
                case CLOSE:
                    line(canvas, 6, 6, 18, 18);
                    line(canvas, 18, 6, 6, 18);
                    break;
                case LEFT:
                    line(canvas, 15, 5, 8, 12, 15, 19);
                    break;
                case RIGHT:
                    line(canvas, 9, 5, 16, 12, 9, 19);
                    break;
                case SETTINGS:
                    line(canvas, 4, 6, 9, 6);
                    line(canvas, 14, 6, 20, 6);
                    line(canvas, 4, 12, 14, 12);
                    line(canvas, 19, 12, 20, 12);
                    line(canvas, 4, 18, 6, 18);
                    line(canvas, 11, 18, 20, 18);
                    canvas.drawCircle(11.5f, 6, 2.5f, paint);
                    canvas.drawCircle(16.5f, 12, 2.5f, paint);
                    canvas.drawCircle(8.5f, 18, 2.5f, paint);
                    break;
                case CHECK:
                    line(canvas, 4, 12, 9, 17, 20, 6);
                    break;
                case BRUSH:
                    line(canvas, 5, 15, 16, 4, 20, 8, 9, 19, 4, 20, 5, 15);
                    line(canvas, 13, 7, 17, 11);
                    break;
                case COPY:
                    canvas.drawRoundRect(8, 8, 20, 21, 2, 2, paint);
                    line(canvas, 16, 4, 6, 4, 4, 6, 4, 16);
                    break;
                case PIN:
                    line(canvas, 10, 16, 4, 22);
                    line(canvas, 7, 13, 12, 11, 15, 5, 14, 3, 16, 2, 22, 8, 21, 10,
                            19, 9, 13, 12, 11, 17, 7, 13);
                    break;
                case HISTORY:
                    canvas.drawRoundRect(5, 6, 21, 21, 2, 2, paint);
                    line(canvas, 3, 16, 3, 5, 5, 3, 17, 3);
                    line(canvas, 6, 18, 11, 13, 14, 16, 17, 13, 20, 16);
                    canvas.drawCircle(15.5f, 10, 0.7f, paint);
                    break;
            }
            canvas.restore();
        }

        private void line(Canvas canvas, float... points) {
            path.reset();
            path.moveTo(points[0], points[1]);
            for (int i = 2; i < points.length; i += 2) path.lineTo(points[i], points[i + 1]);
            canvas.drawPath(path, paint);
        }

        @Override public int getIntrinsicWidth() { return size; }
        @Override public int getIntrinsicHeight() { return size; }
        @Override public void setAlpha(int alpha) { paint.setAlpha(alpha); }
        @Override public void setColorFilter(ColorFilter filter) { paint.setColorFilter(filter); }
        @Override public int getOpacity() { return PixelFormat.TRANSLUCENT; }
    }
}

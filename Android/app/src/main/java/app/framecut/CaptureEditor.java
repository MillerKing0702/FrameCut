package app.framecut;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Insets;
import android.os.Build;
import android.view.Gravity;
import android.view.KeyEvent;
import android.view.View;
import android.view.WindowInsets;
import android.widget.FrameLayout;
import android.widget.ImageButton;
import android.widget.LinearLayout;
import android.widget.PopupWindow;
import android.widget.TextView;

final class CaptureEditor extends FrameLayout {
    enum Output { ALBUM, CLIPBOARD, PIN }

    interface Actions {
        void cancel();
        void finish(Output output);
    }

    private final Actions actions;
    private final CropCanvas canvas;
    private final TextView hint;
    private final LinearLayout toolbar;
    private final ImageButton brush;
    private boolean drawing;
    private boolean busy;
    private PopupWindow palette;
    private int topInset;
    private int bottomInset;

    CaptureEditor(Context context, Bitmap frame, Actions actions) {
        super(context);
        this.actions = actions;
        setFocusableInTouchMode(true);
        setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);

        canvas = new CropCanvas(context, frame, this::refreshTools);
        addView(canvas, new LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT));

        hint = Ui.text(context, "拖动框选 · 返回取消", 14, Ui.WHITE);
        hint.setGravity(Gravity.CENTER);
        hint.setPadding(Ui.dp(context, 18), Ui.dp(context, 10), Ui.dp(context, 18), Ui.dp(context, 10));
        hint.setBackground(Ui.round(context, 0xe622332c, 24));
        addView(hint, new LayoutParams(LayoutParams.WRAP_CONTENT, LayoutParams.WRAP_CONTENT,
                Gravity.TOP | Gravity.CENTER_HORIZONTAL));

        toolbar = new LinearLayout(context);
        toolbar.setGravity(Gravity.CENTER);
        toolbar.setPadding(Ui.dp(context, 5), Ui.dp(context, 5), Ui.dp(context, 5), Ui.dp(context, 5));
        toolbar.setBackground(Ui.outlined(context, 0xff192922, 21, 0xff435c50));
        toolbar.setElevation(Ui.dp(context, 8));
        addView(toolbar, new LayoutParams(LayoutParams.WRAP_CONTENT, LayoutParams.WRAP_CONTENT,
                Gravity.BOTTOM | Gravity.CENTER_HORIZONTAL));

        ImageButton check = addTool(Ui.Symbol.CHECK, "保存到相册和应用", Ui.INK, Ui.MINT);
        check.setOnClickListener(v -> actions.finish(Output.ALBUM));
        brush = addTool(Ui.Symbol.BRUSH, "画笔 · 长按换色或撤销", Ui.WHITE, 0xff2b3d34);
        brush.setOnClickListener(v -> toggleBrush(!drawing));
        brush.setOnLongClickListener(v -> {
            showPalette();
            return true;
        });
        ImageButton copy = addTool(Ui.Symbol.COPY, "复制图片 · 仅存应用", Ui.WHITE, 0xff2b3d34);
        copy.setOnClickListener(v -> actions.finish(Output.CLIPBOARD));
        ImageButton pin = addTool(Ui.Symbol.PIN, "贴到屏幕 · 仅存应用", Ui.WHITE, 0xff2b3d34);
        pin.setOnClickListener(v -> actions.finish(Output.PIN));
        toolbar.setVisibility(GONE);

        setOnApplyWindowInsetsListener((v, insets) -> {
            if (Build.VERSION.SDK_INT >= 30) {
                Insets stable = insets.getInsetsIgnoringVisibility(WindowInsets.Type.systemBars()
                        | WindowInsets.Type.displayCutout());
                topInset = stable.top;
                bottomInset = stable.bottom;
            } else {
                topInset = insets.getStableInsetTop();
                bottomInset = insets.getStableInsetBottom();
            }
            refreshTools();
            return insets;
        });
        addOnLayoutChangeListener((v, l, t, r, b, ol, ot, or, ob) -> refreshTools());
        requestFocus();
    }

    private ImageButton addTool(Ui.Symbol symbol, String label, int foreground, int background) {
        ImageButton tool = Ui.iconButton(getContext(), symbol, label, foreground, background);
        LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(Ui.dp(getContext(), 56), Ui.dp(getContext(), 52));
        params.setMarginStart(Ui.dp(getContext(), 3));
        params.setMarginEnd(Ui.dp(getContext(), 3));
        toolbar.addView(tool, params);
        return tool;
    }

    private void refreshTools() {
        boolean show = canvas.hasSelection();
        hint.setVisibility(show ? GONE : VISIBLE);
        toolbar.setVisibility(show ? VISIBLE : GONE);
        LayoutParams hintLayout = (LayoutParams) hint.getLayoutParams();
        int gap = Ui.dp(getContext(), 12);
        if (hintLayout.topMargin != topInset + gap) {
            hintLayout.topMargin = topInset + gap;
            hint.setLayoutParams(hintLayout);
        }
        LayoutParams layout = (LayoutParams) toolbar.getLayoutParams();
        int toolbarHeight = Ui.dp(getContext(), 62);
        boolean placeAbove = canvas.selectionBottom() > getHeight() - bottomInset - gap - toolbarHeight
                && canvas.selectionTop() > topInset + gap + toolbarHeight;
        int gravity = Gravity.CENTER_HORIZONTAL | (placeAbove ? Gravity.TOP : Gravity.BOTTOM);
        if (layout.gravity != gravity || layout.topMargin != topInset + gap
                || layout.bottomMargin != bottomInset + gap) {
            layout.gravity = gravity;
            layout.topMargin = topInset + gap;
            layout.bottomMargin = bottomInset + gap;
            toolbar.setLayoutParams(layout);
        }
    }

    private void toggleBrush(boolean enabled) {
        drawing = enabled;
        canvas.setDrawing(drawing);
        brush.setImageDrawable(Ui.icon(getContext(), Ui.Symbol.BRUSH, drawing ? Ui.INK : Ui.WHITE));
        brush.setBackground(Ui.ripple(getContext(), drawing ? Ui.MINT : 0xff2b3d34, 14));
        brush.setSelected(drawing);
    }

    private void showPalette() {
        Context context = getContext();
        LinearLayout panel = Ui.stack(context);
        panel.setPadding(Ui.dp(context, 8), Ui.dp(context, 5), Ui.dp(context, 8), Ui.dp(context, 5));
        LinearLayout swatches = new LinearLayout(context);
        swatches.setGravity(Gravity.CENTER);
        panel.addView(swatches, new LinearLayout.LayoutParams(-1, -2));
        addColor(swatches, "红色", 0xffff4545);
        addColor(swatches, "黄色", 0xffffdf55);
        addColor(swatches, "绿色", 0xff45e19a);
        addColor(swatches, "白色", 0xffffffff);

        LinearLayout actions = new LinearLayout(context);
        panel.addView(actions, new LinearLayout.LayoutParams(-1, -2));
        TextView custom = Ui.action(context, "自定义颜色", Ui.MINT, 0xff2b3d34);
        actions.addView(custom, new LinearLayout.LayoutParams(0, -2, 1));
        custom.setOnClickListener(v -> showCustomColor());
        TextView undo = Ui.action(context, "撤销一笔", Ui.WHITE, 0xff2b3d34);
        LinearLayout.LayoutParams undoLayout = new LinearLayout.LayoutParams(0, -2, 1);
        undoLayout.setMarginStart(Ui.dp(context, 5));
        actions.addView(undo, undoLayout);
        undo.setOnClickListener(v -> {
            canvas.undo();
            palette.dismiss();
        });
        showColorPanel(panel, 230);
    }

    private void showCustomColor() {
        Context context = getContext();
        android.content.SharedPreferences colors = context.getSharedPreferences("brush", Context.MODE_PRIVATE);
        BrushColorPicker picker = new BrushColorPicker(context, colors.getInt("custom_color", 0xff70b7ff), color -> {
            colors.edit().putInt("custom_color", color).apply();
            selectColor(color);
        });
        showColorPanel(picker, 242);
    }

    private void showColorPanel(View panel, int widthDp) {
        if (palette != null) palette.dismiss();
        Context context = getContext();
        int width = Math.min(Ui.dp(context, widthDp), getWidth() - Ui.dp(context, 16));
        panel.setBackground(Ui.outlined(context, 0xff192922, 17, 0xff435c50));
        panel.measure(MeasureSpec.makeMeasureSpec(width, MeasureSpec.EXACTLY),
                MeasureSpec.makeMeasureSpec(0, MeasureSpec.UNSPECIFIED));
        palette = new PopupWindow(panel, width, panel.getMeasuredHeight(), true);
        palette.setBackgroundDrawable(Ui.round(context, 0xff192922, 17));
        palette.setOutsideTouchable(true);
        palette.setElevation(Ui.dp(context, 12));
        boolean toolbarAtTop = (((LayoutParams) toolbar.getLayoutParams()).gravity & Gravity.VERTICAL_GRAVITY_MASK)
                == Gravity.TOP;
        int gap = Ui.dp(context, 8);
        palette.showAsDropDown(toolbar, (toolbar.getWidth() - width) / 2,
                toolbarAtTop ? gap : -toolbar.getHeight() - panel.getMeasuredHeight() - gap);
    }

    private void addColor(LinearLayout panel, String name, int color) {
        Context context = getContext();
        FrameLayout cell = new FrameLayout(context);
        cell.setContentDescription(name);
        cell.setFocusable(true);
        cell.setBackground(Ui.ripple(context, 0xff192922, 12));
        panel.addView(cell, new LinearLayout.LayoutParams(Ui.dp(context, 43), Ui.dp(context, 48)));
        View swatch = new View(context);
        int size = Ui.dp(context, 23);
        swatch.setBackground(Ui.round(context, color, 20));
        cell.addView(swatch, new LayoutParams(size, size, Gravity.CENTER));
        cell.setOnClickListener(v -> selectColor(color));
    }

    private void selectColor(int color) {
        canvas.setColor(color);
        toggleBrush(true);
        palette.dismiss();
    }

    Bitmap render() {
        return canvas.renderSelection();
    }

    boolean canSave() {
        return !busy && canvas.hasSelection();
    }

    void setBusy(boolean busy) {
        this.busy = busy;
        toolbar.setAlpha(busy ? 0.55f : 1);
        for (int i = 0; i < toolbar.getChildCount(); i++) toolbar.getChildAt(i).setEnabled(!busy);
    }

    @Override public boolean dispatchTouchEvent(android.view.MotionEvent event) {
        return busy || super.dispatchTouchEvent(event);
    }

    @Override public boolean dispatchKeyEvent(KeyEvent event) {
        if (event.getKeyCode() != KeyEvent.KEYCODE_BACK) return super.dispatchKeyEvent(event);
        if (!busy && event.getAction() == KeyEvent.ACTION_UP && !event.isCanceled()) actions.cancel();
        return true;
    }

    @Override protected void onDetachedFromWindow() {
        if (palette != null) palette.dismiss();
        super.onDetachedFromWindow();
    }
}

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
    private final LinearLayout dock;
    private final TextView adjust;
    private SelectionControls adjustment;
    private final ImageButton brush;
    private boolean drawing,mosaic;
    private final TextView widthAction;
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

        hint = Ui.text(context, L.pick("拖动框选 · 返回取消","Drag to select · Back to cancel"), 14, Ui.WHITE);
        hint.setGravity(Gravity.CENTER);
        hint.setPadding(Ui.dp(context, 18), Ui.dp(context, 10), Ui.dp(context, 18), Ui.dp(context, 10));
        hint.setBackground(Ui.round(context, 0xe622332c, 24));
        addView(hint, new LayoutParams(LayoutParams.WRAP_CONTENT, LayoutParams.WRAP_CONTENT,
                Gravity.TOP | Gravity.CENTER_HORIZONTAL));

        dock = Ui.stack(context);
        dock.setGravity(Gravity.CENTER_HORIZONTAL);
        addView(dock, new LayoutParams(-2, -2, Gravity.BOTTOM | Gravity.CENTER_HORIZONTAL));
        android.widget.HorizontalScrollView toolRow = new android.widget.HorizontalScrollView(context);
        toolRow.setHorizontalScrollBarEnabled(false);
        dock.addView(toolRow, new LinearLayout.LayoutParams(-2, -2));
        toolbar = new LinearLayout(context);
        toolbar.setGravity(Gravity.CENTER);
        toolbar.setPadding(Ui.dp(context, 5), Ui.dp(context, 5), Ui.dp(context, 5), Ui.dp(context, 5));
        toolbar.setBackground(Ui.outlined(context, 0xff192922, 21, 0xff435c50));
        toolbar.setElevation(Ui.dp(context, 8));
        toolRow.addView(toolbar);

        ImageButton check = addTool(Ui.Symbol.CHECK, L.pick("保存到相册和应用","Save to album and history"), Ui.INK, Ui.MINT);
        check.setOnClickListener(v -> actions.finish(Output.ALBUM));
        adjust = Ui.action(context, L.pick("微调", "Adjust"), Ui.MINT, 0xff2b3d34);
        adjust.setContentDescription(L.pick("选区微调", "Adjust selection"));
        adjust.setPadding(Ui.dp(context, 6), 0, Ui.dp(context, 6), 0);
        adjust.setMinWidth(Ui.dp(context, 48));
        toolbar.addView(adjust);
        adjust.setOnClickListener(v -> toggleAdjustment());
        brush = addTool(Ui.Symbol.BRUSH, L.pick("画笔 · 长按换色或撤销","Brush · hold for colors and tools"), Ui.WHITE, 0xff2b3d34);
        brush.setOnClickListener(v -> {boolean enable=!drawing||mosaic;mosaic=false;canvas.mosaic(false);toggleBrush(enable);});
        brush.setOnLongClickListener(v -> {
            showPalette();
            return true;
        });
        ImageButton copy = addTool(Ui.Symbol.COPY, L.pick("复制图片 · 仅存应用","Copy image and keep in history"), Ui.WHITE, 0xff2b3d34);
        copy.setOnClickListener(v -> actions.finish(Output.CLIPBOARD));
        ImageButton pin = addTool(Ui.Symbol.PIN, L.pick("贴到屏幕 · 仅存应用","Pin to screen and keep in history"), Ui.WHITE, 0xff2b3d34);
        pin.setOnClickListener(v -> actions.finish(Output.PIN));
        widthAction=Ui.action(context,L.pick("粗细","Size"),Ui.WHITE,0xff2b3d34);
        widthAction.setContentDescription(L.pick("调整画笔或马赛克粗细","Adjust brush or mosaic width"));toolbar.addView(widthAction);
        widthAction.setOnClickListener(v->showWidth());
        dock.setVisibility(GONE);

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
        addOnLayoutChangeListener((v, l, t, r, b, ol, ot, or, ob) -> {
            if (r-l != or-ol || b-t != ob-ot) refreshTools();
        });
        requestFocus();
    }

    private ImageButton addTool(Ui.Symbol symbol, String label, int foreground, int background) {
        ImageButton tool = Ui.iconButton(getContext(), symbol, label, foreground, background);
        LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(Ui.dp(getContext(), 48), Ui.dp(getContext(), 48));
        params.setMarginStart(Ui.dp(getContext(), 1));
        params.setMarginEnd(Ui.dp(getContext(), 1));
        toolbar.addView(tool, params);
        return tool;
    }

    void recordingMode(String type){
        hint.setText(L.pick("拖动框选 · ","Drag to select · ")+type+L.pick(" · 返回取消"," · Back to cancel"));
        for(int i=0;i<toolbar.getChildCount();i++)toolbar.getChildAt(i).setVisibility(GONE);
        TextView start=Ui.action(getContext(),L.pick("开始","Start ")+type,Ui.INK,Ui.MINT);toolbar.addView(start,0);
        adjust.setVisibility(VISIBLE);
        start.setOnClickListener(v->actions.finish(Output.ALBUM));
    }

    private void refreshTools() {
        boolean show = canvas.hasSelection();
        hint.setVisibility(show ? GONE : VISIBLE);
        dock.setVisibility(show ? VISIBLE : GONE);
        LayoutParams hintLayout = (LayoutParams) hint.getLayoutParams();
        int gap = Ui.dp(getContext(), 12);
        if (hintLayout.topMargin != topInset + gap) {
            hintLayout.topMargin = topInset + gap;
            hint.setLayoutParams(hintLayout);
        }
        if (adjustment != null) {
            adjustment.refresh();
            return;
        }
        LayoutParams layout = (LayoutParams) dock.getLayoutParams();
        int toolbarHeight = Ui.dp(getContext(), 62);
        boolean placeAbove = canvas.selectionBottom() > getHeight() - bottomInset - gap - toolbarHeight
                && canvas.selectionTop() > topInset + gap + toolbarHeight;
        int gravity = Gravity.CENTER_HORIZONTAL | (placeAbove ? Gravity.TOP : Gravity.BOTTOM);
        if (layout.gravity != gravity || layout.topMargin != topInset + gap
                || layout.bottomMargin != bottomInset + gap) {
            layout.gravity = gravity;
            layout.topMargin = topInset + gap;
            layout.bottomMargin = bottomInset + gap;
            dock.setLayoutParams(layout);
        }
    }

    private void toggleAdjustment() {
        if (adjustment != null) {
            closeAdjustment();
            return;
        }
        adjustment = new SelectionControls(getContext(), canvas);
        boolean atTop = (((LayoutParams) dock.getLayoutParams()).gravity & Gravity.VERTICAL_GRAVITY_MASK) == Gravity.TOP;
        int width = Math.min(Ui.dp(getContext(), 312), getWidth() - Ui.dp(getContext(), 8));
        dock.addView(adjustment, atTop ? dock.getChildCount() : 0, new LinearLayout.LayoutParams(width, -2));
        adjust.setSelected(true);
        adjust.setTextColor(Ui.INK);
        adjust.setBackground(Ui.ripple(getContext(), Ui.MINT, 14));
    }

    private void closeAdjustment() {
        if (adjustment == null) return;
        dock.removeView(adjustment);
        adjustment = null;
        adjust.setSelected(false);
        adjust.setTextColor(Ui.MINT);
        adjust.setBackground(Ui.ripple(getContext(), 0xff2b3d34, 14));
        refreshTools();
    }

    private void toggleBrush(boolean enabled) {
        closeAdjustment();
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
        addColor(swatches, L.pick("红色","Red"), 0xffff4545);
        addColor(swatches, L.pick("黄色","Yellow"), 0xffffdf55);
        addColor(swatches, L.pick("绿色","Green"), 0xff45e19a);
        addColor(swatches, L.pick("白色","White"), 0xffffffff);

        LinearLayout actions = new LinearLayout(context);
        panel.addView(actions, new LinearLayout.LayoutParams(-1, -2));
        TextView custom = Ui.action(context, L.pick("自定义颜色","Custom color"), Ui.MINT, 0xff2b3d34);
        actions.addView(custom, new LinearLayout.LayoutParams(0, -2, 1));
        custom.setOnClickListener(v -> showCustomColor());
        TextView undo = Ui.action(context, L.pick("撤销一笔","Undo"), Ui.WHITE, 0xff2b3d34);
        LinearLayout.LayoutParams undoLayout = new LinearLayout.LayoutParams(0, -2, 1);
        undoLayout.setMarginStart(Ui.dp(context, 5));
        actions.addView(undo, undoLayout);
        undo.setOnClickListener(v -> {
            canvas.undo();
            palette.dismiss();
        });
        TextView blocks=Ui.action(context,L.pick("马赛克","Mosaic"),Ui.WHITE,0xff2b3d34);panel.addView(blocks);
        blocks.setOnClickListener(v->{mosaic=true;canvas.mosaic(true);toggleBrush(true);palette.dismiss();});
        showColorPanel(panel, 240);
    }

    void selectAll(){canvas.selectAll();}
    android.graphics.Rect region(){return canvas.region();}
    private void showWidth(){
        toggleBrush(true);
        LinearLayout page=Ui.stack(getContext());int pad=Ui.dp(getContext(),12);page.setPadding(pad,pad,pad,pad);
        TextView value=Ui.text(getContext(),"",15,Ui.WHITE);page.addView(value);
        android.widget.SeekBar bar=new android.widget.SeekBar(getContext());int min=mosaic?4:1;
        bar.setMax((mosaic?96:64)-min);bar.setProgress(canvas.width(mosaic)-min);page.addView(bar);
        View sample=new View(getContext()){
            final android.graphics.Paint p=new android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG);
            @Override protected void onDraw(android.graphics.Canvas g){
                g.drawColor(0xffedf5ed);p.setColor(mosaic?0xff709782:currentColor);p.setStrokeCap(android.graphics.Paint.Cap.ROUND);
                int w=canvas.width(mosaic);p.setStrokeWidth(w);
                int margin=w/2+8;g.drawLine(margin,getHeight()/2f,getWidth()-margin,getHeight()/2f,p);
                if(mosaic){p.setColor(0xff547465);int q=Math.max(2,w/5);g.save();g.clipRect(margin,getHeight()/2f-w/2f,getWidth()-margin,getHeight()/2f+w/2f);
                    for(int x=margin;x<getWidth()-margin;x+=q*2)g.drawRect(x,getHeight()/2f-w/2f,x+q,getHeight()/2f+w/2f,p);g.restore();}
            }
        };
        value.setText((mosaic?L.pick("马赛克","Mosaic"):L.pick("画笔","Brush"))+"  "+canvas.width(mosaic)+" px");
        page.addView(sample,new LinearLayout.LayoutParams(-1,Math.max(110,Ui.dp(getContext(),52))));
        bar.setOnSeekBarChangeListener(new android.widget.SeekBar.OnSeekBarChangeListener(){
            public void onProgressChanged(android.widget.SeekBar b,int n,boolean user){canvas.width(mosaic,min+n);value.setText((mosaic?L.pick("马赛克","Mosaic"):L.pick("画笔","Brush"))+"  "+(min+n)+" px");sample.invalidate();}
            public void onStartTrackingTouch(android.widget.SeekBar b){}public void onStopTrackingTouch(android.widget.SeekBar b){}
        });showColorPanel(page,260);
    }
    private int currentColor=0xffff4545;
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
        closeAdjustment();
        if (palette != null) palette.dismiss();
        Context context = getContext();
        int width = Math.min(Ui.dp(context, widthDp), getWidth() - Ui.dp(context, 16));
        panel.setBackground(Ui.outlined(context, 0xff192922, 17, 0xff435c50));
        panel.measure(MeasureSpec.makeMeasureSpec(width, MeasureSpec.EXACTLY),
                MeasureSpec.makeMeasureSpec(0, MeasureSpec.UNSPECIFIED));
        int room=Math.max(Ui.dp(context,92),getHeight()-topInset-bottomInset-Ui.dp(context,88));
        android.widget.ScrollView wrap=new android.widget.ScrollView(context);wrap.addView(panel);
        palette = new PopupWindow(wrap, width, Math.min(room,panel.getMeasuredHeight()), true);
        palette.setBackgroundDrawable(Ui.round(context, 0xff192922, 17));
        palette.setOutsideTouchable(true);
        palette.setElevation(Ui.dp(context, 12));
        boolean toolbarAtTop = (((LayoutParams) dock.getLayoutParams()).gravity & Gravity.VERTICAL_GRAVITY_MASK)
                == Gravity.TOP;
        int gap = Ui.dp(context, 8);
        palette.showAsDropDown(dock, (dock.getWidth() - width) / 2,
                toolbarAtTop ? gap : -dock.getHeight() - palette.getHeight() - gap);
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
        currentColor=color;mosaic=false;canvas.mosaic(false);canvas.setColor(color);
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
        if (busy) closeAdjustment();
        toolbar.setAlpha(busy ? 0.55f : 1);
        for (int i = 0; i < toolbar.getChildCount(); i++) toolbar.getChildAt(i).setEnabled(!busy);
    }

    @Override public boolean dispatchTouchEvent(android.view.MotionEvent event) {
        return busy || super.dispatchTouchEvent(event);
    }

    @Override public boolean dispatchKeyEvent(KeyEvent event) {
        if (event.getKeyCode() != KeyEvent.KEYCODE_BACK) return super.dispatchKeyEvent(event);
        if (!busy && event.getAction() == KeyEvent.ACTION_UP && !event.isCanceled()) {
            if (adjustment != null) closeAdjustment();
            else actions.cancel();
        }
        return true;
    }

    @Override protected void onDetachedFromWindow() {
        if (palette != null) palette.dismiss();
        super.onDetachedFromWindow();
    }
}

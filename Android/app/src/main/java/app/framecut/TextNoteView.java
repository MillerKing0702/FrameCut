package app.framecut;

import android.content.Context;
import android.graphics.Canvas;
import android.text.Editable;
import android.text.InputType;
import android.text.Layout;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.KeyEvent;
import android.view.View;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextView;

final class TextNoteView extends LinearLayout {
    final EditText input;
    final TextView title;
    private final LinearLayout head, actions;
    private final View ink;
    private final android.graphics.drawable.Drawable paper;
    Runnable leaveEditing;
    Runnable textChanged;
    TextNoteView(Context context, Runnable onClose) {
        super(context);
        setOrientation(VERTICAL);
        int pad=Ui.dp(context,8);
        setPadding(pad,pad,pad,pad);
        paper=Ui.outlined(context,Ui.PAPER,16,Ui.LINE);
        setBackground(paper);
        head = new LinearLayout(context);
        head.setGravity(Gravity.CENTER_VERTICAL);
        addView(head);
        title = Ui.text(context,L.pick("写文字", "Write text"), 19, Ui.GREEN);
        title.setGravity(Gravity.CENTER_VERTICAL); title.setMinHeight(Ui.dp(context,44));
        head.addView(title, new LinearLayout.LayoutParams(0, -2, 1));
        TextView close = Ui.action(context, "×", Ui.GREEN, Ui.WHITE);
        close.setContentDescription(L.pick("关闭文字框", "Close text editor"));
        head.addView(close);
        close.setOnClickListener(v -> onClose.run());

        input = new EditText(context);
        input.setId(R.id.composer_text);
        input.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_MULTI_LINE | InputType.TYPE_TEXT_FLAG_CAP_SENTENCES);
        input.setImeOptions(android.view.inputmethod.EditorInfo.IME_FLAG_NO_EXTRACT_UI | android.view.inputmethod.EditorInfo.IME_FLAG_NO_FULLSCREEN);
        input.setGravity(Gravity.TOP | Gravity.START);
        input.setHint(L.pick("在这里输入文字", "Enter text here"));
        input.setTextSize(17);
        input.setTextColor(Ui.INK);
        input.setPadding(pad, pad, pad, pad);
        input.setBackground(Ui.outlined(context, Ui.WHITE, 14, Ui.LINE));
        LinearLayout.LayoutParams area = new LinearLayout.LayoutParams(-1, 0, 1);
        area.setMargins(0, pad / 2, 0, pad / 2);
        FrameLayout layer = new FrameLayout(context);
        addView(layer, area);
        layer.addView(input, new FrameLayout.LayoutParams(-1,-1));
        ink = new View(context) {
            @Override protected void onDraw(Canvas c) {
                Layout layout = input.getLayout();
                if (layout == null || input.length()==0) return;
                int x=input.getCompoundPaddingLeft(), y=input.getExtendedPaddingTop();
                c.save();
                c.clipRect(x,y,getWidth()-input.getCompoundPaddingRight(),getHeight()-input.getExtendedPaddingBottom());
                c.translate(x-input.getScrollX(),y-input.getScrollY());
                layout.draw(c);
                c.restore();
            }
        };
        ink.setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
        layer.addView(ink, new FrameLayout.LayoutParams(-1,-1));
        ink.setVisibility(INVISIBLE);
        actions = new LinearLayout(context);
        addView(actions);
        TextView save = Ui.action(context, L.pick("收藏", "Favorite"), Ui.WHITE, Ui.GREEN);
        TextView share = Ui.action(context, L.pick("发送", "Send"), Ui.GREEN, Ui.WHITE);
        LinearLayout.LayoutParams left = new LinearLayout.LayoutParams(0, -2, 1);
        left.setMarginEnd(pad / 2);
        actions.addView(save, left);
        actions.addView(share, new LinearLayout.LayoutParams(0, -2, 1));
        Runnable update = () -> {
            CharSequence chars = input.getText();
            boolean ready = false;
            for (int i = 0; i < chars.length() && !ready; i++) ready = !Character.isWhitespace(chars.charAt(i));
            save.setEnabled(ready);
            share.setEnabled(ready);
            save.setAlpha(ready ? 1f : .45f);
            share.setAlpha(ready ? 1f : .45f);
        };
        input.addTextChangedListener(new TextWatcher() {
            public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            public void onTextChanged(CharSequence s, int start, int before, int count) {
                update.run();if(textChanged!=null)textChanged.run();
            }
            public void afterTextChanged(Editable s) {}
        });
        update.run();
        save.setOnClickListener(v -> {
            Library.change(context, Library.text(input.getText().toString()), true);
            Library.toast(context, L.pick("已收藏全文", "Text saved to Favorites"));
        });
        share.setOnClickListener(v -> {
            String value=input.getText().toString();
            if(leaveEditing!=null)leaveEditing.run();
            Library.share(context,Library.text(value));
        });
    }

    void inkOnly(boolean enabled) {
        setBackground(enabled ? null : paper);
        head.setVisibility(enabled ? INVISIBLE : VISIBLE);
        actions.setVisibility(enabled ? INVISIBLE : VISIBLE);
        input.setVisibility(enabled ? INVISIBLE : VISIBLE);
        ink.setVisibility(enabled ? VISIBLE : INVISIBLE);
        ink.invalidate();
    }
    void compact(boolean compact) {
        if((actions.getParent()==head)==compact)return;
        ((android.view.ViewGroup)actions.getParent()).removeView(actions);
        if(compact){
            for(int i=0;i<actions.getChildCount();i++)actions.getChildAt(i).setPadding(0,0,0,0);
            head.addView(actions,1,new LayoutParams(Ui.dp(getContext(),136),-2));
        }else addView(actions,new LayoutParams(-1,-2));
    }
    @Override public boolean dispatchKeyEvent(KeyEvent event) {
        if (event.getKeyCode()==KeyEvent.KEYCODE_BACK && leaveEditing!=null) {
            if(event.getAction()==KeyEvent.ACTION_UP)leaveEditing.run();
            return true;
        }
        return super.dispatchKeyEvent(event);
    }
    @Override public boolean dispatchTouchEvent(android.view.MotionEvent event) {
        if(event.getActionMasked()==android.view.MotionEvent.ACTION_OUTSIDE && leaveEditing!=null){
            leaveEditing.run();return false;
        }
        return super.dispatchTouchEvent(event);
    }
}

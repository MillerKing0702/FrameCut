package app.framecut;

import android.content.Context;
import android.content.SharedPreferences;
import android.graphics.Rect;
import android.view.MotionEvent;
import android.view.View;
import android.view.WindowManager;
import android.view.inputmethod.InputMethodManager;
import java.util.function.Supplier;

final class FloatingTextNote {
    private final WindowManager windows;
    private final WindowManager.LayoutParams position;
    private final Supplier<Rect> workspace;
    private final TextNoteView view;
    private final InputMethodManager ime;
    private final SharedPreferences draft;
    private final Runnable save=this::save;
    private boolean dirty;
    private boolean editing, clean, landscape;
    private long keyboardHiddenAt;

    FloatingTextNote(Context context, WindowManager windows, WindowManager.LayoutParams position,
                     Supplier<Rect> workspace, Runnable close, boolean startEditing) {
        this.windows=windows;this.position=position;this.workspace=workspace;
        ime=context.getSystemService(InputMethodManager.class);
        view=new TextNoteView(context,close);
        draft=context.getSharedPreferences("text-note",Context.MODE_PRIVATE);
        view.input.setText(draft.getString("text",""));
        view.input.setSelection(view.input.length());
        view.textChanged=()->{dirty=true;view.removeCallbacks(save);view.postDelayed(save,450);};
        view.leaveEditing=()->focus(false);
        view.input.setOnTouchListener((v,e)->{
            if(e.getActionMasked()==MotionEvent.ACTION_DOWN && !editing)focus(true);
            return false;
        });
        view.title.setContentDescription(L.pick("拖动文字框","Move text note"));
        view.title.setOnTouchListener(new View.OnTouchListener(){
            float x,y;int initialX,initialY;
            public boolean onTouch(View v,MotionEvent e){
                switch(e.getActionMasked()){
                    case MotionEvent.ACTION_DOWN:
                        x=e.getRawX();y=e.getRawY();initialX=position.x;initialY=position.y;return true;
                    case MotionEvent.ACTION_MOVE:
                        position.x=initialX+Math.round(e.getRawX()-x);
                        position.y=initialY+Math.round(e.getRawY()-y);fit();return true;
                    case MotionEvent.ACTION_UP:
                        draft.edit().putInt("x",position.x).putInt("y",position.y).apply();return true;
                    default:return true;
                }
            }
        });
        Rect r=workspace.get();position.x=r.left+(r.width()-Math.min(r.width(),Ui.dp(context,290)))/2;
        position.y=r.top+Math.min(r.height()/8,Ui.dp(context,64));
        position.x=draft.getInt("x",position.x);position.y=draft.getInt("y",position.y);
        position.softInputMode=WindowManager.LayoutParams.SOFT_INPUT_ADJUST_NOTHING;
        if(!startEditing)position.flags|=WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE;
        fit();windows.addView(view,position);
        draft.edit().putBoolean("open",true).apply();
        if(startEditing)focus(true);
    }
    private void save(){
        view.removeCallbacks(save);
        if(dirty){draft.edit().putString("text",view.input.getText().toString()).apply();dirty=false;}
    }
    void fit(){
        Rect r=workspace.get();
        boolean wide=r.width()>r.height();
        if(wide && !landscape)position.y=r.top;
        landscape=wide;
        view.compact(wide);
        position.width=Math.min(r.width(),Ui.dp(view.getContext(),290));
        position.height=Math.min(r.height(),Ui.dp(view.getContext(),wide?134:196));
        position.x=(int)CropCanvas.clamp(position.x,r.left,r.right-position.width);
        position.y=(int)CropCanvas.clamp(position.y,r.top,r.bottom-position.height);
        if(view.isAttachedToWindow())windows.updateViewLayout(view,position);
    }
    void focus(boolean enable){
        if(enable && (clean||view.getVisibility()!=View.VISIBLE))return;
        if(!enable && !editing)return;
        if(!enable){
            save();
            keyboardHiddenAt=android.os.SystemClock.uptimeMillis();
            ime.hideSoftInputFromWindow(view.getWindowToken(),0);
        }
        editing=enable;
        if(enable)position.flags&=~WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE;
        else position.flags|=WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE;
        windows.updateViewLayout(view,position);
        if(enable){
            view.input.requestFocus();
            view.input.post(()->{if(editing&&view.isAttachedToWindow())ime.showSoftInput(view.input,InputMethodManager.SHOW_IMPLICIT);});
        }
    }
    void captureMode(boolean capture){
        if(clean==capture)return;
        clean=capture;
        if(capture){
            focus(false);
            position.flags|=WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE;
        }else{
            position.flags&=~WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE;
            position.alpha=1f;
        }
        view.inkOnly(capture);windows.updateViewLayout(view,position);
    }
    void recording(float guideOpacity){
        if(clean && android.os.Build.VERSION.SDK_INT>=31){
            android.hardware.input.InputManager manager=view.getContext().getSystemService(android.hardware.input.InputManager.class);
            float maximum=manager.getMaximumObscuringOpacityForTouch();
            position.alpha=Math.max(0,Math.min(maximum,(maximum-guideOpacity)/Math.max(.001f,1-guideOpacity)))*.99f;
            windows.updateViewLayout(view,position);
        }
    }
    long settleDelay(){return Math.max(70,320-(android.os.SystemClock.uptimeMillis()-keyboardHiddenAt));}
    void blocked(boolean blocked){
        if(blocked){focus(false);view.setVisibility(View.INVISIBLE);}
        else view.setVisibility(View.VISIBLE);
    }
    void close(boolean discard){
        focus(false);save();windows.removeViewImmediate(view);
        if(discard)draft.edit().clear().apply();
    }
}

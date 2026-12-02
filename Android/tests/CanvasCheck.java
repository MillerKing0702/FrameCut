package app.framecut;

import android.app.Instrumentation;
import android.app.Activity;
import android.content.Context;
import android.content.ContextWrapper;
import android.content.SharedPreferences;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.graphics.Rect;
import android.os.Bundle;
import android.os.SystemClock;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewGroup;
import android.widget.TextView;
import java.lang.reflect.*;
import java.util.concurrent.atomic.AtomicReference;

/** Test-only instrumentation, packaged separately from the app and run on a disposable AVD. */
public final class CanvasCheck extends Instrumentation {
    private static Method method(Class<?> cls,String name,Class<?>... params)throws Exception{
        Method m=cls.getDeclaredMethod(name,params);m.setAccessible(true);return m;
    }
    private static void touch(View v,int action,float x,float y){
        long now=SystemClock.uptimeMillis();MotionEvent e=MotionEvent.obtain(now,now,action,x,y,0);
        try{v.dispatchTouchEvent(e);}finally{e.recycle();}
    }
    private static void drag(View v,int x,int y,int a,int b){touch(v,0,x,y);touch(v,2,a,b);touch(v,1,a,b);}
    private static void require(boolean yes,String message){if(!yes)throw new AssertionError(message);}
    @Override public void onCreate(Bundle options){super.onCreate(options);start();}
    @Override public void onStart(){
        Bundle report=new Bundle();AtomicReference<Throwable> failure=new AtomicReference<>();
        runOnMainSync(()->{try{check();}catch(Throwable e){failure.set(e);}});
        if(failure.get()==null)runOnMainSync(()->{try{checkTextInk();}catch(Throwable e){failure.set(e);}});
        if(failure.get()==null)try{checkRepeat();}catch(Throwable e){failure.set(e);}
        report.putString("stream",failure.get()==null?"PASS: transparent text capture and editable restore, brush, mosaic, four edges, tap, hold, release, cancel and detach":"FAIL: "+android.util.Log.getStackTraceString(failure.get()));
        finish(failure.get()==null?Activity.RESULT_OK:Activity.RESULT_CANCELED,report);
    }

    private void checkTextInk()throws Exception{
        Context context=getTargetContext();
        Class<?> cls=Class.forName("app.framecut.TextNoteView",true,context.getClassLoader());
        Constructor<?> ctor=cls.getDeclaredConstructor(Context.class,Runnable.class);ctor.setAccessible(true);
        ViewGroup note=(ViewGroup)ctor.newInstance(context,(Runnable)()->{});
        Field field=cls.getDeclaredField("input");field.setAccessible(true);
        android.widget.EditText input=(android.widget.EditText)field.get(note);String text="FrameCut 🌿\n第二行";
        input.setText(text);
        int width=900,height=650;
        note.measure(View.MeasureSpec.makeMeasureSpec(width,View.MeasureSpec.EXACTLY),View.MeasureSpec.makeMeasureSpec(height,View.MeasureSpec.EXACTLY));
        note.layout(0,0,width,height);
        Rect textBox=new Rect(0,0,input.getWidth(),input.getHeight());note.offsetDescendantRectToMyCoords(input,textBox);
        Method clean=method(cls,"inkOnly",boolean.class);clean.invoke(note,true);
        Bitmap photo=Bitmap.createBitmap(width,height,Bitmap.Config.ARGB_8888);int paper=0xff76cbc0;
        try{
            photo.eraseColor(paper);note.draw(new android.graphics.Canvas(photo));
            int[] pixels=new int[width*height];photo.getPixels(pixels,0,width,0,0,width,height);
            int ink=0;
            for(int i=0;i<pixels.length;i++)if(pixels[i]!=paper){
                require(textBox.contains(i%width,i/width),"note capture leaked controls");ink++;
            }
            require(ink>70&&ink<textBox.width()*textBox.height()/4,"transparent note contains glyphs only");
            clean.invoke(note,false);require(input.getVisibility()==View.VISIBLE&&text.contentEquals(input.getText()),"note failed to restore");
        }finally{photo.recycle();}
    }

    private <T> T ui(java.util.concurrent.Callable<T> action)throws Exception{
        java.util.concurrent.FutureTask<T> task=new java.util.concurrent.FutureTask<>(action);
        runOnMainSync(task);return task.get();
    }
    private static View findText(View view,String value){
        if(view instanceof TextView&&value.contentEquals(((TextView)view).getText()))return view;
        if(view instanceof ViewGroup){
            ViewGroup group=(ViewGroup)view;
            for(int i=0;i<group.getChildCount();i++){View hit=findText(group.getChildAt(i),value);if(hit!=null)return hit;}
        }
        return null;
    }
    private void checkRepeat()throws Exception{
        Context base=getTargetContext();
        Activity host=startActivitySync(new android.content.Intent().setClassName(base,"app.framecut.TextComposerActivity")
            .addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK));
        Bitmap bitmap=Bitmap.createBitmap(400,300,Bitmap.Config.ARGB_8888);
        Class<?> cls=Class.forName("app.framecut.CropCanvas",true,base.getClassLoader());
        try{
            View canvas=ui(()->{
                Constructor<?> ctor=cls.getDeclaredConstructor(Context.class,Bitmap.class,Runnable.class);ctor.setAccessible(true);
                View view=(View)ctor.newInstance(host,bitmap,(Runnable)()->{});
                view.layout(0,0,400,300);drag(view,50,50,150,150);return view;
            });
            Class<?> controls=Class.forName("app.framecut.SelectionControls",true,base.getClassLoader());
            View key=ui(()->{
                Constructor<?> ctor=controls.getDeclaredConstructor(Context.class,cls);ctor.setAccessible(true);
                View panel=(View)ctor.newInstance(host,canvas);host.setContentView(panel);
                return findText(panel,"→");
            });
            waitForIdleSync();
            Method bounds=method(cls,"region");
            java.util.concurrent.Callable<Integer> left=()->((Rect)bounds.invoke(canvas)).left;
            ui(()->{touch(key,MotionEvent.ACTION_DOWN,12,12);touch(key,MotionEvent.ACTION_UP,12,12);return null;});
            require(ui(left)==52,"tap must move once");
            ui(()->{touch(key,MotionEvent.ACTION_DOWN,12,12);return null;});
            SystemClock.sleep(750);
            int released=ui(()->{touch(key,MotionEvent.ACTION_UP,12,12);return left.call();});
            require(released>=58,"long press produced no repeats");
            SystemClock.sleep(220);
            require(ui(left)==released,"continued moving after release");
            ui(()->{touch(key,MotionEvent.ACTION_DOWN,12,12);touch(key,MotionEvent.ACTION_CANCEL,12,12);return null;});
            SystemClock.sleep(400);
            require(ui(left)==released+2,"repeat survived cancellation");
            ui(()->{touch(key,MotionEvent.ACTION_DOWN,12,12);host.setContentView(new View(host));return null;});
            SystemClock.sleep(400);
            require(ui(left)==released+4,"repeat survived detachment");
        }finally{
            runOnMainSync(host::finish);waitForIdleSync();bitmap.recycle();
        }
    }
    private void check()throws Exception{
        Context base=getTargetContext();
        Context scope=new ContextWrapper(base){@Override public SharedPreferences getSharedPreferences(String n,int m){return base.getSharedPreferences("instrumented_"+n,m);}};
        Bitmap frame=Bitmap.createBitmap(320,240,Bitmap.Config.ARGB_8888);
        int[] pixels=new int[320*240];for(int y=0;y<240;y++)for(int x=0;x<320;x++)pixels[y*320+x]=((x+y)%2==0)?Color.WHITE:Color.BLACK;
        frame.setPixels(pixels,0,320,0,0,320,240);
        Class<?> cls=Class.forName("app.framecut.CropCanvas",true,base.getClassLoader());
        Constructor<?> ctor=cls.getDeclaredConstructor(Context.class,Bitmap.class,Runnable.class);ctor.setAccessible(true);
        View v=(View)ctor.newInstance(scope,frame,(Runnable)()->{});v.layout(0,0,320,240);drag(v,10,10,310,230);
        require(new Rect(10,10,310,230).equals(method(cls,"region").invoke(v)),"crop rectangle");
        method(cls,"setDrawing",boolean.class).invoke(v,true);
        method(cls,"width",boolean.class,int.class).invoke(v,false,17);method(cls,"setColor",int.class).invoke(v,Color.RED);
        drag(v,40,70,230,70);
        method(cls,"width",boolean.class,int.class).invoke(v,true,42);method(cls,"mosaic",boolean.class).invoke(v,true);drag(v,40,160,230,160);
        Bitmap out=(Bitmap)method(cls,"renderSelection").invoke(v);require(out.getWidth()==300&&out.getHeight()==220,"exact output");
        int red=0,blocks=0;for(int y=20;y<200;y++){
            int c=out.getPixel(120,y);
            if(Color.red(c)-Color.green(c)>40)red++;
            if(y>113 && Color.red(c)>9 && Color.red(c)<246)blocks++;
        }
        require(Math.abs(red-17)<=1,"brush pixels "+red);require(Math.abs(blocks-42)<=1,"mosaic pixels "+blocks);
        method(cls,"undo").invoke(v);Bitmap undo=(Bitmap)method(cls,"renderSelection").invoke(v);
        require(undo.getPixel(120,150)==frame.getPixel(130,160),"mosaic undo");
        Class<?> target=Class.forName("app.framecut.CropCanvas$Adjust",true,base.getClassLoader());
        Object[] modes=target.getEnumConstants();
        Method nudge=method(cls,"nudge",int.class,int.class,target);
        Method region=method(cls,"region");
        nudge.invoke(v,2,0,modes[0]);
        require(new Rect(12,10,312,230).equals(region.invoke(v)),"move preserves size");
        nudge.invoke(v,1000,-1000,modes[0]);
        require(new Rect(20,0,320,220).equals(region.invoke(v)),"screen limits");
        require(!(Boolean)nudge.invoke(v,2,0,modes[0]),"idle at boundary");
        nudge.invoke(v,-2,2,modes[2]);
        require(new Rect(20,0,318,222).equals(region.invoke(v)),"adjust right and bottom");
        nudge.invoke(v,1000,1000,modes[1]);
        require(new Rect(317,221,318,222).equals(region.invoke(v)),"minimum size stays one pixel");
        require(!(Boolean)nudge.invoke(v,-1,-1,modes[2]),"cannot shrink past minimum");
        nudge.invoke(v,-1,-1,modes[1]);
        require(new Rect(316,220,318,222).equals(region.invoke(v)),"single-pixel reverse at minimum");
        Bitmap adjusted=(Bitmap)method(cls,"renderSelection").invoke(v);
        require(adjusted.getWidth()==2&&adjusted.getHeight()==2,"output uses adjusted bounds");
        adjusted.recycle();out.recycle();undo.recycle();frame.recycle();
        scope.getSharedPreferences("brush",0).edit().clear().apply();
    }
}

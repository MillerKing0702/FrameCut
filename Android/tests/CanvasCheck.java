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
        report.putString("stream",failure.get()==null?"PASS: exact 17 px brush, 42 px mosaic, original crop, undo and pixel nudge":"FAIL: "+android.util.Log.getStackTraceString(failure.get()));
        finish(failure.get()==null?Activity.RESULT_OK:Activity.RESULT_CANCELED,report);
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
        method(cls,"nudge",int.class,int.class,boolean.class).invoke(v,1,0,false);
        require(((Rect)method(cls,"region").invoke(v)).left==11,"pixel move");out.recycle();undo.recycle();frame.recycle();
        scope.getSharedPreferences("brush",0).edit().clear().apply();
    }
}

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
        if(failure.get()==null)try{checkRepeat();checkStorage();checkAvoidance();}catch(Throwable e){failure.set(e);}
        report.putString("stream",failure.get()==null?"PASS: transparent text capture and editable restore, brush, mosaic, four edges, tap, hold, release, cancel, detach, failed export retry, import cleanup and button avoidance":"FAIL: "+android.util.Log.getStackTraceString(failure.get()));
        finish(failure.get()==null?Activity.RESULT_OK:Activity.RESULT_CANCELED,report);
    }

    private void checkAvoidance() throws Exception {
        Class<?> cls=Class.forName("app.framecut.AvoidanceService$Target",true,getTargetContext().getClassLoader());
        Constructor<?> ctor=cls.getDeclaredConstructor(Rect.class,Rect.class,int.class,int.class);
        ctor.setAccessible(true);
        Rect icon=new Rect(950,440,1000,540),range=new Rect(0,0,900,900);
        Object model=ctor.newInstance(icon,range,440,10);
        Method add=method(cls,"add",Rect.class),pos=method(cls,"position");
        add.invoke(model,new Rect(0,0,1000,1000));
        add.invoke(model,new Rect(0,420,300,540));
        require((int)pos.invoke(model)==440,"ignore background and other edge");
        add.invoke(model,new Rect(930,440,1000,540));
        require((int)pos.invoke(model)==330,"prefer up on tie");
        add.invoke(model,new Rect(900,300,1000,430));
        require((int)pos.invoke(model)==550,"avoid multiple buttons and choose nearest");
        Object atTop=ctor.newInstance(new Rect(0,0,50,100),range,0,10);
        add.invoke(atTop,new Rect(0,0,100,110));
        require((int)pos.invoke(atTop)==120,"move down at top");
    }

    // Test in a private subdirectory with isolated preferences, never a user's library.
    private void checkStorage() throws Exception {
        Context real = getTargetContext();
        final java.io.File folder = new java.io.File(real.getCacheDir(), "test-store-"+java.util.UUID.randomUUID());
        require(folder.mkdir(), "test storage");
        Context scope = new ContextWrapper(real) {
            @Override public java.io.File getFilesDir(){ return folder; }
            @Override public SharedPreferences getSharedPreferences(String key,int mode) {
                return super.getSharedPreferences("framecut-qa-"+key,mode);
            }
        };
        ClassLoader loader=real.getClassLoader();
        Class<?> pending=Class.forName("app.framecut.PendingRecordings",true,loader);
        Class<?> storage=Class.forName("app.framecut.LibraryStorage",true,loader);
        Class<?> library=Class.forName("app.framecut.Library",true,loader);
        Class<?> item=Class.forName("app.framecut.Library$Item",true,loader);
        SharedPreferences prefs=scope.getSharedPreferences("settings",0);
        prefs.edit().putString("gifTree","content://app.framecut.invalid/tree/missing").putBoolean("autoFav",false).apply();
        java.io.File f=(java.io.File)method(pending,"create",Context.class).invoke(null,scope);
        byte[] sample=android.util.Base64.decode("R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw==",0);
        try(java.io.FileOutputStream out=new java.io.FileOutputStream(f)){out.write(sample);}
        method(pending,"complete",Context.class,java.io.File.class,String.class).invoke(null,scope,f,"gif");
        Method list=method(pending,"list",Context.class);
        java.io.File[] kept=(java.io.File[])list.invoke(null,scope);
        require(kept.length==1 && kept[0].length()==sample.length,"failed export retained intact");
        Object result=method(pending,"write",Context.class,java.io.File.class,boolean.class).invoke(null,scope,kept[0],true);
        Field uri=result.getClass().getDeclaredField("uri");uri.setAccessible(true);
        android.net.Uri saved=(android.net.Uri)uri.get(result);
        require(saved!=null && ((java.io.File[])list.invoke(null,scope)).length==0,"retry saved once");
        try(java.io.InputStream in=scope.getContentResolver().openInputStream(saved)) {
            for(byte b:sample)require(in.read()==(b&255),"retry byte mismatch");
            require(in.read()==-1,"retry length");
        } finally {scope.getContentResolver().delete(saved,null,null);}

        java.io.File imports=new java.io.File(folder,"imports");
        require(imports.mkdir(),"test imports");
        java.io.File held=new java.io.File(imports,java.util.UUID.randomUUID()+".png");
        java.io.File free=new java.io.File(imports,java.util.UUID.randomUUID()+".png");
        java.io.File outside=new java.io.File(folder,java.util.UUID.randomUUID()+".png");
        require(held.createNewFile() && free.createNewFile() && outside.createNewFile(),"test copies");
        Constructor<?> ctor=item.getDeclaredConstructor(String.class,String.class,String.class);
        ctor.setAccessible(true);
        Object entry=ctor.newInstance("content://"+scope.getPackageName()+".images/imports/"+held.getName(),"sample","image/png");
        method(library,"change",Context.class,item,boolean.class).invoke(null,scope,entry,true);
        int removed=(int)method(storage,"removeUnreferenced",Context.class,java.util.List.class)
                .invoke(null,scope,java.util.Arrays.asList(held,free,outside));
        require(removed==1 && held.exists() && outside.exists() && !free.exists(),"cleanup must protect favorites and originals");
        Method uses=method(storage,"uses",android.net.Uri.class,android.net.Uri.class);
        android.net.Uri tree=android.net.Uri.parse("content://test.documents/tree/primary%3Aimage");
        require((boolean)uses.invoke(null,tree,tree.buildUpon().appendPath("document").appendPath("primary:image/foo").build()),"child still uses grant");
        require(!(boolean)uses.invoke(null,tree,android.net.Uri.parse("content://test.documents/tree/primary%3Aother")),"distinct grants");
        scope.getSharedPreferences("favorites",0).edit().clear().apply();
        prefs.edit().clear().apply();
        held.delete(); outside.delete(); imports.delete(); kept[0].getParentFile().delete(); folder.delete();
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

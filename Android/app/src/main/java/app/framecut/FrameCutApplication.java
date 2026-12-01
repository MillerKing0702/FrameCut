package app.framecut;
import android.app.*;
import android.os.*;
import android.content.Intent;
public final class FrameCutApplication extends Application implements Application.ActivityLifecycleCallbacks {
    private int visible;
    private final Handler main=new Handler(Looper.getMainLooper());
    private final Runnable background=()->{if(visible==0&&CaptureService.isRunning()&&!CapturePermissions.allowsBackground(this))stopService(new Intent(this,CaptureService.class));};
    public void onCreate(){super.onCreate();L.english=Library.prefs(this).getBoolean("english",false);registerActivityLifecycleCallbacks(this);}
    public void onActivityStarted(Activity a){visible++;main.removeCallbacks(background);}
    public void onActivityStopped(Activity a){visible--;if(!a.isChangingConfigurations()&&visible==0)main.postDelayed(background,500);}
    public void onActivityCreated(Activity a,Bundle b){}public void onActivitySaveInstanceState(Activity a,Bundle b){}
    public void onActivityResumed(Activity a){}public void onActivityPaused(Activity a){}public void onActivityDestroyed(Activity a){}
}

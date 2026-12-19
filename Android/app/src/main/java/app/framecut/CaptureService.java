package app.framecut;

import android.animation.ValueAnimator;
import android.app.Activity;
import android.app.AppOpsManager;
import android.app.KeyguardManager;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.BroadcastReceiver;
import android.content.ClipData;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.content.pm.ServiceInfo;
import android.content.res.Configuration;
import android.graphics.Bitmap;
import android.graphics.Insets;
import android.graphics.Matrix;
import android.graphics.PixelFormat;
import android.graphics.Point;
import android.graphics.Rect;
import android.hardware.display.DisplayManager;
import android.media.projection.MediaProjection;
import android.media.projection.MediaProjectionManager;
import android.os.Build;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.PowerManager;
import android.provider.Settings;
import android.util.Log;
import android.view.Display;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewConfiguration;
import android.view.WindowInsets;
import android.view.WindowManager;
import android.view.WindowMetrics;
import android.widget.ImageButton;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.PopupWindow;
import android.widget.TextView;
import android.widget.Toast;

import java.io.File;
import java.io.IOException;
import java.util.ArrayList;

public final class CaptureService extends Service {
    static final String CONSENT = "projection_result";
    static final String RETURN_FROM_CONSENT = "app.framecut.RETURN_FROM_CONSENT";
    static final String END_PROJECTION = "app.framecut.END_PROJECTION";
    static final String RESTORE_FLOATING = "app.framecut.RESTORE_FLOATING";
    private static final String EDIT_URI="app.framecut.EDIT_URI", TOOL="app.framecut.TOOL", PIN_URI="app.framecut.PIN_URI", STOP_RECORD="app.framecut.STOP_RECORD";
    private MobileShelf shelf;
    private FloatingTextNote textNote;
    private LinearLayout dropRail;
    private Library.Item draggingItem;
    private WindowManager.LayoutParams shelfParams;
    private MobileRecording recorder;
    private RecordingGuide recordingGuide;
    private boolean startingRecord,pinsHidden,shutdownAfterRecording;
    private String mode="snap";
    private final SharedPreferences.OnSharedPreferenceChangeListener settingChange=(p,k)->mainSettings(k);
    private void mainSettings(String k){main.post(()->{
        if(!running)return;
        if(screenBlocked || !canShowOnScreen() || !Library.prefs(this).getBoolean("shelf",true))closeShelf();
        if(shelf!=null){fitShelf();shelf.refresh();}
        if("tuck".equals(k)&&bubble!=null&&!Library.prefs(this).getBoolean("tuck",true)&&bubbleDocked)slideBubble(false);
        refreshBubbleLabel();scheduleBubbleDock();
    });}
    static void tool(Context c,String name){
        if(!Settings.canDrawOverlays(c)){Library.toast(c,L.pick("请先开启悬浮窗权限","Allow overlays first"));return;}
        Intent i=new Intent(c,CaptureService.class).setAction(TOOL).putExtra("tool",name);
        try{if(isRunning())c.startService(i);else c.startForegroundService(i);}catch(RuntimeException e){Library.toast(c,L.pick("请在一帧截图首页开启悬浮工具","Enable floating tools from FrameCut Home"));}
    }
    static void editItem(Context c,Library.Item item){
        if(!Settings.canDrawOverlays(c)){Library.toast(c,L.pick("请先开启悬浮窗权限","Allow overlays first"));return;}
        Intent i=new Intent(c,CaptureService.class).setAction(EDIT_URI).putExtra("uri",item.value);
        try{if(isRunning())c.startService(i);else c.startForegroundService(i);}catch(RuntimeException e){Library.toast(c,L.pick("请先打开一帧截图授权","Open FrameCut to grant permission"));}
    }
    static void pinItem(Context c,Library.Item item){
        if(!Settings.canDrawOverlays(c)){Library.toast(c,L.pick("请先开启悬浮窗权限","Allow overlays first"));return;}
        Intent i=new Intent(c,CaptureService.class).setAction(PIN_URI).putExtra("uri",item.value);
        try{if(isRunning())c.startService(i);else c.startForegroundService(i);}catch(RuntimeException e){Library.toast(c,L.pick("请先打开一帧截图授权","Open FrameCut to grant permission"));}
    }
    private static final String STOP = "app.framecut.STOP_CAPTURE";
    private static final String CHANNEL = "capture";
    private static final String TAG = "FrameCut";
    // AOSP sends this to registered receivers when an app's battery exemption changes.
    private static final String BATTERY_ALLOWLIST_CHANGED = "android.os.action.POWER_SAVE_WHITELIST_CHANGED";
    private static final int NOTIFICATION = 104;
    private static final int BUBBLE_SIZE_DP = 50;
    private static final int OVERLAY_MARGIN_DP = 8;
    private static final int BUBBLE_IDLE_MS = 2500;
    private static final int BUBBLE_SLIDE_MS = 180;
    private static final float DOCKED_ALPHA = 0.52f;
    private static final int[] SCREEN_RESUME_DELAYS_MS = {120, 240, 480, 900, 1600, 2500, 3500};
    private static boolean running;
    private static boolean authorized;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final ArrayList<PinWindow> pins = new ArrayList<>();
    private final Matrix bubbleMatrix = new Matrix();
    private Context overlayContext;
    private WindowManager windows;
    private MediaProjection projection;
    private MediaProjection.Callback projectionCallback;
    private ProjectionFrames frames;
    private ImageButton bubble;
    private WindowManager.LayoutParams bubbleParams;
    private ValueAnimator bubbleAnimation;
    private int bubbleArtX;
    private CaptureEditor editor;
    private boolean opening;
    private boolean draggingBubble;
    private boolean awaitingConsent;
    private boolean screenBlocked;
    private int screenResumeAttempt;
    private boolean backgroundAllowed;
    private boolean bubbleDocked;
    private int nextPinSlot;
    private PopupWindow bubbleMenu;
    private AppOpsManager appOps;
    private final Runnable requestFrame = () -> takeFrame(true);
    private final Runnable resumeCapture = this::beginCapture;
    private final Runnable dockBubble = this::dockBubbleIfIdle;
    private final Runnable resumeScreen = this::restoreWhenUnlocked;
    private final AppOpsManager.OnOpChangedListener overlayObserver = (operation, name) ->
            main.post(() -> {
                if (running && !Settings.canDrawOverlays(this)) shutDown();
            });
    private final BroadcastReceiver screen = new BroadcastReceiver() {
        @Override public void onReceive(Context context, Intent intent) {
            if (!running) return;
            if (BATTERY_ALLOWLIST_CHANGED.equals(intent.getAction())) {
                boolean allowed = CapturePermissions.allowsBackground(CaptureService.this);
                if (backgroundAllowed && !allowed) shutDown();
                backgroundAllowed = allowed;
                Shots.announce(CaptureService.this);
                return;
            }
            if (Intent.ACTION_SCREEN_OFF.equals(intent.getAction())) {
                suspendForLock();
            } else {
                checkAfterWake();
            }
        }
    };

    private static boolean recordingNow;
    static boolean isRecording(){return recordingNow;}
    static void stopFromActivity(Context c){c.startService(new Intent(c,CaptureService.class).setAction(STOP_RECORD));}
    private static final String ADJUST_RECORD="app.framecut.ADJUST_RECORD";
    static void adjustFromActivity(Context c){c.startService(new Intent(c,CaptureService.class).setAction(ADJUST_RECORD));}
    static boolean isRunning() {
        return running;
    }

    static boolean hasProjection() {
        return authorized;
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        String action = intent == null ? null : intent.getAction();
        if(STOP.equals(action)&&recorder!=null){shutdownAfterRecording=true;stopRegion();return START_NOT_STICKY;}
        if (STOP.equals(action) || !Settings.canDrawOverlays(this)
                || (intent == null && !CapturePermissions.allowsBackground(this))) {
            shutDown();
            return START_NOT_STICKY;
        }
        if(STOP_RECORD.equals(action)){if(!running){stopSelf(startId);return START_NOT_STICKY;}if(recorder!=null)recorder.stop();return restartMode();}
        if(ADJUST_RECORD.equals(action)){
            if(!running){stopSelf(startId);return START_NOT_STICKY;}
            if(recordingGuide!=null)recordingGuide.makeRoom();return restartMode();
        }
        if (END_PROJECTION.equals(action) || RESTORE_FLOATING.equals(action)) {
            if (!running) {
                stopSelf(startId);
                return START_NOT_STICKY;
            }
            if (END_PROJECTION.equals(action)) endProjection();
            else checkAfterWake();
            return restartMode();
        }
        if (RETURN_FROM_CONSENT.equals(action)) {
            if (!running) {
                stopSelf(startId);
                return START_NOT_STICKY;
            }
            awaitingConsent = false;
        }
        try {
            if (!running) startFloating();
        } catch (RuntimeException e) {
            Log.e(TAG, "Cannot start floating service", e);
            toast(L.pick("无法开启悬浮截图","Could not start floating capture"));
            shutDown();
            return START_NOT_STICKY;
        }
        if (!running) return START_NOT_STICKY;
        if(TOOL.equals(action)){performTool(intent.getStringExtra("tool"));return restartMode();}
        if(EDIT_URI.equals(action)){
            String source=intent.getStringExtra("uri");if(source==null||recorder!=null||editor!=null||screenBlocked)return restartMode();
            android.net.Uri uri=android.net.Uri.parse(source);if(!"content".equals(uri.getScheme()))return restartMode();
            Shots.IMAGE_READS.execute(()->{try{
                android.graphics.ImageDecoder.Source image=android.graphics.ImageDecoder.createSource(getContentResolver(),uri);
                Bitmap bitmap=android.graphics.ImageDecoder.decodeBitmap(image,(decoder,info,x)->{
                    decoder.setAllocator(android.graphics.ImageDecoder.ALLOCATOR_SOFTWARE);int w=info.getSize().getWidth(),h=info.getSize().getHeight();
                    if((long)w*h>12000000)throw new IllegalArgumentException(L.pick("图片过大","Image too large"));
                });
                main.post(()->{if(running&&!screenBlocked&&canShowOnScreen()&&editor==null&&recorder==null&&!opening){
                    closeShelf();removeBubble();setPinsVisible(false);mode="import";showEditor(bitmap);if(editor!=null)editor.selectAll();
                }else bitmap.recycle();});
            }catch(Exception|OutOfMemoryError ex){main.post(()->toast(L.pick("无法读取此图片，请检查原图和权限","Cannot read image. Check the original and access permissions.")));}});return restartMode();
        }
        if(PIN_URI.equals(action)){
            String uri=intent.getStringExtra("uri");if(uri!=null)loadPin(android.net.Uri.parse(uri));return restartMode();
        }
        Intent consent = intent == null ? null : Build.VERSION.SDK_INT >= 33
                ? intent.getParcelableExtra(CONSENT, Intent.class) : intent.getParcelableExtra(CONSENT);
        if (consent != null && !authorized && !screenBlocked && !startProjection(consent)) return restartMode();
        if (RETURN_FROM_CONSENT.equals(action) && consent != null && authorized && !screenBlocked) {
            // Return to the app underneath the consent activity before capturing.
            main.postDelayed(resumeCapture, 220);
        }
        return restartMode();
    }

    private int restartMode() {
        return CapturePermissions.allowsBackground(this) ? START_STICKY : START_NOT_STICKY;
    }

    private void startFloating() {
        showForeground(false);
        overlayContext = this;
        if (Build.VERSION.SDK_INT >= 30) {
            Display display = getSystemService(DisplayManager.class).getDisplay(Display.DEFAULT_DISPLAY);
            overlayContext = createDisplayContext(display)
                    .createWindowContext(WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY, null);
        }
        windows = overlayContext.getSystemService(WindowManager.class);
        lastDisplay.set(screenBounds());
        lastRotation = windows.getDefaultDisplay().getRotation();
        lastDensity = density();
        getSystemService(DisplayManager.class).registerDisplayListener(displayListener, main);
        IntentFilter displayState = new IntentFilter(Intent.ACTION_SCREEN_OFF);
        displayState.addAction(Intent.ACTION_SCREEN_ON);
        displayState.addAction(Intent.ACTION_USER_PRESENT);
        displayState.addAction(BATTERY_ALLOWLIST_CHANGED);
        // These are protected system broadcasts. Device SystemUI may send them from its own UID.
        if (Build.VERSION.SDK_INT >= 33) registerReceiver(screen, displayState, Context.RECEIVER_EXPORTED);
        else registerReceiver(screen, displayState);
        appOps = getSystemService(AppOpsManager.class);
        appOps.startWatchingMode(AppOpsManager.OPSTR_SYSTEM_ALERT_WINDOW, getPackageName(), overlayObserver);
        screenBlocked = !canShowOnScreen();
        backgroundAllowed = CapturePermissions.allowsBackground(this);
        running = true;
        Library.prefs(this).registerOnSharedPreferenceChangeListener(settingChange);
        if (getSystemService(PowerManager.class).isInteractive()) checkAfterWake();
        Shots.announce(this);
    }

    private boolean canShowOnScreen() {
        return getSystemService(PowerManager.class).isInteractive()
                && !getSystemService(KeyguardManager.class).isKeyguardLocked();
    }

    private void suspendForLock() {
        main.removeCallbacks(resumeScreen);
        screenBlocked = true;closeShelf();stopRegion();mode="snap";
        if(textNote!=null)textNote.blocked(true);
        if (!CapturePermissions.allowsBackground(this)) {
            shutDown();
            return;
        }
        awaitingConsent = false;
        cancelPendingFrame();
        removeEditor();
        removeBubble();
        setPinsVisible(false);
    }

    private void checkAfterWake() {
        main.removeCallbacks(resumeScreen);
        screenResumeAttempt = 0;
        restoreWhenUnlocked();
    }

    private void restoreWhenUnlocked() {
        if (!running) return;
        if (canShowOnScreen()) {
            screenBlocked = false;
            restoreFloating();
            return;
        }
        if (!screenBlocked) suspendForLock();
        // Wake and unlock broadcasts can arrive before the keyguard state has settled.
        if (running && screenResumeAttempt < SCREEN_RESUME_DELAYS_MS.length) {
            main.postDelayed(resumeScreen, SCREEN_RESUME_DELAYS_MS[screenResumeAttempt++]);
        }
    }

    private boolean startProjection(Intent consent) {
        try {
            showForeground(true);
            projection = getSystemService(MediaProjectionManager.class).getMediaProjection(Activity.RESULT_OK, consent);
            if (projection == null) throw new IllegalStateException("Screen projection unavailable");
            MediaProjection session = projection;
            projectionCallback = new MediaProjection.Callback() {
                @Override public void onStop() {
                    if (running && projection == session) endProjection();
                }
            };
            projection.registerCallback(projectionCallback, main);
            Rect bounds = screenBounds();
            frames = new ProjectionFrames(projection, bounds.width(), bounds.height(), density(), main);
            authorized = true;
            Shots.announce(this);
            return true;
        } catch (RuntimeException e) {
            Log.w(TAG, "Cannot start capture session", e);
            toast(L.pick("截图授权未能启动，请再试一次","Capture permission could not start. Try again."));
            endProjection();
            return false;
        }
    }

    private void showForeground(boolean projecting) {
        int type = Build.VERSION.SDK_INT >= 34 ? ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE : 0;
        if (projecting) type |= ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION;
        startForeground(NOTIFICATION, notification(projecting), type);
    }

    private void endProjection() {
        closeShelf();stopRegion();mode="snap";
        cancelPendingFrame();
        removeEditor();
        releaseProjection();
        try {
            showForeground(false);
        } catch (RuntimeException e) {
            Log.w(TAG, "Cannot refresh the floating service notification", e);
        }
        restoreFloating();
        Shots.announce(this);
    }

    private void releaseProjection() {
        authorized = false;
        if (frames != null) {
            frames.close();
            frames = null;
        }
        if (projection != null) {
            if (projectionCallback != null) projection.unregisterCallback(projectionCallback);
            projection.stop();
            projection = null;
            projectionCallback = null;
        }
    }

    private void cancelPendingFrame() {
        opening = false;
        main.removeCallbacks(requestFrame);
        main.removeCallbacks(resumeCapture);
        if (frames != null) frames.suspend();
    }

    private Notification notification(boolean projecting) {
        NotificationManager manager = getSystemService(NotificationManager.class);
        NotificationChannel channel = new NotificationChannel(CHANNEL, L.pick("悬浮截图","Floating capture"), NotificationManager.IMPORTANCE_LOW);
        channel.setShowBadge(false);
        manager.createNotificationChannel(channel);
        PendingIntent open = PendingIntent.getActivity(this, 1,
                new Intent(this, MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP | Intent.FLAG_ACTIVITY_CLEAR_TOP),
                PendingIntent.FLAG_IMMUTABLE);
        PendingIntent stop = PendingIntent.getService(this, 2,
                new Intent(this, CaptureService.class).setAction(STOP), PendingIntent.FLAG_IMMUTABLE);
        Notification.Builder note=new Notification.Builder(this, CHANNEL)
                .setSmallIcon(R.drawable.ic_capture)
                .setContentTitle(recorder==null?L.pick("一帧截图已开启","FrameCut is active"):L.pick("一帧截图 · 正在录制","FrameCut · Recording"))
                .setContentText(recorder!=null?L.pick("点「停止录制」保存文件","Tap Stop recording to save"):projecting?L.pick("悬浮截图和中转站已就绪","Capture tools are ready"):L.pick("截图时将请求系统授权","System consent will be requested for capture"))
                .setContentIntent(open)
                .setCategory(Notification.CATEGORY_SERVICE)
                .setOngoing(true)
                .setOnlyAlertOnce(true)
                .addAction(new Notification.Action.Builder(null, L.pick("关闭悬浮工具","Stop floating tools"), stop).build())
                ;
        if(recorder!=null)note.addAction(new Notification.Action.Builder(null,L.pick("停止录制","Stop recording"),PendingIntent.getService(this,3,
            new Intent(this,CaptureService.class).setAction(STOP_RECORD),PendingIntent.FLAG_IMMUTABLE)).build());
        if(recorder!=null)note.addAction(new Notification.Action.Builder(null,L.pick("找回边框","Reveal grip"),PendingIntent.getService(this,4,
            new Intent(this,CaptureService.class).setAction(ADJUST_RECORD),PendingIntent.FLAG_IMMUTABLE)).build());
        return note.build();
    }

    private Rect screenBounds() {
        if (Build.VERSION.SDK_INT >= 30) return windows.getMaximumWindowMetrics().getBounds();
        Point size = new Point();
        windows.getDefaultDisplay().getRealSize(size);
        return new Rect(0, 0, size.x, size.y);
    }

    private int density() {
        return overlayContext.getResources().getDisplayMetrics().densityDpi;
    }

    private WindowManager.LayoutParams layout(int width, int height, int flags) {
        WindowManager.LayoutParams params = new WindowManager.LayoutParams(width, height,
                WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
                flags | WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN, PixelFormat.TRANSLUCENT);
        params.gravity = Gravity.TOP | Gravity.LEFT;
        if (Build.VERSION.SDK_INT >= 30) {
            params.setFitInsetsTypes(0);
            params.layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS;
        } else {
            params.layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES;
        }
        return params;
    }

    // Avoidance is transient. Only explicit drags ever write to the position preferences.
    private boolean adjustedByAvoidance;
    AvoidanceService.Target avoidanceTarget() {
        if (!running || screenBlocked || !canShowOnScreen() || bubble == null || !bubble.isAttachedToWindow()
                || draggingBubble || bubbleMenu != null || shelf != null || opening || editor != null
                || recorder != null || startingRecord || awaitingConsent
                || (bubbleAnimation != null && bubbleAnimation.isRunning())) return null;
        Rect range = bubbleRange(lastBubbleArea);
        int top = range.top+Math.round(range.height()*CropCanvas.clamp(positions().getFloat("y",0.54f),0f,1f));
        Rect icon = new Rect(bubbleLeft,bubbleParams.y,bubbleLeft+bubbleParams.width,bubbleParams.y+bubbleParams.height);
        return new AvoidanceService.Target(icon, range, top, Ui.dp(overlayContext, 5));
    }

    void avoidButtons(AvoidanceService.Target result) {
        AvoidanceService.Target current = avoidanceTarget();
        if (current == null || !AvoidanceService.enabled(this) || !result.range.equals(current.range)
                || !result.icon.equals(current.icon) || result.preferred != current.preferred) return;
        int y = result.position();
        if (y == bubbleParams.y) return;
        adjustedByAvoidance = y != result.preferred;
        bubbleParams.y = y;
        windows.updateViewLayout(bubble, bubbleParams);
    }

    void resetAvoidance() {
        if (adjustedByAvoidance && bubble != null && !draggingBubble) {
            stopBubbleAnimation();
            restoreBubblePosition();
        }
        adjustedByAvoidance = false;
    }

    private void showBubble() {
        if (!running || screenBlocked || bubble != null || editor != null || opening || recorder!=null||startingRecord) return;
        ImageButton button = new ImageButton(overlayContext);
        button.setBackground(null);
        button.setImageResource(R.drawable.ic_floating_capture);
        button.setScaleType(ImageView.ScaleType.MATRIX);
        button.setCropToPadding(true);
        button.setPadding(0, 0, 0, 0);
        button.setFocusable(true);
        button.setOnClickListener(v -> {
            boolean docked=bubbleDocked;
            if(docked)slideBubble(false);
            if(bubbleAnimation!=null&&bubbleAnimation.isRunning())bubbleAnimation.end();
            if(bubbleParams.width<bubbleSize()||bubble.getAlpha()<1f)restoreBubblePosition();
            if(shelf!=null){performTool("snap");return;}
            if(shelfEnabled() && Library.prefs(this).getBoolean("shelfFirst",true)){openShelf();return;}
            if(docked){scheduleBubbleDock();return;}
            if(shelfEnabled()){performTool("snap");return;}
            if(pins.isEmpty())performTool("snap");else showBubbleMenu();
        });
        button.setOnTouchListener(new BubbleDrag());
        button.setOnApplyWindowInsetsListener((v, insets) -> {
            if (!main.hasCallbacks(insetsChanged)) main.post(insetsChanged);
            return v.onApplyWindowInsets(insets);
        });
        bubbleDocked = false;
        bubbleParams = layout(1, 1, WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE
                | WindowManager.LayoutParams.FLAG_SPLIT_TOUCH);
        restoreBubblePosition();
        try {
            windows.addView(button, bubbleParams);
            bubble = button;
            AvoidanceService.attach(this);
            scheduleDisplayCheck();
            updateBubbleImage();
            refreshBubbleLabel();
            scheduleBubbleDock();
        } catch (RuntimeException e) {
            Log.w(TAG, "Cannot show capture button", e);
            toast(L.pick("无法显示悬浮按钮，请检查悬浮窗权限","Cannot display edge button. Check overlay permission."));
            shutDown();
        }
    }

    private void scheduleBubbleDock() {
        main.removeCallbacks(dockBubble);
        if (bubble != null && !bubbleDocked && !draggingBubble && bubbleMenu == null && shelf==null && Library.prefs(this).getBoolean("tuck",true)) {
            main.postDelayed(dockBubble, BUBBLE_IDLE_MS);
        }
    }

    private void dockBubbleIfIdle() {
        if (bubble == null || bubbleDocked || draggingBubble || bubbleMenu != null || shelf!=null || !Library.prefs(this).getBoolean("tuck",true)) return;
        slideBubble(true);
    }

    private void slideBubble(boolean dock) {
        stopBubbleAnimation();
        bubbleDocked = dock;
        refreshBubbleLabel();
        Rect workspace = bubbleWorkspace();
        int fromX = bubbleArtX;
        int targetX = restingBubbleX(workspace);
        int y = bubbleParams.y;
        float fromAlpha = bubble.getAlpha();
        float targetAlpha = dock ? DOCKED_ALPHA : 1f;
        bubbleAnimation = ValueAnimator.ofFloat(0f, 1f);
        bubbleAnimation.setDuration(BUBBLE_SLIDE_MS);
        bubbleAnimation.addUpdateListener(animation -> {
            float fraction = (float) animation.getAnimatedValue();
            placeBubble(Math.round(fromX + (targetX - fromX) * fraction), y, workspace);
            bubble.setAlpha(fromAlpha + (targetAlpha - fromAlpha) * fraction);
            updateBubbleImage();
            windows.updateViewLayout(bubble, bubbleParams);
        });
        bubbleAnimation.addListener(new android.animation.AnimatorListenerAdapter() {
            @Override public void onAnimationEnd(android.animation.Animator animation) {
                if (bubble != null && !draggingBubble) AvoidanceService.refresh();
            }
        });
        bubbleAnimation.start();
    }

    private void stopBubbleAnimation() {
        if (bubbleAnimation != null) {
            bubbleAnimation.cancel();
            bubbleAnimation = null;
        }
    }

    private int bubbleSize() {
        return Ui.dp(overlayContext, BUBBLE_SIZE_DP);
    }

    private Rect bubbleRange(Rect area) {
        int size = bubbleSize();
        return new Rect(area.left, area.top, Math.max(area.left, area.right - size),
                Math.max(area.top, area.bottom - size));
    }

    private Rect overlayWorkspace() {
        Rect bounds;
        int margin = Ui.dp(overlayContext, OVERLAY_MARGIN_DP);
        Insets insets = Insets.NONE;
        if (Build.VERSION.SDK_INT >= 30) {
            WindowMetrics metrics = windows.getMaximumWindowMetrics();
            bounds = metrics.getBounds();
            insets = metrics.getWindowInsets().getInsetsIgnoringVisibility(WindowInsets.Type.systemBars()
                    | WindowInsets.Type.displayCutout());
        } else {
            bounds = screenBounds();
            if (bubble != null && bubble.getRootWindowInsets() != null) {
                insets = bubble.getRootWindowInsets().getStableInsets();
            }
        }
        int left = margin + insets.left;
        int top = margin + insets.top;
        return new Rect(left, top, Math.max(left + 1, bounds.width() - insets.right - margin),
                Math.max(top + 1, bounds.height() - insets.bottom - margin));
    }

    private SharedPreferences positions() {
        return getSharedPreferences("bubble", MODE_PRIVATE);
    }

    private int restingBubbleX(Rect workspace) {
        boolean right = positions().getFloat("x", 1) >= 0.5f;
        Rect range = bubbleRange(workspace);
        if (!bubbleDocked) return right ? range.right : range.left;
        int margin = Ui.dp(overlayContext, OVERLAY_MARGIN_DP);
        int visible = (bubbleSize() + 1) / 2;
        return right ? workspace.right + margin - visible : workspace.left - margin - (bubbleSize() - visible);
    }

    private void placeBubble(int artX, int y, Rect workspace) {
        int size = bubbleSize();
        int margin = Ui.dp(overlayContext, OVERLAY_MARGIN_DP);
        // Keep the window on-screen and translate the original artwork inside its visible part.
        int left = Math.max(artX, workspace.left - margin);
        int right = Math.min(artX + size, workspace.right + margin);
        bubbleArtX = artX;
        bubbleLeft = left;
        boolean fromRight = !draggingBubble && artX + size/2 >= workspace.centerX();
        bubbleParams.gravity = Gravity.TOP | (fromRight ? Gravity.RIGHT : Gravity.LEFT);
        bubbleParams.x = fromRight ? Math.max(0, bubbleScreenWidth - right) : left;
        bubbleParams.y = y;
        bubbleParams.width = Math.max(1, right - left);
        bubbleParams.height = size;
    }

    private void updateBubbleImage() {
        float scale = bubbleParams.height / (float) bubble.getDrawable().getIntrinsicHeight();
        bubbleMatrix.setScale(scale, scale);
        bubbleMatrix.postTranslate(bubbleArtX - bubbleLeft, 0);
        bubble.setImageMatrix(bubbleMatrix);
    }

    private void restoreBubblePosition() { restoreBubblePosition(bubbleWorkspace()); }

    private void restoreBubblePosition(Rect workspace) {
        adjustedByAvoidance = false;
        lastBubbleArea.set(workspace);
        Rect range = bubbleRange(workspace);
        SharedPreferences saved = positions();
        int y = range.top + Math.round(range.height() * CropCanvas.clamp(saved.getFloat("y", 0.54f), 0f, 1f));
        placeBubble(restingBubbleX(workspace), y, workspace);
        if (bubble != null) {
            bubble.setAlpha(bubbleDocked ? DOCKED_ALPHA : 1f);
            updateBubbleImage();
            windows.updateViewLayout(bubble, bubbleParams);
            AvoidanceService.refresh();
        }
    }

    private void beginCapture() {
        if (!running || screenBlocked || opening || editor != null || awaitingConsent || recorder!=null||startingRecord || !canShowOnScreen()) return;
        closeShelf();
        if (frames == null) {
            requestConsent();
            return;
        }
        opening = true;
        removeBubble();
        setPinsVisible(false);
        if(textNote!=null)textNote.captureMode(true);
        main.postDelayed(requestFrame,textNote!=null?textNote.settleDelay():70);
    }

    private boolean shelfEnabled(){return Library.prefs(this).getBoolean("shelf",true);}
    private void closeShelf(){
        dismissRail();
        if(shelf==null)return;try{windows.removeViewImmediate(shelf);}catch(IllegalArgumentException ignored){}shelf=null;
        refreshBubbleLabel();scheduleBubbleDock();
        AvoidanceService.refresh();
    }
    private void fitShelf(){
        if(shelf==null)return;Rect a=overlayWorkspace();SharedPreferences p=Library.prefs(this);
        shelfParams.width=Math.min(a.width(),Ui.dp(overlayContext,Math.max(220,Math.min(620,p.getInt("shelfW",320)))));
        shelfParams.height=Math.min(a.height(),Ui.dp(overlayContext,Math.max(250,Math.min(760,p.getInt("shelfH",370)))));
        shelfParams.x=(int)CropCanvas.clamp(shelfParams.x,a.left,a.right-shelfParams.width);
        shelfParams.y=(int)CropCanvas.clamp(shelfParams.y,a.top,a.bottom-shelfParams.height);
        if(shelf.isAttachedToWindow())windows.updateViewLayout(shelf,shelfParams);
    }
    private void openShelf(){
        if(!shelfEnabled()||!running||screenBlocked||!canShowOnScreen()||shelf!=null||recorder!=null||opening||editor!=null)return;
        dismissMenu();main.removeCallbacks(dockBubble);
        shelfParams=layout(1,1,WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE|WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL);
        shelf=new MobileShelf(overlayContext,new MobileShelf.Actions(){
            public void close(){closeShelf();}
            public boolean drag(View source,Library.Item item){return dragFromShelf(source,item);}
            public void tool(String name){performTool(name);}
            public boolean available(String name){
                switch (name) {
                    case "repeat":
                        Rect full = screenBounds();
                        return previousRegion(full.width(), full.height()) != null;
                    case "interactive":
                        for (PinWindow pin : pins) if (pin.isThrough()) return true;
                        return false;
                    case "unpin": return selectedPinCount() > 0;
                    case "hide": case "opacity": case "through": case "unpinAll": return !pins.isEmpty();
                    default: return true;
                }
            }
            public void move(float dx,float dy,boolean save){
                if(shelf==null)return;shelfParams.x+=Math.round(dx);shelfParams.y+=Math.round(dy);fitShelf();
                if(save){Rect a=overlayWorkspace();positions().edit().putFloat("panelX",(shelfParams.x-a.left)/(float)Math.max(1,a.width()-shelfParams.width))
                    .putFloat("panelY",(shelfParams.y-a.top)/(float)Math.max(1,a.height()-shelfParams.height)).apply();}
            }
        });
        Rect a=overlayWorkspace();fitShelf();shelfParams.x=a.left+Math.round((a.width()-shelfParams.width)*positions().getFloat("panelX",.5f));
        shelfParams.y=a.top+Math.round((a.height()-shelfParams.height)*positions().getFloat("panelY",.45f));fitShelf();
        try{windows.addView(shelf,shelfParams);
            if(bubble!=null){windows.removeViewImmediate(bubble);windows.addView(bubble,bubbleParams);}refreshBubbleLabel();
        }catch(RuntimeException e){closeShelf();toast(L.pick("请检查悬浮窗权限","Check overlay permission"));}
    }
    private void dismissRail(){
        draggingItem=null;
        if(dropRail!=null){if(dropRail.isAttachedToWindow())windows.removeViewImmediate(dropRail);dropRail=null;}
    }
    private boolean dragFromShelf(View source,Library.Item item){
        if(dropRail!=null||shelf==null||!Library.prefs(this).getBoolean("dropActions",true))return false;
        Rect work=overlayWorkspace();LinearLayout rail=new LinearLayout(overlayContext);rail.setGravity(Gravity.CENTER);
        int pad=Ui.dp(overlayContext,6);rail.setPadding(pad,pad,pad,pad);rail.setElevation(pad);
        rail.setBackground(Ui.outlined(overlayContext,0xf5e3f2e6,17,0xffaccbb7));
        String[] labels=item.text()?new String[]{L.pick("复制","Copy"),L.pick("发送","Send")}:
            new String[]{L.pick("所在位置","Location"),L.pick("打开","Open"),L.pick("发送","Send")};
        for(String label:labels){
            TextView target=Ui.action(overlayContext,label,Ui.GREEN,Ui.WHITE);rail.addView(target,new LinearLayout.LayoutParams(0,-1,1));
            target.setOnDragListener((v,e)->{
                if(draggingItem!=item)return false;
                switch(e.getAction()){
                    case android.view.DragEvent.ACTION_DRAG_ENTERED:target.setAlpha(.60f);return true;
                    case android.view.DragEvent.ACTION_DRAG_EXITED:target.setAlpha(1);return true;
                    case android.view.DragEvent.ACTION_DROP:
                        ClipData payload=e.getClipData();if(payload==null||payload.getItemCount()==0)return false;
                        ClipData.Item first=payload.getItemAt(0);boolean same=item.text()?first.getText()!=null&&item.value.contentEquals(first.getText()):item.uri().equals(first.getUri());
                        if(!same)return false;
                        main.post(()->{closeShelf();if(label.equals(L.pick("所在位置","Location")))Library.locate(this,item);
                            else if(label.equals(L.pick("发送","Send")))Library.share(this,item);else Library.open(this,item);});return true;
                    case android.view.DragEvent.ACTION_DRAG_ENDED:main.post(()->{if(dropRail==rail)dismissRail();});return true;
                    default:return true;
                }
            });
        }
        int w=Math.min(work.width()-2*pad,Ui.dp(overlayContext,340)),h=Ui.dp(overlayContext,59);
        WindowManager.LayoutParams pos=layout(w,h,WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE|WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL);
        pos.x=work.centerX()-w/2;pos.y=work.bottom-h-pad;draggingItem=item;dropRail=rail;
        try{windows.addView(rail,pos);rail.postOnAnimation(()->{
            if(dropRail!=rail)return;
            if(!source.isAttachedToWindow()||!Library.drag(source,item)){dismissRail();toast(L.pick("请点下方的打开或发送","Use Open or Send below"));}
        });return true;}catch(RuntimeException ex){dismissRail();return false;}
    }

    private void performTool(String name){
        if(name==null||screenBlocked||!canShowOnScreen())return;
        closeShelf();dismissMenu();
        switch(name){
            case "shelf":openShelf();return;
            case "write":
                if(opening||editor!=null||startingRecord||recorder!=null)return;
                if(textNote!=null){textNote.focus(true);return;}
                openTextNote(true);
                return;
            case "add":Library.launch(this,new Intent(this,LibraryActivity.class).putExtra("page","add"));return;
            case "hide":pinsHidden=!pinsHidden;setPinsVisible(true);return;
            case "interactive":for(PinWindow pin:pins)pin.passThrough(false,pins.size());return;
            case "through":for(PinWindow pin:pins)if(selectedPinCount()==0||pin.isSelected())pin.passThrough(true,pins.size());toast(L.pick("从工具页恢复贴图交互","Restore touch using Tools"));return;
            case "opacity":for(PinWindow pin:pins)if(selectedPinCount()==0||pin.isSelected())pin.cycleAlpha();return;
            case "unpin":removeSelectedPins();return;
            case "unpinAll":removeAllPins();return;
            case "clipboard":Library.launch(this,new Intent(this,LibraryActivity.class).putExtra("page","clipboard"));return;
            case "repeat":case "video":case "gif":case "snap":mode=name;beginCapture();return;
            default:return;
        }
    }
    private void loadPin(android.net.Uri uri){
        if(!running||screenBlocked||!"content".equals(uri.getScheme()))return;
        Shots.IMAGE_READS.execute(()->{try{
            Bitmap image=Library.preview(this,Library.describe(this,uri),1600);
            main.post(()->{if(!running||screenBlocked||!canShowOnScreen()){image.recycle();return;}pinsHidden=false;closeShelf();pin(image);restoreFloating();});
        }catch(Exception|OutOfMemoryError e){main.post(()->toast(L.pick("无法读取此图片，请检查原图和权限","Cannot read image. Check the original and access permissions.")));}});
    }
    private Rect previousRegion(int width, int height) {
        SharedPreferences p = Library.prefs(this);
        Rect r = Rect.unflattenFromString(p.getString("lastRect",""));
        if (r == null || r.isEmpty() || p.getInt("lastW",0) != width || p.getInt("lastH",0) != height
                || !new Rect(0, 0, width, height).contains(r)) return null;
        return r;
    }

    private boolean repeat(Bitmap frame){
        Rect r = previousRegion(frame.getWidth(), frame.getHeight());
        if(r==null){
            mode="snap";toast(L.pick("请先重新框选一次","Select a new area first"));return false;}
        Bitmap b=Bitmap.createBitmap(frame,r.left,r.top,r.width(),r.height());if(b!=frame)frame.recycle();mode="snap";
        String out=Library.prefs(this).getString("lastOut","ALBUM");Shots.IO.execute(()->{try{
            File shot=Shots.save(this,b);if("ALBUM".equals(out))Shots.exportToAlbum(this,shot);
            main.post(()->{if(running&&!screenBlocked){if("PIN".equals(out)){pin(b,r);}else{if("CLIPBOARD".equals(out))Shots.copy(this,shot);b.recycle();}
                restoreFloating();}else b.recycle();Shots.announce(this);toast(L.pick("已重截原区域","Captured the same area"));});
        }catch(Exception e){b.recycle();main.post(()->{toast(L.pick("重截保存失败","Recapture failed"));restoreFloating();});}});return true;
    }
    private void startRegion(Rect crop,boolean gif){
        Rect full=screenBounds();startingRecord=true;removeEditor();removeBubble();setPinsVisible(false);mode="snap";
        main.postDelayed(()->{
            if(!startingRecord||!running||screenBlocked||frames==null){startingRecord=false;restoreFloating();return;}
            startingRecord=false;
            boolean started=false;
            try{
                recordingGuide=new RecordingGuide(overlayContext,windows,full,overlayWorkspace(),crop,this::layout,this::stopRegion,textNote!=null);
                if(textNote!=null)textNote.recording(recordingGuide.opacity());
                recordingGuide.show();
                recorder=new MobileRecording(this,frames,full,crop,gif,recordingGuide,(uri,msg)->{
                    recorder=null;recordingNow=false;removeGuide();if(running){if(shutdownAfterRecording)shutDown();else{showForeground(authorized);restoreFloating();}}Shots.announce(this);toast(msg);
                });
                recorder.start(density());started=true;recordingNow=true;Shots.announce(this);showForeground(true);
            }catch(Exception e){
                removeGuide();
                if(started)recorder.stop();else{recorder=null;recordingNow=false;restoreFloating();}
                toast(L.pick("无法开始录制：","Could not start recording: ")+e.getMessage());
            }
        },110);
    }
    private void removeGuide(){if(recordingGuide!=null){recordingGuide.close();recordingGuide=null;}}
    private void stopRegion(){startingRecord=false;if(recorder!=null)recorder.stop();removeGuide();}
    private void requestConsent() {
        if (!CapturePermissions.allowsBackground(this)) {
            toast(L.pick("请从应用的「权限」页面授权屏幕捕获","Allow screen capture in FrameCut permissions"));
            return;
        }
        awaitingConsent = true;
        try {
            startActivity(new Intent(this, ProjectionConsentActivity.class)
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_EXCLUDE_FROM_RECENTS));
        } catch (RuntimeException e) {
            awaitingConsent = false;
            toast(L.pick("请打开一帧截图授权屏幕捕获","Open FrameCut to allow screen capture"));
            Log.w(TAG, "Cannot open screen consent", e);
        }
    }

    private String bubbleLabel() {
        if(shelf!=null)return L.pick("截图","Capture");
        if(shelfEnabled()&&Library.prefs(this).getBoolean("shelfFirst",true))return L.pick("打开中转站","Open shelf");
        if (bubbleDocked) return L.pick("展开截图按钮","Expand capture button");
        if (pins.isEmpty()) return L.pick("区域截图","Capture area");
        int selected = selectedPinCount();
        return selected == 0 ? L.pick("截图和贴图菜单","Capture and pin menu") : L.pick("截图和贴图菜单，已选 ","Capture and pin menu, selected: ") + selected + L.pick(" 张"," images");
    }

    private void showBubbleMenu() {
        if (bubbleMenu != null) return;
        Context context = overlayContext;
        LinearLayout menu = Ui.stack(context);
        int pad = Ui.dp(context, 6);
        menu.setPadding(pad, pad, pad, pad);
        menu.setBackground(Ui.outlined(context, 0xff192922, 18, 0xff435c50));
        addMenuItem(menu, L.pick("截图","Capture"), ()->performTool("snap"));
        addMenuItem(menu, L.pick("区域录屏","Record video"), ()->performTool("video"));
        addMenuItem(menu, L.pick("制作 GIF","Record GIF"), ()->performTool("gif"));
        if(shelfEnabled())addMenuItem(menu,L.pick("中转站","Shelf"),this::openShelf);
        int selected = selectedPinCount();
        if (selected == 0) {
            TextView hint = Ui.text(context, L.pick("未选中图片","No selected pins"), 14, 0xffff7f86);
            hint.setGravity(Gravity.CENTER_VERTICAL);
            hint.setPadding(Ui.dp(context, 16), 0, Ui.dp(context, 8), 0);
            menu.addView(hint, new LinearLayout.LayoutParams(-1, Ui.dp(context, 38)));
        } else {
            addMenuItem(menu, L.pick("取消选中贴图 (","Close selected pins (") + selected + ")", this::removeSelectedPins);
        }
        addMenuItem(menu, L.pick("一键取消","Close all pins"), this::removeAllPins);
        int width = Ui.dp(context, 176);
        menu.measure(View.MeasureSpec.makeMeasureSpec(width, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(0, View.MeasureSpec.UNSPECIFIED));
        int height = menu.getMeasuredHeight();
        bubbleMenu = new PopupWindow(menu, width, height, true);
        bubbleMenu.setBackgroundDrawable(Ui.round(context, 0xff192922, 18));
        bubbleMenu.setOutsideTouchable(true);
        bubbleMenu.setElevation(Ui.dp(context, 8));
        main.removeCallbacks(dockBubble);
        bubbleMenu.setOnDismissListener(() -> {
            bubbleMenu = null;
            scheduleBubbleDock();
        });
        Rect area = overlayWorkspace();
        int gap = Ui.dp(context, 8);
        int left = (int) CropCanvas.clamp(bubbleLeft + bubbleParams.width / 2f - width / 2f,
                area.left, area.right - width);
        boolean above = bubbleParams.y - height - gap >= area.top;
        bubbleMenu.showAsDropDown(bubble, left - bubbleLeft, above ? -bubbleParams.height - height - gap : gap);
    }

    private void addMenuItem(LinearLayout menu, String label, Runnable action) {
        TextView item = Ui.action(overlayContext, label, Ui.WHITE, 0xff192922);
        item.setGravity(Gravity.CENTER_VERTICAL);
        menu.addView(item, new LinearLayout.LayoutParams(-1, -2));
        item.setOnClickListener(view -> {
            dismissMenu();
            action.run();
        });
    }

    private void dismissMenu() {
        if (bubbleMenu != null) bubbleMenu.dismiss();
    }

    private void openTextNote(boolean startEditing) {
        try{
            textNote=new FloatingTextNote(overlayContext,windows,layout(1,1,
                WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL|WindowManager.LayoutParams.FLAG_WATCH_OUTSIDE_TOUCH),
                this::overlayWorkspace,()->{if(textNote!=null){textNote.close(true);textNote=null;}},startEditing);
        }catch(WindowManager.BadTokenException|SecurityException e){
            if(startEditing)toast(L.pick("请检查悬浮窗权限","Check overlay permission"));
        }
    }
    private void restoreFloating() {
        if (!running || screenBlocked || editor != null || opening || startingRecord || recorder!=null) return;
        if(textNote==null && getSharedPreferences("text-note",MODE_PRIVATE).getBoolean("open",false))openTextNote(false);
        if(textNote!=null){textNote.captureMode(false);textNote.blocked(false);}
        setPinsVisible(true);
        showBubble();
    }

    private void setPinsVisible(boolean visible) {
        for (PinWindow pin : pins) pin.setVisibility(visible && !pinsHidden ? View.VISIBLE : View.INVISIBLE);
    }

    private int selectedPinCount() {
        int selected = 0;
        for (PinWindow pin : pins) {
            if (pin.isSelected()) selected++;
        }
        return selected;
    }

    private void refreshBubbleLabel() {
        if (bubble == null) return;
        String label = bubbleLabel();
        bubble.setContentDescription(label);
        bubble.setTooltipText(label);
    }

    private void removeSelectedPins() {
        for (int i = pins.size() - 1; i >= 0; i--) {
            if (pins.get(i).isSelected()) pins.remove(i).detach();
        }
        for (int i = 0; i < pins.size(); i++) pins.get(i).setNumber(i + 1);
        if (pins.isEmpty()) nextPinSlot = 0;
        refreshBubbleLabel();
    }

    private void removeAllPins() {
        while (!pins.isEmpty()) pins.remove(pins.size() - 1).detach();
        nextPinSlot = 0;
        refreshBubbleLabel();
    }

    private void pin(Bitmap bitmap){pin(bitmap,null);}
    private void pin(Bitmap bitmap,Rect original) {
        pinsHidden=false;
        try {
            PinWindow pin = new PinWindow(overlayContext, bitmap, windows,
                    layout(1, 1, WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE
                            | WindowManager.LayoutParams.FLAG_SPLIT_TOUCH), this::overlayWorkspace, nextPinSlot,original);
            pin.setOnClickListener(view -> {
                pin.toggleSelection();
                refreshBubbleLabel();
                if (shelf != null) shelf.refreshTools();
            });
            pin.setNumber(pins.size() + 1);
            pin.setVisibility(View.INVISIBLE);
            pin.attach();
            pins.add(pin);
            nextPinSlot = (nextPinSlot + 1) % 6;
        } catch (RuntimeException | OutOfMemoryError e) {
            Log.w(TAG, "Cannot show pinned screenshot", e);
            toast(L.pick("已存应用，贴到屏幕失败","Saved in history. Pin failed."));
        }
    }

    private void takeFrame(boolean canRetryAfterRotation) {
        if (frames == null || !opening) return;
        if (!canShowOnScreen()) {
            cancelPendingFrame();
            return;
        }
        Rect requested = screenBounds();
        try {
            frames.capture(requested.width(), requested.height(), density(), bitmap -> {
                if (!canShowOnScreen()) {
                    if (bitmap != null) bitmap.recycle();
                    cancelPendingFrame();
                    return;
                }
                if (!requested.equals(screenBounds()) && canRetryAfterRotation) {
                    if (bitmap != null) bitmap.recycle();
                    takeFrame(false);
                    return;
                }
                opening = false;
                if (bitmap == null) {
                    toast(L.pick("暂时取不到画面，请再点一次","No screen frame yet. Tap to retry."));
                    restoreFloating();
                } else {
                    if("repeat".equals(mode)&&repeat(bitmap))return;
                    showEditor(bitmap);
                }
            });
        } catch (RuntimeException e) {
            Log.w(TAG, "Cannot request screen frame", e);
            opening = false;
            toast(L.pick("暂时取不到画面，请再点一次","No screen frame yet. Tap to retry."));
            restoreFloating();
        }
    }

    private void showEditor(Bitmap frame) {
        CaptureEditor view = new CaptureEditor(overlayContext, frame, new CaptureEditor.Actions() {
            @Override public void cancel() { closeEditor(); }
            @Override public void finish(CaptureEditor.Output output) { saveSelection(output); }
        });
        try {
            if("video".equals(mode)||"gif".equals(mode))view.recordingMode("gif".equals(mode)?" GIF":L.pick("录屏","Video"));
            windows.addView(view, layout(WindowManager.LayoutParams.MATCH_PARENT,
                    WindowManager.LayoutParams.MATCH_PARENT, WindowManager.LayoutParams.FLAG_ALT_FOCUSABLE_IM));
            editor = view;
        } catch (RuntimeException e) {
            Log.w(TAG, "Cannot show screenshot editor", e);
            frame.recycle();
            toast(L.pick("无法打开截图编辑","Could not open capture editor"));
            restoreFloating();
        }
    }

    private void saveSelection(CaptureEditor.Output output) {
        CaptureEditor current = editor;
        if (current == null || !current.canSave()) return;
        Rect crop=current.region();
        if("video".equals(mode)||"gif".equals(mode)){startRegion(crop,"gif".equals(mode));return;}
        Rect full=screenBounds();
        if(!"import".equals(mode))Library.prefs(this).edit().putString("lastRect",crop.flattenToString()).putInt("lastW",full.width()).putInt("lastH",full.height()).putString("lastOut",output.name()).apply();
        Bitmap bitmap;
        try {
            bitmap = current.render();
        } catch (RuntimeException | OutOfMemoryError e) {
            Log.w(TAG, "Cannot render selection", e);
            toast(L.pick("无法生成截图","Could not create screenshot"));
            return;
        }
        current.setBusy(true);
        Shots.IO.execute(() -> {
            File saved = null;
            boolean album = false;
            Bitmap preview = null;
            try {
                saved = Shots.save(this, bitmap);
                if (output == CaptureEditor.Output.ALBUM) {
                    Shots.exportToAlbum(this, saved);
                    album = true;
                } else if (output == CaptureEditor.Output.PIN) {
                    preview = pinPreview(bitmap);
                }
            } catch (IOException | RuntimeException | OutOfMemoryError e) {
                Log.w(TAG, "Cannot save screenshot", e);
            } finally {
                if (preview != bitmap) bitmap.recycle();
            }
            File result = saved;
            boolean albumSaved = album;
            Bitmap pinImage = preview;
            main.post(() -> completeSave(current, result, output, albumSaved, pinImage));
        });
    }

    private static Bitmap pinPreview(Bitmap source) {
        float scale = 1280f / Math.max(source.getWidth(), source.getHeight());
        return scale >= 1 ? source : Bitmap.createScaledBitmap(source, Math.max(1, Math.round(source.getWidth() * scale)),
                Math.max(1, Math.round(source.getHeight() * scale)), true);
    }

    private void completeSave(CaptureEditor current, File file, CaptureEditor.Output output, boolean album, Bitmap preview) {
        if (file != null) Shots.announce(this);
        if (editor != current) {
            if (preview != null) preview.recycle();
            return;
        }
        if (file == null) {
            toast(L.pick("保存失败，请检查剩余空间","Save failed. Check free space."));
            current.setBusy(false);
            return;
        }
        if (output == CaptureEditor.Output.CLIPBOARD) {
            try {
                Shots.copy(this, file);
                if (Build.VERSION.SDK_INT < 33) toast(L.pick("已复制图片","Image copied"));
            } catch (RuntimeException e) {
                Log.w(TAG, "Cannot copy screenshot", e);
                toast(L.pick("已存应用，复制失败","Saved in history. Copy failed."));
            }
        } else if (output == CaptureEditor.Output.ALBUM) {
            toast(album ? L.pick("已保存到相册","Saved to album") : L.pick("已存应用，相册保存失败","Saved in history. Album export failed."));
        } else if (preview != null) {
            pin(preview,"import".equals(mode)?null:current.region());
        } else {
            toast(L.pick("已存应用，贴到屏幕失败","Saved in history. Pin failed."));
        }
        closeEditor();
    }

    private void closeEditor() {
        mode="snap";removeEditor();
        restoreFloating();
    }

    private void removeEditor() {
        if (editor == null) return;
        windows.removeViewImmediate(editor);
        editor = null;
    }

    private void removeBubble() {
        dismissMenu();
        main.removeCallbacks(dockBubble);
        stopBubbleAnimation();
        if (bubble == null) return;
        AvoidanceService.detach(this);
        windows.removeViewImmediate(bubble);
        bubble = null;
        adjustedByAvoidance = false;
        draggingBubble = false;
    }

    private void shutDown() {
        running = false;
        main.removeCallbacks(resumeScreen);
        stopSelf();
    }

    private void toast(String message) {
        Toast.makeText(this, message, Toast.LENGTH_SHORT).show();
    }

    // A right-aligned window stays attached to the right during the WM's first
    // rotation pass, even before this process receives its new display metrics.
    private int bubbleLeft, bubbleScreenWidth, lastRotation, lastDensity;
    private final Rect lastDisplay = new Rect(), lastBubbleArea = new Rect();
    private final Runnable settleDisplay = () -> refreshDisplay(false);
    private final Runnable lateDisplay = () -> refreshDisplay(true);
    private final Runnable insetsChanged = () -> refreshDisplay(false);
    private final DisplayManager.DisplayListener displayListener = new DisplayManager.DisplayListener() {
        public void onDisplayAdded(int id) {}
        public void onDisplayRemoved(int id) {}
        public void onDisplayChanged(int id) {
            if (id == Display.DEFAULT_DISPLAY && running) {
                refreshDisplay(false);
                scheduleDisplayCheck();
            }
        }
    };

    private void scheduleDisplayCheck() {
        main.removeCallbacks(settleDisplay);
        main.removeCallbacks(lateDisplay);
        main.postDelayed(settleDisplay, 100);
        main.postDelayed(lateDisplay, 420);
    }

    private Rect bubbleWorkspace() {
        Rect bounds = screenBounds();
        bubbleScreenWidth = bounds.width();
        int margin = Ui.dp(overlayContext, OVERLAY_MARGIN_DP);
        WindowInsets actual = bubble == null ? null : bubble.getRootWindowInsets();
        Insets bars = Insets.NONE, cut = Insets.NONE;
        int keyboard = 0;
        if (Build.VERSION.SDK_INT >= 30) {
            WindowInsets metrics = windows.getCurrentWindowMetrics().getWindowInsets();
            int status = WindowInsets.Type.statusBars(), nav = WindowInsets.Type.navigationBars();
            WindowInsets visibility = actual == null ? metrics : actual;
            int types = (visibility.isVisible(status) ? status : 0) | (visibility.isVisible(nav) ? nav : 0);
            if (types != 0) bars = metrics.getInsetsIgnoringVisibility(types);
            cut = metrics.getInsetsIgnoringVisibility(WindowInsets.Type.displayCutout());
            keyboard = metrics.getInsets(WindowInsets.Type.ime()).bottom;
        } else if (actual != null) {
            bars = actual.getSystemWindowInsets();
            android.view.DisplayCutout hole = actual.getDisplayCutout();
            if (hole != null) cut = Insets.of(hole.getSafeInsetLeft(), hole.getSafeInsetTop(),
                    hole.getSafeInsetRight(), hole.getSafeInsetBottom());
        }
        int l = Math.max(bars.left, cut.left) + margin, t = Math.max(bars.top, cut.top) + margin;
        int r = bounds.width() - Math.max(bars.right, cut.right) - margin;
        int b = bounds.height() - Math.max(keyboard, Math.max(bars.bottom, cut.bottom)) - margin;
        return new Rect(l, t, Math.max(l+1, r), Math.max(t+1, b));
    }

    private void refreshDisplay(boolean settled) {
        if (!running || windows == null) return;
        Rect bounds = screenBounds();
        int rotation = windows.getDefaultDisplay().getRotation();
        boolean rotated = rotation != lastRotation || !bounds.equals(lastDisplay);
        boolean resized = rotated || density() != lastDensity;
        if (resized) {
            lastDisplay.set(bounds);
            lastRotation = rotation;
            lastDensity = density();
            if (draggingBubble && bubble != null) {
                draggingBubble = false;
                bubble.setPressed(false);
                bubble.setOnTouchListener(new BubbleDrag());
            }
            dismissMenu();
            if (rotated) {
                closeShelf();
                stopRegion();
                if (editor != null) closeEditor();
            } else fitShelf();
        }
        if (resized || settled) {
            for (PinWindow pin : pins) pin.fitWorkspace();
            if (textNote != null) textNote.fit();
            if (shelf != null) fitShelf();
        }
        if (bubble == null || draggingBubble || screenBlocked) return;
        Rect area = bubbleWorkspace();
        if (!resized && area.equals(lastBubbleArea)) return;
        stopBubbleAnimation();
        restoreBubblePosition(area);
        scheduleBubbleDock();
    }

    @Override public void onConfigurationChanged(Configuration configuration) {
        super.onConfigurationChanged(configuration);
        // Night mode, font scale and other non-geometric changes must not stop a recording.
        refreshDisplay(false);
        if (running) scheduleDisplayCheck();
    }

    @Override public IBinder onBind(Intent intent) { return null; }

    @Override
    public void onDestroy() {
        getSystemService(DisplayManager.class).unregisterDisplayListener(displayListener);
        main.removeCallbacks(settleDisplay);
        main.removeCallbacks(lateDisplay);
        main.removeCallbacks(insetsChanged);
        running = false;Library.prefs(this).unregisterOnSharedPreferenceChangeListener(settingChange);closeShelf();stopRegion();
        if(textNote!=null){textNote.close(false);textNote=null;}
        main.removeCallbacks(resumeScreen);
        cancelPendingFrame();
        if (appOps != null) {
            appOps.stopWatchingMode(overlayObserver);
            unregisterReceiver(screen);
        }
        removeEditor();
        removeBubble();
        removeAllPins();
        releaseProjection();
        stopForeground(STOP_FOREGROUND_REMOVE);
        Shots.announce(this);
        super.onDestroy();
    }

    private final class BubbleDrag implements View.OnTouchListener {
        private final int slop = ViewConfiguration.get(overlayContext).getScaledTouchSlop();
        private int pointer = MotionEvent.INVALID_POINTER_ID;
        private float downX;
        private float downY;
        private int startX;
        private int startY;
        private boolean dragged;
        private Rect workspace;
        private Rect range;

        @Override
        public boolean onTouch(View view, MotionEvent event) {
            switch (event.getActionMasked()) {
                case MotionEvent.ACTION_DOWN:
                    stopBubbleAnimation();
                    pointer = event.getPointerId(0);
                    downX = event.getRawX();
                    downY = event.getRawY();
                    startX = bubbleArtX;
                    startY = bubbleParams.y;
                    workspace = bubbleWorkspace();
                    range = bubbleRange(workspace);
                    dragged = false;
                    draggingBubble = true;
                    main.removeCallbacks(dockBubble);
                    view.setPressed(true);
                    return true;
                case MotionEvent.ACTION_MOVE:
                    int index = event.findPointerIndex(pointer);
                    if (index >= 0) move(view, event.getRawX(index), event.getRawY(index));
                    return true;
                case MotionEvent.ACTION_POINTER_UP:
                    int departing = event.getActionIndex();
                    if (event.getPointerId(departing) == pointer) finish(view, event, departing, false);
                    return true;
                case MotionEvent.ACTION_UP:
                    if (pointer != MotionEvent.INVALID_POINTER_ID) finish(view, event, 0, true);
                    return true;
                case MotionEvent.ACTION_CANCEL:
                    pointer = MotionEvent.INVALID_POINTER_ID;
                    draggingBubble = false;
                    view.setPressed(false);
                    restoreBubblePosition();
                    scheduleBubbleDock();
                    return true;
                default:
                    return true;
            }
        }

        private void finish(View view, MotionEvent event, int index, boolean allowClick) {
            pointer = MotionEvent.INVALID_POINTER_ID;
            draggingBubble = false;
            view.setPressed(false);
            workspace = bubbleWorkspace();
            range = bubbleRange(workspace);
            move(view, event.getRawX(index), event.getRawY(index));
            if (dragged) {
                adjustedByAvoidance = false;
                positions().edit()
                        .putFloat("x", (bubbleLeft - range.left) / (float) Math.max(1, range.width()))
                        .putFloat("y", (bubbleParams.y - range.top) / (float) Math.max(1, range.height()))
                        .apply();
                if (!Library.prefs(CaptureService.this).getBoolean("tuck", true)) restoreBubblePosition();
            } else if (allowClick) {
                if(event.getEventTime()-event.getDownTime()>=ViewConfiguration.getLongPressTimeout()){
                    if(shelfEnabled())openShelf();else showBubbleMenu();
                }else view.performClick();
            } else {
                restoreBubblePosition();
            }
            scheduleBubbleDock();
            AvoidanceService.refresh();
        }

        private void move(View view, float x, float y) {
            float dx = x - downX;
            float dy = y - downY;
            if (!dragged && Math.hypot(dx, dy) < slop) return;
            if (!dragged) {
                dragged = true;
                view.setPressed(false);
                view.setAlpha(1f);
                bubbleDocked = false;
                refreshBubbleLabel();
            }
            int artX = Math.round(CropCanvas.clamp(startX + dx, range.left, range.right));
            int yPosition = Math.round(CropCanvas.clamp(startY + dy, range.top, range.bottom));
            placeBubble(artX, yPosition, workspace);
            updateBubbleImage();
            windows.updateViewLayout(view, bubbleParams);
        }
    }
}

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

    static boolean isRunning() {
        return running;
    }

    static boolean hasProjection() {
        return authorized;
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        String action = intent == null ? null : intent.getAction();
        if (STOP.equals(action) || !Settings.canDrawOverlays(this)
                || (intent == null && !CapturePermissions.allowsBackground(this))) {
            shutDown();
            return START_NOT_STICKY;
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
            toast("无法开启悬浮截图");
            shutDown();
            return START_NOT_STICKY;
        }
        if (!running) return START_NOT_STICKY;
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
        if (getSystemService(PowerManager.class).isInteractive()) checkAfterWake();
        Shots.announce(this);
    }

    private boolean canShowOnScreen() {
        return getSystemService(PowerManager.class).isInteractive()
                && !getSystemService(KeyguardManager.class).isKeyguardLocked();
    }

    private void suspendForLock() {
        main.removeCallbacks(resumeScreen);
        screenBlocked = true;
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
            toast("截图授权未能启动，请再试一次");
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
        NotificationChannel channel = new NotificationChannel(CHANNEL, "悬浮截图", NotificationManager.IMPORTANCE_LOW);
        channel.setShowBadge(false);
        manager.createNotificationChannel(channel);
        PendingIntent open = PendingIntent.getActivity(this, 1,
                new Intent(this, MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP | Intent.FLAG_ACTIVITY_CLEAR_TOP),
                PendingIntent.FLAG_IMMUTABLE);
        PendingIntent stop = PendingIntent.getService(this, 2,
                new Intent(this, CaptureService.class).setAction(STOP), PendingIntent.FLAG_IMMUTABLE);
        return new Notification.Builder(this, CHANNEL)
                .setSmallIcon(R.drawable.ic_capture)
                .setContentTitle("一帧截图已开启")
                .setContentText(projecting ? "点悬浮按钮定格截图" : "悬浮按钮就绪，截图时可授权")
                .setContentIntent(open)
                .setCategory(Notification.CATEGORY_SERVICE)
                .setOngoing(true)
                .setOnlyAlertOnce(true)
                .addAction(new Notification.Action.Builder(null, "关闭悬浮工具", stop).build())
                .build();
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

    private void showBubble() {
        if (!running || screenBlocked || bubble != null || editor != null || opening) return;
        ImageButton button = new ImageButton(overlayContext);
        button.setBackground(null);
        button.setImageResource(R.drawable.ic_floating_capture);
        button.setScaleType(ImageView.ScaleType.MATRIX);
        button.setCropToPadding(true);
        button.setPadding(0, 0, 0, 0);
        button.setFocusable(true);
        button.setOnClickListener(v -> {
            if (bubbleDocked) {
                slideBubble(false);
                scheduleBubbleDock();
                return;
            }
            if (bubbleAnimation != null && bubbleAnimation.isRunning()) bubbleAnimation.end();
            if (bubbleParams.width < bubbleSize() || bubble.getAlpha() < 1f) restoreBubblePosition();
            if (pins.isEmpty()) beginCapture();
            else showBubbleMenu();
        });
        button.setOnTouchListener(new BubbleDrag());
        bubbleDocked = false;
        bubbleParams = layout(1, 1, WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE
                | WindowManager.LayoutParams.FLAG_SPLIT_TOUCH);
        restoreBubblePosition();
        try {
            windows.addView(button, bubbleParams);
            bubble = button;
            updateBubbleImage();
            refreshBubbleLabel();
            scheduleBubbleDock();
        } catch (RuntimeException e) {
            Log.w(TAG, "Cannot show capture button", e);
            toast("无法显示悬浮按钮，请检查悬浮窗权限");
            shutDown();
        }
    }

    private void scheduleBubbleDock() {
        main.removeCallbacks(dockBubble);
        if (bubble != null && !bubbleDocked && !draggingBubble && bubbleMenu == null) {
            main.postDelayed(dockBubble, BUBBLE_IDLE_MS);
        }
    }

    private void dockBubbleIfIdle() {
        if (bubble == null || bubbleDocked || draggingBubble || bubbleMenu != null) return;
        slideBubble(true);
    }

    private void slideBubble(boolean dock) {
        stopBubbleAnimation();
        bubbleDocked = dock;
        refreshBubbleLabel();
        Rect workspace = overlayWorkspace();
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
        bubbleParams.x = left;
        bubbleParams.y = y;
        bubbleParams.width = Math.max(1, right - left);
        bubbleParams.height = size;
    }

    private void updateBubbleImage() {
        float scale = bubbleParams.height / (float) bubble.getDrawable().getIntrinsicHeight();
        bubbleMatrix.setScale(scale, scale);
        bubbleMatrix.postTranslate(bubbleArtX - bubbleParams.x, 0);
        bubble.setImageMatrix(bubbleMatrix);
    }

    private void restoreBubblePosition() {
        Rect workspace = overlayWorkspace();
        Rect range = bubbleRange(workspace);
        SharedPreferences saved = positions();
        int y = range.top + Math.round(range.height() * saved.getFloat("y", 0.54f));
        placeBubble(restingBubbleX(workspace), y, workspace);
        if (bubble != null) {
            bubble.setAlpha(bubbleDocked ? DOCKED_ALPHA : 1f);
            updateBubbleImage();
            windows.updateViewLayout(bubble, bubbleParams);
        }
    }

    private void beginCapture() {
        if (!running || screenBlocked || opening || editor != null || awaitingConsent || !canShowOnScreen()) return;
        if (frames == null) {
            requestConsent();
            return;
        }
        opening = true;
        removeBubble();
        setPinsVisible(false);
        // Let the compositor remove all of our floating windows before capturing.
        main.postDelayed(requestFrame, 70);
    }

    private void requestConsent() {
        if (!CapturePermissions.allowsBackground(this)) {
            toast("请从应用的「权限」页面授权屏幕捕获");
            return;
        }
        awaitingConsent = true;
        try {
            startActivity(new Intent(this, ProjectionConsentActivity.class)
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_EXCLUDE_FROM_RECENTS));
        } catch (RuntimeException e) {
            awaitingConsent = false;
            toast("请打开一帧截图授权屏幕捕获");
            Log.w(TAG, "Cannot open screen consent", e);
        }
    }

    private String bubbleLabel() {
        if (bubbleDocked) return "展开截图按钮";
        if (pins.isEmpty()) return "区域截图";
        int selected = selectedPinCount();
        return selected == 0 ? "截图和贴图菜单" : "截图和贴图菜单，已选 " + selected + " 张";
    }

    private void showBubbleMenu() {
        if (bubbleMenu != null) return;
        Context context = overlayContext;
        LinearLayout menu = Ui.stack(context);
        int pad = Ui.dp(context, 6);
        menu.setPadding(pad, pad, pad, pad);
        menu.setBackground(Ui.outlined(context, 0xff192922, 18, 0xff435c50));
        addMenuItem(menu, "截图", this::beginCapture);
        int selected = selectedPinCount();
        if (selected == 0) {
            TextView hint = Ui.text(context, "未选中图片", 14, 0xffff7f86);
            hint.setGravity(Gravity.CENTER_VERTICAL);
            hint.setPadding(Ui.dp(context, 16), 0, Ui.dp(context, 8), 0);
            menu.addView(hint, new LinearLayout.LayoutParams(-1, Ui.dp(context, 38)));
        } else {
            addMenuItem(menu, "取消选中贴图 (" + selected + ")", this::removeSelectedPins);
        }
        addMenuItem(menu, "一键取消", this::removeAllPins);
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
        int left = (int) CropCanvas.clamp(bubbleParams.x + bubbleParams.width / 2f - width / 2f,
                area.left, area.right - width);
        boolean above = bubbleParams.y - height - gap >= area.top;
        bubbleMenu.showAsDropDown(bubble, left - bubbleParams.x, above ? -bubbleParams.height - height - gap : gap);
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

    private void restoreFloating() {
        if (!running || screenBlocked || editor != null || opening) return;
        setPinsVisible(true);
        showBubble();
    }

    private void setPinsVisible(boolean visible) {
        for (PinWindow pin : pins) pin.setVisibility(visible ? View.VISIBLE : View.INVISIBLE);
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

    private void pin(Bitmap bitmap) {
        try {
            PinWindow pin = new PinWindow(overlayContext, bitmap, windows,
                    layout(1, 1, WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE
                            | WindowManager.LayoutParams.FLAG_SPLIT_TOUCH), this::overlayWorkspace, nextPinSlot);
            pin.setOnClickListener(view -> {
                pin.toggleSelection();
                refreshBubbleLabel();
            });
            pin.setNumber(pins.size() + 1);
            pin.setVisibility(View.INVISIBLE);
            pin.attach();
            pins.add(pin);
            nextPinSlot = (nextPinSlot + 1) % 6;
        } catch (RuntimeException | OutOfMemoryError e) {
            Log.w(TAG, "Cannot show pinned screenshot", e);
            toast("已存应用，贴到屏幕失败");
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
                    toast("暂时取不到画面，请再点一次");
                    restoreFloating();
                } else {
                    showEditor(bitmap);
                }
            });
        } catch (RuntimeException e) {
            Log.w(TAG, "Cannot request screen frame", e);
            opening = false;
            toast("暂时取不到画面，请再点一次");
            restoreFloating();
        }
    }

    private void showEditor(Bitmap frame) {
        CaptureEditor view = new CaptureEditor(overlayContext, frame, new CaptureEditor.Actions() {
            @Override public void cancel() { closeEditor(); }
            @Override public void finish(CaptureEditor.Output output) { saveSelection(output); }
        });
        try {
            windows.addView(view, layout(WindowManager.LayoutParams.MATCH_PARENT,
                    WindowManager.LayoutParams.MATCH_PARENT, WindowManager.LayoutParams.FLAG_ALT_FOCUSABLE_IM));
            editor = view;
        } catch (RuntimeException e) {
            Log.w(TAG, "Cannot show screenshot editor", e);
            frame.recycle();
            toast("无法打开截图编辑");
            restoreFloating();
        }
    }

    private void saveSelection(CaptureEditor.Output output) {
        CaptureEditor current = editor;
        if (current == null || !current.canSave()) return;
        Bitmap bitmap;
        try {
            bitmap = current.render();
        } catch (RuntimeException | OutOfMemoryError e) {
            Log.w(TAG, "Cannot render selection", e);
            toast("无法生成截图");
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
            toast("保存失败，请检查剩余空间");
            current.setBusy(false);
            return;
        }
        if (output == CaptureEditor.Output.CLIPBOARD) {
            try {
                Shots.copy(this, file);
                if (Build.VERSION.SDK_INT < 33) toast("已复制图片");
            } catch (RuntimeException e) {
                Log.w(TAG, "Cannot copy screenshot", e);
                toast("已存应用，复制失败");
            }
        } else if (output == CaptureEditor.Output.ALBUM) {
            toast(album ? "已保存到相册" : "已存应用，相册保存失败");
        } else if (preview != null) {
            pin(preview);
        } else {
            toast("已存应用，贴到屏幕失败");
        }
        closeEditor();
    }

    private void closeEditor() {
        removeEditor();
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
        windows.removeViewImmediate(bubble);
        bubble = null;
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

    @Override public void onConfigurationChanged(Configuration configuration) {
        super.onConfigurationChanged(configuration);
        dismissMenu();
        for (PinWindow pin : pins) pin.fitWorkspace();
        if (bubble == null || draggingBubble) return;
        stopBubbleAnimation();
        restoreBubblePosition();
    }

    @Override public IBinder onBind(Intent intent) { return null; }

    @Override
    public void onDestroy() {
        running = false;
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
                    workspace = overlayWorkspace();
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
            workspace = overlayWorkspace();
            range = bubbleRange(workspace);
            move(view, event.getRawX(index), event.getRawY(index));
            if (dragged) {
                positions().edit()
                        .putFloat("x", (bubbleParams.x - range.left) / (float) Math.max(1, range.width()))
                        .putFloat("y", (bubbleParams.y - range.top) / (float) Math.max(1, range.height()))
                        .apply();
            } else if (allowClick) {
                view.performClick();
            } else {
                restoreBubblePosition();
            }
            scheduleBubbleDock();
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

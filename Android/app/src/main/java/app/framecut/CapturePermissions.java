package app.framecut;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.app.NotificationManager;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.PowerManager;
import android.provider.Settings;
import android.util.Log;
import android.view.Gravity;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

final class CapturePermissions {
    private static final int OVERLAY = 301;
    private static final int NOTIFICATIONS = 302;
    private static final int BATTERY = 303;
    private static final int AVOIDANCE = 304;
    private static final int PROJECTION = 305;
    private final Activity activity;
    private final SharedPreferences preferences;
    private boolean bulk;
    private int waiting;
    private AlertDialog panel;
    private LinearLayout rows;

    CapturePermissions(Activity activity, Bundle state) {
        this.activity = activity;
        preferences = activity.getPreferences(Context.MODE_PRIVATE);
        if (state != null) {
            bulk = state.getBoolean("permission_bulk");
            waiting = state.getInt("permission_waiting");
        }
    }

    static boolean allowsBackground(Context context) {
        return context.getSystemService(PowerManager.class).isIgnoringBatteryOptimizations(context.getPackageName());
    }

    void save(Bundle state) {
        state.putBoolean("permission_bulk", bulk);
        state.putInt("permission_waiting", waiting);
    }

    void startOnFirstOpen() {
        if (preferences.getBoolean("permission_setup_seen", false) || waiting != 0) return;
        preferences.edit().putBoolean("permission_setup_seen", true).apply();
        requestAll();
    }

    void requestAll() {
        if (waiting != 0) return;
        bulk = true;
        advance(OVERLAY);
    }

    void enableCapture() {
        if (waiting != 0) return;
        if (!Settings.canDrawOverlays(activity)) {
            requestAll();
        } else if (!CaptureService.hasProjection()) {
            request(PROJECTION);
        }
    }

    private void advance(int first) {
        for (int step = first; step <= PROJECTION; step++) {
            if (!granted(step) && (step != PROJECTION || granted(OVERLAY)) && request(step)) return;
        }
        bulk = false;
        if (granted(OVERLAY) && !CaptureService.isRunning()) startFloating(null);
        refreshPanel();
    }

    private boolean granted(int step) {
        switch (step) {
            case OVERLAY: return Settings.canDrawOverlays(activity);
            case NOTIFICATIONS: return activity.getSystemService(NotificationManager.class).areNotificationsEnabled();
            case BATTERY: return allowsBackground(activity);
            case AVOIDANCE: return !AvoidanceService.enabled(activity) || AvoidanceService.granted(activity);
            case PROJECTION: return CaptureService.hasProjection();
            default: return false;
        }
    }

    private boolean request(int step) {
        waiting = step;
        try {
            switch (step) {
                case OVERLAY:
                    activity.startActivityForResult(appSetting(Settings.ACTION_MANAGE_OVERLAY_PERMISSION), step);
                    break;
                case NOTIFICATIONS:
                    askNotifications();
                    break;
                case BATTERY:
                    try {
                        activity.startActivityForResult(appSetting(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS), step);
                    } catch (RuntimeException e) {
                        activity.startActivityForResult(new Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS), step);
                    }
                    break;
                case AVOIDANCE:
                    toast(L.pick("请选择「一帧截图 · 智能避障」并在系统中确认。","Select FrameCut · Smart avoidance and confirm in Settings."));
                    activity.startActivityForResult(new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS), step);
                    break;
                case PROJECTION:
                    activity.startActivityForResult(ProjectionConsentActivity.screenRequest(activity), step);
                    break;
                default:
                    throw new IllegalArgumentException("Unknown permission step");
            }
            return true;
        } catch (RuntimeException e) {
            waiting = 0;
            Log.w("FrameCut", "Cannot open permission screen", e);
            toast(L.pick("无法打开该权限的系统页面","Could not open system permissions"));
            return false;
        }
    }

    private void askNotifications() {
        boolean tried = preferences.getBoolean("notification_asked", false);
        if (Build.VERSION.SDK_INT >= 33
                && activity.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
                && (!tried || activity.shouldShowRequestPermissionRationale(Manifest.permission.POST_NOTIFICATIONS))) {
            preferences.edit().putBoolean("notification_asked", true).apply();
            activity.requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, NOTIFICATIONS);
        } else {
            activity.startActivityForResult(notificationSettings(), NOTIFICATIONS);
        }
    }

    void onActivityResult(int request, int result, Intent data) {
        if (request != waiting || request < OVERLAY || request > PROJECTION) return;
        waiting = 0;
        if (request == PROJECTION && granted(OVERLAY)) {
            startFloating(result == Activity.RESULT_OK ? data : null);
            bulk = false;
        }
        if (bulk) advance(request + 1);
        refreshPanel();
    }

    void onRequestPermissionsResult(int request) {
        if (request == NOTIFICATIONS) onActivityResult(request, Activity.RESULT_OK, null);
    }

    private void startFloating(Intent consent) {
        try {
            activity.startForegroundService(new Intent(activity, CaptureService.class).putExtra(CaptureService.CONSENT, consent));
        } catch (RuntimeException e) {
            Log.w("FrameCut", "Cannot enable floating tool", e);
            toast(L.pick("无法开启悬浮工具，请重试","Could not start floating tools. Try again."));
        }
    }

    void showPanel() {
        ScrollView scroll = new ScrollView(activity);
        rows = Ui.stack(activity);
        int padding = Ui.dp(activity, 20);
        rows.setPadding(padding, Ui.dp(activity, 5), padding, Ui.dp(activity, 12));
        scroll.addView(rows);
        panel = new AlertDialog.Builder(activity).setTitle(L.pick("权限与后台","Permissions and background"))
                .setView(scroll).setNegativeButton(L.pick("关闭","Close"), null)
                .setPositiveButton(L.pick("一键申请","Grant permissions"), (dialog, which) -> requestAll()).create();
        panel.show();
        refreshPanel();
    }

    void refreshPanel() {
        if (panel == null || !panel.isShowing()) return;
        rows.removeAllViews();
        addRow(L.pick("悬浮窗","Overlay"), granted(OVERLAY) ? L.pick("已允许","Allowed") : L.pick("未允许","Not allowed"), L.pick("管理","Manage"),
                () -> openSetting(appSetting(Settings.ACTION_MANAGE_OVERLAY_PERMISSION)));
        addRow(L.pick("屏幕捕获","Screen capture"), granted(PROJECTION) ? L.pick("本次已授权","Authorized this session") : L.pick("未授权","Not authorized"), granted(PROJECTION) ? L.pick("结束授权","End session") : L.pick("授权","Allow"),
                this::manageProjection);
        addRow(L.pick("通知","Notifications"), granted(NOTIFICATIONS) ? L.pick("已允许","Allowed") : L.pick("未允许","Not allowed"), L.pick("管理","Manage"),
                () -> openSetting(notificationSettings()));
        addRow(L.pick("后台驻留","Run in background"), granted(BATTERY) ? L.pick("已允许 · 锁屏待机","Allowed · paused on lock") : L.pick("未允许 · 离开应用即停止","Not allowed · stops outside the app"), L.pick("管理","Manage"),
                () -> {
                    if (granted(BATTERY)) openSetting(new Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS));
                    else if (waiting == 0) request(BATTERY);
                });
        android.widget.Switch avoid = new android.widget.Switch(activity);
        avoid.setText(L.pick("智能避障","Smart avoidance"));
        avoid.setTextColor(Ui.INK);
        avoid.setTextSize(16);
        avoid.setMinHeight(Ui.dp(activity, 46));
        avoid.setChecked(AvoidanceService.enabled(activity));
        rows.addView(avoid, new LinearLayout.LayoutParams(-1,-2));
        TextView hint = Ui.text(activity, "", 13, Ui.MUTED);
        rows.addView(hint, new LinearLayout.LayoutParams(-1,-2));
        updateAvoidanceHint(hint, avoid.isChecked());
        avoid.setOnCheckedChangeListener((view,on) -> {
            AvoidanceService.setEnabled(activity,on);
            updateAvoidanceHint(hint,on);
        });
        if ("vivo".equalsIgnoreCase(Build.MANUFACTURER) || "iqoo".equalsIgnoreCase(Build.BRAND)) {
            addRow(L.pick("OriginOS 后台设置","OriginOS background settings"), L.pick("在系统应用详情中管理","Manage in system app settings"), L.pick("打开","Open"),
                    () -> openSetting(appSetting(Settings.ACTION_APPLICATION_DETAILS_SETTINGS)));
        }
    }

    private void updateAvoidanceHint(TextView hint, boolean enabled) {
        String state = !enabled ? L.pick("已关闭，不申请无障碍权限。","Off. Accessibility will not be requested.")
                : AvoidanceService.granted(activity) ? L.pick("已授权，悬浮按钮可自动让位。","Granted. The floating button can move aside.")
                : L.pick("等待授权。点「一键申请」，在系统无障碍设置中选择「一帧截图 · 智能避障」。",
                        "Pending. Tap Grant permissions, then choose FrameCut · Smart avoidance in accessibility settings.");
        hint.setText(state+"\n"+L.pick("系统授权允许访问窗口内容。仅使用控件位置和可点击状态，不读取文字、不代替点击、不联网。关闭即停用。部分游戏或视频按钮可能无法识别。",
                "Accessibility allows window access. Only control geometry and interaction state are used. No text reading, clicks or network access. Turning this off stops the service. Some game or video controls may not be detectable."));
    }

    private void manageProjection() {
        if (granted(PROJECTION)) {
            activity.startService(new Intent(activity, CaptureService.class).setAction(CaptureService.END_PROJECTION));
        } else if (!granted(OVERLAY)) {
            requestAll();
        } else if (waiting == 0) {
            request(PROJECTION);
        }
    }

    private void addRow(String title, String status, String action, Runnable clicked) {
        LinearLayout row = new LinearLayout(activity);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setPadding(0, Ui.dp(activity, 6), 0, Ui.dp(activity, 6));
        rows.addView(row, new LinearLayout.LayoutParams(-1, -2));
        LinearLayout words = Ui.stack(activity);
        row.addView(words, new LinearLayout.LayoutParams(0, -2, 1));
        words.addView(Ui.text(activity, title, 16, Ui.INK));
        TextView description = Ui.text(activity, status, 12, Ui.MUTED);
        description.setPadding(0, Ui.dp(activity, 5), 0, 0);
        words.addView(description);
        TextView button = Ui.action(activity, action, Ui.GREEN, 0xffe5ede7);
        button.setContentDescription(title + " · " + action);
        row.addView(button);
        button.setOnClickListener(v -> clicked.run());
    }

    private Intent appSetting(String action) {
        return new Intent(action, Uri.parse("package:" + activity.getPackageName()));
    }

    private Intent notificationSettings() {
        return new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS)
                .putExtra(Settings.EXTRA_APP_PACKAGE, activity.getPackageName());
    }

    private void openSetting(Intent intent) {
        try {
            activity.startActivity(intent);
        } catch (RuntimeException e) {
            toast(L.pick("请在系统应用设置中管理该权限","Manage this permission in system settings"));
        }
    }

    private void toast(String message) {
        Toast.makeText(activity, message, Toast.LENGTH_SHORT).show();
    }
}

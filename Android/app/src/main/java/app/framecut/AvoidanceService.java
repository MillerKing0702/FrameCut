package app.framecut;

import android.accessibilityservice.AccessibilityService;
import android.accessibilityservice.AccessibilityServiceInfo;
import android.app.KeyguardManager;
import android.content.Context;
import android.graphics.Rect;
import android.os.Build;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.Looper;
import android.os.PowerManager;
import android.os.SystemClock;
import android.view.accessibility.AccessibilityEvent;
import android.view.accessibility.AccessibilityManager;
import android.view.accessibility.AccessibilityNodeInfo;
import java.lang.ref.WeakReference;

/** Optional, event-driven geometry reader. No node, text, app identity or screen image is retained. */
public final class AvoidanceService extends AccessibilityService {
    private static final String KEY = "avoidButtons";
    private static final int EVENTS = AccessibilityEvent.TYPE_WINDOW_STATE_CHANGED
            | AccessibilityEvent.TYPE_WINDOW_CONTENT_CHANGED | AccessibilityEvent.TYPE_VIEW_SCROLLED
            | AccessibilityEvent.TYPE_VIEW_CLICKED;
    private static final int MAX_NODES = 128, MAX_OBSTACLES = 48;
    private static WeakReference<CaptureService> owner = new WeakReference<>(null);
    private static AvoidanceService connected;
    private final Handler main = new Handler(Looper.getMainLooper());
    private HandlerThread thread;
    private Handler worker;
    private long nextScan;
    private volatile int generation;
    private boolean listening, busy, again;

    static boolean enabled(Context c) { return Library.prefs(c).getBoolean(KEY, false); }

    static boolean granted(Context c) {
        if (connected != null) return true;
        AccessibilityManager manager = c.getSystemService(AccessibilityManager.class);
        for (AccessibilityServiceInfo info : manager.getEnabledAccessibilityServiceList(AccessibilityServiceInfo.FEEDBACK_ALL_MASK)) {
            android.content.pm.ServiceInfo service = info.getResolveInfo().serviceInfo;
            if (service.packageName.equals(c.getPackageName()) && service.name.equals(AvoidanceService.class.getName())) return true;
        }
        return false;
    }

    static void setEnabled(Context c, boolean on) {
        Library.prefs(c).edit().putBoolean(KEY, on).apply();
        if (connected != null) {
            connected.sync();
            if (!on) connected.disableSelf();
        }
        CaptureService host = owner.get();
        if (!on && host != null) host.resetAvoidance();
    }

    static void attach(CaptureService host) {
        owner = new WeakReference<>(host);
        if (connected != null) connected.sync();
    }

    static void detach(CaptureService host) {
        if (owner.get() != host) return;
        owner.clear();
        if (connected != null) connected.sync();
    }

    static void refresh() {
        if (connected != null && connected.listening) {
            connected.generation++;
            connected.schedule();
        }
    }

    @Override protected void onServiceConnected() {
        connected = this;
        if (!enabled(this)) { disableSelf(); return; }
        sync();
    }

    private void sync() {
        generation++;
        listening = owner.get() != null && enabled(this);
        main.removeCallbacks(scan);
        again = false;
        AccessibilityServiceInfo info = getServiceInfo();
        if (info != null && info.eventTypes != (listening ? EVENTS : 0)) {
            info.eventTypes = listening ? EVENTS : 0;
            setServiceInfo(info);
        }
        if (listening) schedule();
    }

    @Override public void onAccessibilityEvent(AccessibilityEvent event) {
        if (!listening || event == null) return;
        // Ignore our own layout updates. Never inspect the event's text or source.
        if (event.getPackageName() != null && getPackageName().contentEquals(event.getPackageName())) return;
        if (event.getEventType() == AccessibilityEvent.TYPE_WINDOW_STATE_CHANGED) generation++;
        schedule();
    }

    private void schedule() {
        if (busy) { again = true; return; }
        if (main.hasCallbacks(scan)) return;
        main.postAtTime(scan, Math.max(nextScan,SystemClock.uptimeMillis()+115));
    }

    private final Runnable scan = this::startScan;
    private void startScan() {
        CaptureService host = owner.get();
        if (!listening || busy || host == null || !enabled(this)
                || getSystemService(KeyguardManager.class).isKeyguardLocked()
                || !getSystemService(PowerManager.class).isInteractive()) return;
        Target target = host.avoidanceTarget();
        if (target == null) return;
        if (worker == null) {
            thread = new HandlerThread("framecut-button-bounds", android.os.Process.THREAD_PRIORITY_BACKGROUND);
            thread.start();
            worker = new Handler(thread.getLooper());
        }
        busy = true;
        nextScan = SystemClock.uptimeMillis()+500;
        final int ticket = generation;
        worker.post(() -> {
            boolean valid = false;
            try {
                AccessibilityNodeInfo root = Build.VERSION.SDK_INT >= 33 ? getRootInActiveWindow(0) : getRootInActiveWindow();
                if (root != null) {
                    target.deadline = SystemClock.uptimeMillis()+65;
                    inspect(root, target, ticket, 0);
                    valid = true;
                }
            } catch (RuntimeException ignored) { /* The active window may disappear while walking it. */ }
            final boolean apply = valid;
            main.post(() -> {
                busy = false;
                if (connected != this || !listening) return;
                if (apply && generation == ticket && host == owner.get()) host.avoidButtons(target);
                if (again) { again = false; schedule(); }
            });
        });
    }

    private void inspect(AccessibilityNodeInfo node, Target target, int ticket, int level) {
        try {
            if (generation != ticket || !target.hasBudget() || level > 20) return;
            target.visited++;
            Rect rect = target.scratch;
            node.getBoundsInScreen(rect);
            if (!rect.isEmpty() && !target.inBand(rect)) return;
            if (node.isClickable() || node.isLongClickable() || node.isCheckable() || node.isEditable()) {
                // Older frameworks can keep a stale, still-visible child after a parent invalidation.
                if (Build.VERSION.SDK_INT < 33) {
                    if (!node.refresh()) return;
                    node.getBoundsInScreen(rect);
                }
                if (node.isVisibleToUser() && node.isEnabled()) target.add(rect);
            }
            int children = node.getChildCount();
            for (int i=0; i<children && generation==ticket && target.hasBudget(); i++) {
                AccessibilityNodeInfo child = Build.VERSION.SDK_INT >= 33 ? node.getChild(i, 0) : node.getChild(i);
                if (child != null) inspect(child, target, ticket, level+1);
            }
        } finally {
            if (Build.VERSION.SDK_INT < 33) node.recycle();
        }
    }

    @Override public void onInterrupt() {
        generation++;
        main.removeCallbacks(scan);
        again = false;
    }

    @Override public void onDestroy() {
        onInterrupt();
        listening = false;
        if (thread != null) thread.quitSafely();
        if (connected == this) {
            connected = null;
            CaptureService host = owner.get();
            if (host != null) host.resetAvoidance();
        }
        super.onDestroy();
    }

    /** Solve only along the attached edge. Each obstacle forbids an interval of top coordinates. */
    static final class Target {
        final Rect icon, range, scratch = new Rect();
        final int preferred, gap;
        final int[] low = new int[MAX_OBSTACLES], high = new int[MAX_OBSTACLES];
        int count, visited;
        long deadline;
        Target(Rect icon, Rect range, int preferred, int gap) {
            this.icon = icon;
            this.range = range;
            this.preferred = preferred;
            this.gap = gap;
        }
        boolean hasBudget() {
            return count < MAX_OBSTACLES && visited < MAX_NODES && SystemClock.uptimeMillis() <= deadline;
        }
        boolean inBand(Rect r) {
            return r.left < icon.right+gap && r.right > icon.left-gap
                    && r.top < range.bottom+icon.height()+gap && r.bottom > range.top-gap;
        }
        void add(Rect r) {
            if (r.isEmpty() || !inBand(r) || count == MAX_OBSTACLES) return;
            // Whole-player touch surfaces and page containers are not individual controls.
            if (r.height() > icon.height()*3 && r.width() > icon.height()*3) return;
            low[count] = r.top - icon.height() - gap;
            high[count++] = r.bottom + gap;
        }
        int position() {
            int up = preferred, down = preferred;
            for (int pass=0; pass<count; pass++) {
                int beforeUp=up, beforeDown=down;
                for (int i=0; i<count; i++) {
                    if (up>low[i] && up<high[i]) up=low[i];
                    if (down>low[i] && down<high[i]) down=high[i];
                }
                if (up==beforeUp && down==beforeDown) break;
            }
            if (up<range.top && down>range.bottom) return icon.top;
            if (up<range.top) return down;
            if (down>range.bottom) return up;
            return preferred-up <= down-preferred ? up : down;
        }
    }
}

package app.framecut;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.graphics.Bitmap;
import android.graphics.Insets;
import android.graphics.Typeface;
import android.os.Build;
import android.os.Bundle;
import android.text.InputType;
import android.util.LruCache;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.WindowInsets;
import android.widget.BaseAdapter;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.GridView;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.io.File;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Date;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;

public final class MainActivity extends Activity {
    private static final LruCache<String, Bitmap> THUMBNAILS = new LruCache<String, Bitmap>(12 * 1024 * 1024) {
        @Override protected int sizeOf(String key, Bitmap bitmap) { return bitmap.getAllocationByteCount(); }
    };

    private final SimpleDateFormat date = new SimpleDateFormat(L.pick("MM月dd日 HH:mm","MM-dd HH:mm"), Locale.SIMPLIFIED_CHINESE);
    private final BroadcastReceiver events = new BroadcastReceiver() {
        @Override public void onReceive(Context context, Intent intent) {
            refresh();
            permissions.refreshPanel();
        }
    };
    private ShotAdapter adapter;
    private HistoryGrid historyGrid;
    private final Set<String> selectedShots = new HashSet<>();
    private Set<String> selectionBeforeDrag;
    private LinearLayout selectionBar;
    private TextView selectionCount;
    private HistoryViewer historyViewer;
    private String restoredImage;
    private TextView count;
    private TextView status;
    private TextView instructions;
    private LinearLayout captureControl;
    private TextView captureAction;
    private CapturePermissions permissions;

    @Override
    public void onCreate(Bundle state) {
        super.onCreate(state);
        permissions = new CapturePermissions(this, state);
        if (state != null) {
            ArrayList<String> names = state.getStringArrayList("selected_history");
            if (names != null) {
                for (String name : names) {
                    if (name != null && Shots.isShotName(name)) selectedShots.add(name);
                }
            }
            restoredImage = state.getString("viewing_history");
        }
        showRequestedHistory(getIntent());homeEnglish=L.english;
        setContentView(buildHome());
    }

    private View buildHome() {
        LinearLayout root = Ui.stack(this);
        root.setBackgroundColor(Ui.PAPER);
        if (Build.VERSION.SDK_INT >= 30) {
            getWindow().setDecorFitsSystemWindows(false);
            root.setOnApplyWindowInsetsListener((view, windowInsets) -> {
                Insets insets = windowInsets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
                view.setPadding(insets.left, insets.top, insets.right, insets.bottom);
                return windowInsets;
            });
        }

        LinearLayout header = new LinearLayout(this);
        header.setGravity(Gravity.CENTER_VERTICAL);
        header.setPadding(dp(20), dp(15), dp(20), dp(15));
        root.addView(header, new LinearLayout.LayoutParams(-1, -2));
        ImageView mark = new ImageView(this);
        mark.setImageResource(R.drawable.ic_floating_capture);
        LinearLayout.LayoutParams markLayout = new LinearLayout.LayoutParams(dp(40), dp(40));
        markLayout.setMarginEnd(dp(10));
        header.addView(mark, markLayout);
        TextView title = bold(L.pick("一帧截图","FrameCut"), 25, Ui.INK);
        header.addView(title, new LinearLayout.LayoutParams(0, -2, 1));
        View settings = Ui.iconButton(this, Ui.Symbol.SETTINGS, L.pick("设置","Settings"), Ui.GREEN, 0xffe5ede7);
        header.addView(settings, new LinearLayout.LayoutParams(dp(48), dp(48)));
        settings.setOnClickListener(v -> new AlertDialog.Builder(this).setTitle(L.pick("设置","Settings")).setItems(new String[]{L.pick("权限与后台","Permissions and background"),L.pick("中转站、画笔和录制设置","Shelf, brush and recording")},(dialog,index)->{
            if(index==0)permissions.showPanel();else startActivity(new Intent(this,MobileSettings.class));
        }).show());

        captureControl = new LinearLayout(this);
        captureControl.setGravity(Gravity.CENTER_VERTICAL);
        captureControl.setMinimumHeight(dp(64));
        captureControl.setPadding(dp(14), dp(9), dp(12), dp(9));
        captureControl.setBackground(Ui.ripple(this, Ui.GREEN, 16));
        captureControl.setFocusable(true);
        captureControl.setOnClickListener(v -> toggleCapture());
        LinearLayout.LayoutParams cardLayout = new LinearLayout.LayoutParams(-1, -2);
        cardLayout.setMargins(dp(20), 0, dp(20), 0);
        root.addView(captureControl, cardLayout);
        LinearLayout captureText = Ui.stack(this);
        captureText.setPadding(0, 0, dp(9), 0);
        captureControl.addView(captureText, new LinearLayout.LayoutParams(0, -2, 1));
        status = bold(L.pick("悬浮截图","Floating capture"), 16, Ui.WHITE);
        captureText.addView(status);
        instructions = Ui.text(this, "", 12, 0xffdcf3e6);
        instructions.setLineSpacing(dp(2), 1);
        addWithTopMargin(captureText, instructions, -1, -2, 4);
        captureAction = bold(L.pick("开启","Enable"), 13, Ui.INK);
        captureAction.setGravity(Gravity.CENTER);
        captureAction.setPadding(dp(10), 0, dp(10), 0);
        captureAction.setMinHeight(dp(32));
        captureAction.setBackground(Ui.round(this, Ui.MINT, 11));
        captureAction.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        captureControl.addView(captureAction, new LinearLayout.LayoutParams(-2, -2));

        LinearLayout libraryNav=new LinearLayout(this);libraryNav.setPadding(dp(16),dp(8),dp(16),0);root.addView(libraryNav);
        for(String name:new String[]{L.pick("收藏夹","Favorites"),L.pick("相册","Albums"),L.pick("录制","Record")}){
            TextView b=Ui.action(this,name,Ui.GREEN,0xffe2efe6);libraryNav.addView(b,new LinearLayout.LayoutParams(0,dp(42),1));
            b.setOnClickListener(v->{if(name.equals(L.pick("录制","Record"))){
                if(CaptureService.isRecording()){
                    new AlertDialog.Builder(this).setItems(new String[]{L.pick("找回录制边框","Reveal recording grip"),L.pick("停止录制","Stop recording")},
                        (d,n)->{if(n==0)CaptureService.adjustFromActivity(this);else CaptureService.stopFromActivity(this);}).show();return;
                }
                new AlertDialog.Builder(this).setTitle(L.pick("框选区域后开始","Select an area to start")).setItems(new String[]{L.pick("区域录屏","Record video"),L.pick("制作 GIF","Record GIF")},(d,n)->{
                    if(!CaptureService.isRunning()){pendingTool=n==0?"video":"gif";permissions.enableCapture();}
                    else CaptureService.tool(this,n==0?"video":"gif");
                }).show();
            }else startActivity(new Intent(this,LibraryActivity.class).putExtra("page",name.equals(L.pick("相册","Albums"))?"album":"favorites"));});
        }
        pendingRecordings = Ui.action(this, "", Ui.GREEN, 0xffe2efe6);
        pendingRecordings.setOnClickListener(v -> PendingRecordings.show(this));
        pendingRecordings.setVisibility(View.GONE);
        LinearLayout.LayoutParams pendingLayout = new LinearLayout.LayoutParams(-1, -2);
        pendingLayout.setMargins(dp(20),0,dp(20),dp(4));
        root.addView(pendingRecordings, pendingLayout);

        LinearLayout historyHeader = new LinearLayout(this);
        historyHeader.setGravity(Gravity.CENTER_VERTICAL);
        historyHeader.setPadding(dp(20), dp(18), dp(20), dp(12));
        root.addView(historyHeader, new LinearLayout.LayoutParams(-1, -2));
        TextView history = bold(L.pick("截图历史","Capture history"), 20, Ui.INK);
        historyHeader.addView(history, new LinearLayout.LayoutParams(0, -2, 1));
        count = Ui.text(this, "", 13, Ui.MUTED);
        historyHeader.addView(count);

        FrameLayout body = new FrameLayout(this);
        root.addView(body, new LinearLayout.LayoutParams(-1, 0, 1));
        historyGrid = new HistoryGrid(this, new HistoryGrid.RangeSelection() {
            @Override public boolean isActive() { return !selectedShots.isEmpty(); }

            @Override public void begin() {
                selectionBeforeDrag = new HashSet<>(selectedShots);
            }

            @Override public void include(int anchor, int endpoint) {
                selectHistoryRange(anchor, endpoint);
            }

            @Override public void end() {
                selectionBeforeDrag = null;
            }
        });
        historyGrid.setColumnWidth(dp(155));
        historyGrid.setNumColumns(GridView.AUTO_FIT);
        historyGrid.setStretchMode(GridView.STRETCH_COLUMN_WIDTH);
        historyGrid.setHorizontalSpacing(dp(10));
        historyGrid.setVerticalSpacing(dp(10));
        historyGrid.setPadding(dp(20), 0, dp(20), dp(16));
        historyGrid.setClipToPadding(false);
        body.addView(historyGrid, new FrameLayout.LayoutParams(-1, -1));

        LinearLayout empty = Ui.stack(this);
        empty.setGravity(Gravity.CENTER);
        empty.setPadding(dp(12), dp(20), dp(12), dp(20));
        empty.setBackground(Ui.outlined(this, 0xffeef3ee, 20, Ui.LINE));
        FrameLayout.LayoutParams emptyLayout = new FrameLayout.LayoutParams(-1, -2);
        emptyLayout.setMargins(dp(20), 0, dp(20), 0);
        body.addView(empty, emptyLayout);
        ImageView image = new ImageView(this);
        image.setImageDrawable(Ui.icon(this, Ui.Symbol.HISTORY, Ui.GREEN));
        image.setBackground(Ui.round(this, 0xffe0eee4, 16));
        image.setScaleType(ImageView.ScaleType.CENTER);
        empty.addView(image, new LinearLayout.LayoutParams(dp(48), dp(48)));
        addWithTopMargin(empty, bold(L.pick("还没有截图","No captures yet"), 16, Ui.INK), -2, -2, 10);
        addWithTopMargin(empty, Ui.text(this, L.pick("保存、复制或贴图后的截图会显示在这里","Saved, copied and pinned captures appear here"), 13, Ui.MUTED), -2, -2, 5);

        adapter = new ShotAdapter();
        historyGrid.setEmptyView(empty);
        historyGrid.setAdapter(adapter);
        historyGrid.setOnItemClickListener((parent, view, position, id) -> {
            if (selectedShots.isEmpty()) openHistoryViewer(position);
            else toggleHistorySelection(adapter.getItem(position));
        });
        historyGrid.setOnItemLongClickListener((parent, view, position, id) -> {
            toggleHistorySelection(adapter.getItem(position));
            return true;
        });
        addSelectionBar(root);
        return root;
    }

    private void addSelectionBar(LinearLayout root) {
        selectionBar = new LinearLayout(this);
        selectionBar.setGravity(Gravity.CENTER_VERTICAL);
        selectionBar.setPadding(dp(6), dp(5), dp(6), dp(5));
        selectionBar.setBackground(Ui.outlined(this, Ui.WHITE, 18, Ui.LINE));
        LinearLayout.LayoutParams layout = new LinearLayout.LayoutParams(-1, -2);
        layout.setMargins(dp(20), 0, dp(20), dp(12));
        root.addView(selectionBar, layout);
        TextView deleteAction = Ui.action(this, L.pick("删除","Delete"), 0xff9a262b, 0xffffecec);
        deleteAction.setOnClickListener(v -> confirmDeleteSelection());
        selectionBar.addView(deleteAction, new LinearLayout.LayoutParams(-2, -2));
        selectionCount = bold("", 14, Ui.INK);
        selectionCount.setGravity(Gravity.CENTER);
        selectionBar.addView(selectionCount, new LinearLayout.LayoutParams(0, -2, 1));
        TextView shareAction = Ui.action(this, L.pick("分享","Share"), Ui.INK, Ui.MINT);
        TextView favorite=Ui.action(this,L.pick("收藏","Favorite"),Ui.GREEN,Ui.WHITE);selectionBar.addView(favorite);
        favorite.setOnClickListener(v->{for(File f:selectionFiles())Library.change(this,Library.history(this,f),true);toast(L.pick("已收藏","Favorited"));});
        shareAction.setOnClickListener(v -> shareSelection());
        selectionBar.addView(shareAction, new LinearLayout.LayoutParams(-2, -2));
        refreshSelectionBar();
    }

    private int dp(float value) {
        return Ui.dp(this, value);
    }

    private TextView bold(String value, int size, int color) {
        TextView view = Ui.text(this, value, size, color);
        view.setTypeface(Typeface.DEFAULT_BOLD);
        return view;
    }

    private void addWithTopMargin(LinearLayout parent, View child, int width, int height, int margin) {
        LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(width, height);
        params.topMargin = dp(margin);
        parent.addView(child, params);
    }

    @Override
    protected void onStart() {
        super.onStart();
        IntentFilter filter = new IntentFilter(Shots.CHANGED);
        if (Build.VERSION.SDK_INT >= 33) registerReceiver(events, filter, Context.RECEIVER_NOT_EXPORTED);
        else registerReceiver(events, filter);
        refresh();
    }

    @Override protected void onResume() {
        super.onResume();
        if(homeEnglish!=L.english){recreate();return;}
        if (CaptureService.isRunning()) {
            startService(new Intent(this, CaptureService.class).setAction(CaptureService.RESTORE_FLOATING));
        }
        refresh();
        permissions.refreshPanel();
    }

    @Override protected void onPostResume() {
        super.onPostResume();
        permissions.startOnFirstOpen();
        if (restoredImage != null) {
            for (int i = 0; i < adapter.getCount(); i++) {
                if (restoredImage.equals(adapter.getItem(i).getName())) {
                    openHistoryViewer(i);
                    break;
                }
            }
            restoredImage = null;
        }
    }

    @Override protected void onStop() {
        unregisterReceiver(events);
        historyGrid.cancelDrag();

        super.onStop();
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        permissions.save(state);
        state.putStringArrayList("selected_history", new ArrayList<>(selectedShots));
        if (historyViewer != null && historyViewer.isShowing()) {
            state.putString("viewing_history", historyViewer.currentName());
        }
    }

    @Override protected void onDestroy() {
        if (historyViewer != null) historyViewer.dismiss();
        super.onDestroy();
    }

    @Override public void onBackPressed() {
        if (selectedShots.isEmpty()) {
            super.onBackPressed();
        } else {
            historyGrid.cancelDrag();
            selectedShots.clear();
            updateSelection();
        }
    }

    static final String HISTORY_FILE="history_file";
    private void showRequestedHistory(Intent intent){
        String name=intent.getStringExtra(HISTORY_FILE);if(name!=null&&Shots.isShotName(name)){
            restoredImage=name;intent.removeExtra(HISTORY_FILE);
        }
    }
    @Override protected void onNewIntent(Intent intent){super.onNewIntent(intent);setIntent(intent);showRequestedHistory(intent);}
    private boolean homeEnglish;
    private TextView pendingRecordings;
    private String pendingTool;
    private void refresh() {
        boolean running = CaptureService.isRunning();
        if(running && pendingTool!=null){String action=pendingTool;pendingTool=null;CaptureService.tool(this,action);}
        status.setText(running ? L.pick("悬浮截图已开启","Floating capture enabled") : L.pick("悬浮截图","Floating capture"));
        if (running) {
            instructions.setText(CapturePermissions.allowsBackground(this)
                    ? L.pick("切到目标页面，点悬浮按钮","Open your target app and tap the edge icon") : L.pick("应用内可用 · 允许后台后可跨应用","In-app only. Allow background operation for other apps."));
        } else {
            instructions.setText(L.pick("开启后可定格画面并框选","Enable to freeze and select a screen area"));
        }
        captureAction.setText(running ? L.pick("停止","Stop") : L.pick("开启","Enable"));
        captureControl.setContentDescription(running ? L.pick("停止悬浮截图","Stop floating tools") : L.pick("开启悬浮截图","Enable floating capture"));
        if(CaptureService.isRecording()){
            status.setText(L.pick("正在录制","Recording"));captureAction.setText(L.pick("停止录制","Stop recording"));
            captureControl.setContentDescription(L.pick("停止录制","Stop recording"));
        }
        int waiting = PendingRecordings.list(this).length;
        pendingRecordings.setVisibility(waiting > 0 ? View.VISIBLE : View.GONE);
        if (waiting > 0) pendingRecordings.setText(L.pick("待保存 · ","Pending · ") + waiting + L.pick(" 份录制，点击重试"," recordings — tap to retry"));
        File[] files = Shots.list(this);
        adapter.replace(files);
        count.setText(files.length + " / " + Shots.limit(this));
        refreshSelectionBar();
    }

    private void toggleCapture() {
        if(CaptureService.isRecording()){CaptureService.stopFromActivity(this);return;}
        if (CaptureService.isRunning()) {
            stopService(new Intent(this, CaptureService.class));
            return;
        }
        permissions.enableCapture();
    }

    @Override public void onRequestPermissionsResult(int request, String[] permissions, int[] grants) {
        super.onRequestPermissionsResult(request, permissions, grants);
        this.permissions.onRequestPermissionsResult(request);
    }

    @Override
    protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        permissions.onActivityResult(request, result, data);
    }

    private void openHistoryViewer(int position) {
        historyViewer = new HistoryViewer(this, adapter.files, position);
        historyViewer.setOnDismissListener(dialog -> historyViewer = null);
        historyViewer.show();
    }

    private void toggleHistorySelection(File file) {
        String name = file.getName();
        if (!selectedShots.add(name)) selectedShots.remove(name);
        updateSelection();
    }

    private void selectHistoryRange(int anchor, int endpoint) {
        int first = Math.max(0, Math.min(anchor, endpoint));
        int last = Math.min(adapter.getCount() - 1, Math.max(anchor, endpoint));
        selectedShots.clear();
        selectedShots.addAll(selectionBeforeDrag);
        for (int position = first; position <= last; position++) {
            selectedShots.add(adapter.getItem(position).getName());
        }
        updateSelection();
    }

    private void updateSelection() {
        int first = historyGrid.getFirstVisiblePosition();
        for (int child = 0; child < historyGrid.getChildCount(); child++) {
            int position = first + child;
            if (position >= adapter.getCount()) break;
            Tile tile = (Tile) historyGrid.getChildAt(child);
            tile.showChoice(selectedShots.contains(adapter.getItem(position).getName()));
        }
        refreshSelectionBar();
    }

    private void refreshSelectionBar() {
        selectionBar.setVisibility(selectedShots.isEmpty() ? View.GONE : View.VISIBLE);
        selectionCount.setText(L.pick("已选 ","Selected: ") + selectedShots.size() + L.pick(" 张"," images"));
    }

    private List<File> selectionFiles() {
        List<File> files = new ArrayList<>(selectedShots.size());
        for (File file : adapter.files) {
            if (selectedShots.contains(file.getName()) && file.isFile()) files.add(file);
        }
        if (files.isEmpty()) refresh();
        return files;
    }

    private void confirmDeleteSelection() {
        List<File> files = selectionFiles();
        if (files.isEmpty()) return;
        Context context = getApplicationContext();
        new AlertDialog.Builder(this).setTitle(L.pick("删除选中的 ","Delete ") + files.size() + L.pick(" 张历史截图？"," history images?"))
                .setNegativeButton(L.pick("取消","Cancel"), null)
                .setPositiveButton(L.pick("删除","Delete"), (dialog, which) -> Shots.IO.execute(() -> {
                    int failures = 0;
                    for (File file : files) {
                        if (!Shots.delete(context, file) && file.isFile()) failures++;
                    }
                    Shots.announce(context);
                    if (failures > 0) runOnUiThread(() -> toast(L.pick("部分截图删除失败","Some screenshots could not be deleted")));
                })).show();
    }

    private void shareSelection() {
        List<File> files = selectionFiles();
        if (files.isEmpty()) return;
        try {
            startActivity(Shots.share(this, files));
        } catch (RuntimeException e) {
            toast(L.pick("无法打开系统分享面板","Could not open system sharing"));
        }
    }

    private void toast(String message) {
        Toast.makeText(this, message, Toast.LENGTH_SHORT).show();
    }

    private final class ShotAdapter extends BaseAdapter {
        private File[] files = new File[0];

        void replace(File[] files) {
            if (Arrays.equals(this.files, files)) return;
            historyGrid.cancelDrag();
            if (!selectedShots.isEmpty()) {
                Set<String> available = new HashSet<>(files.length);
                for (File file : files) available.add(file.getName());
                selectedShots.retainAll(available);
            }
            this.files = files;
            notifyDataSetChanged();
        }

        @Override public int getCount() { return files.length; }
        @Override public File getItem(int position) { return files[position]; }
        @Override public long getItemId(int position) { return position; }

        @Override public View getView(int position, View reused, ViewGroup parent) {
            Tile tile = reused instanceof Tile ? (Tile) reused : new Tile();
            File file = getItem(position);
            String label = date.format(new Date(Shots.time(file)));
            String key = file.getName();
            tile.label.setText(label);
            tile.showChoice(selectedShots.contains(key));
            tile.image.setTag(key);
            Bitmap cached = THUMBNAILS.get(key);
            tile.image.setImageBitmap(cached);
            if (cached == null) {
                int width = dp(170);
                int height = dp(134);
                Shots.IMAGE_READS.execute(() -> {
                    Bitmap bitmap = THUMBNAILS.get(key);
                    if (bitmap == null) {
                        bitmap = Shots.decode(file, width, height);
                        if (bitmap != null) THUMBNAILS.put(key, bitmap);
                    }
                    Bitmap result = bitmap;
                    runOnUiThread(() -> {
                        if (key.equals(tile.image.getTag())) tile.image.setImageBitmap(result);
                    });
                });
            }
            return tile;
        }
    }

    private final class Tile extends LinearLayout {
        final ImageView image;
        final ImageView check;
        final TextView label;

        Tile() {
            super(MainActivity.this);
            setOrientation(VERTICAL);
            setBackground(Ui.outlined(MainActivity.this, Ui.WHITE, 14, Ui.LINE));
            setClipToOutline(true);
            image = new ImageView(MainActivity.this);
            image.setScaleType(ImageView.ScaleType.CENTER_CROP);
            image.setBackgroundColor(0xffe3ebe5);
            FrameLayout thumbnail = new FrameLayout(MainActivity.this);
            thumbnail.addView(image, new FrameLayout.LayoutParams(-1, -1));
            check = new ImageView(MainActivity.this);
            check.setImageDrawable(Ui.icon(MainActivity.this, Ui.Symbol.CHECK, Ui.WHITE, 16));
            check.setScaleType(ImageView.ScaleType.CENTER);
            check.setBackground(Ui.outlined(MainActivity.this, Ui.GREEN, 16, Ui.WHITE));
            check.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
            FrameLayout.LayoutParams checkLayout = new FrameLayout.LayoutParams(dp(28), dp(28), Gravity.TOP | Gravity.RIGHT);
            checkLayout.topMargin = dp(7);
            checkLayout.rightMargin = dp(7);
            thumbnail.addView(check, checkLayout);
            addView(thumbnail, new LayoutParams(-1, dp(134)));
            label = Ui.text(MainActivity.this, "", 12, Ui.MUTED);
            label.setPadding(dp(10), dp(9), dp(10), dp(9));
            addView(label, new LayoutParams(-1, -2));
        }

        void showChoice(boolean chosen) {
            check.setVisibility(chosen ? View.VISIBLE : View.GONE);
            setSelected(chosen);
            setContentDescription(label.getText() + (chosen ? L.pick("截图，已选中"," screenshot, selected") : L.pick("截图，点按查看，长按选择"," screenshot, tap to view or hold to select")));
        }
    }
}

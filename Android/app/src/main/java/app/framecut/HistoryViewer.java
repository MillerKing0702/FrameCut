package app.framecut;

import android.app.Dialog;
import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.graphics.Insets;
import android.graphics.drawable.ColorDrawable;
import android.os.Build;
import android.os.Bundle;
import android.view.Gravity;
import android.view.View;
import android.view.Window;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.view.WindowManager;
import android.widget.FrameLayout;
import android.widget.ImageButton;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.io.File;
import java.util.concurrent.Future;

final class HistoryViewer extends Dialog {
    private final File[] files;
    private int index;
    private int request;
    private Future<?> imageLoad;
    private ImageView image;
    private ImageButton previous;
    private ImageButton next;
    private TextView page;
    private TextView message;

    HistoryViewer(Context context, File[] files, int index) {
        super(context, android.R.style.Theme_Material_NoActionBar_Fullscreen);
        this.files = files;
        this.index = index;
    }

    String currentName() {
        return files[index].getName();
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        Context context = getContext();
        Window window = getWindow();
        window.setBackgroundDrawable(new ColorDrawable(Color.BLACK));
        window.setStatusBarColor(Color.BLACK);
        window.setNavigationBarColor(Color.BLACK);
        WindowManager.LayoutParams attributes = window.getAttributes();
        attributes.layoutInDisplayCutoutMode = Build.VERSION.SDK_INT >= 30
                ? WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS
                : WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES;
        window.setAttributes(attributes);

        FrameLayout screen = new FrameLayout(context);
        screen.setBackgroundColor(Color.BLACK);
        image = new ImageView(context);
        image.setScaleType(ImageView.ScaleType.FIT_CENTER);
        image.setContentDescription(L.pick("全屏截图","Screenshot preview"));
        screen.addView(image, new FrameLayout.LayoutParams(-1, -1));

        message = Ui.text(context, "", 15, Ui.WHITE);
        message.setGravity(Gravity.CENTER);
        screen.addView(message, new FrameLayout.LayoutParams(-1, -2, Gravity.CENTER));

        int buttonSize = Ui.dp(context, 48);
        int margin = Ui.dp(context, 12);
        ImageButton close = Ui.iconButton(context, Ui.Symbol.CLOSE, L.pick("关闭大图","Close preview"), Ui.WHITE, 0xb5222529);
        FrameLayout.LayoutParams closeLayout = new FrameLayout.LayoutParams(buttonSize, buttonSize, Gravity.TOP | Gravity.LEFT);
        closeLayout.leftMargin = margin;
        closeLayout.topMargin = margin;
        screen.addView(close, closeLayout);
        close.setOnClickListener(v -> dismiss());

        LinearLayout controls = new LinearLayout(context);
        controls.setGravity(Gravity.CENTER);
        controls.setPadding(Ui.dp(context, 5), Ui.dp(context, 4), Ui.dp(context, 5), Ui.dp(context, 4));
        controls.setBackground(Ui.outlined(context, 0xd1222529, 20, 0x60ffffff));
        previous = Ui.iconButton(context, Ui.Symbol.LEFT, L.pick("上一张","Previous"), Ui.WHITE, 0xff343b44);
        next = Ui.iconButton(context, Ui.Symbol.RIGHT, L.pick("下一张","Next"), Ui.WHITE, 0xff343b44);
        controls.addView(previous, new LinearLayout.LayoutParams(buttonSize, buttonSize));
        page = Ui.text(context, "", 14, Ui.WHITE);
        page.setGravity(Gravity.CENTER);
        page.setPadding(Ui.dp(context, 8), 0, Ui.dp(context, 8), 0);
        page.setMinWidth(Ui.dp(context, 72));
        controls.addView(page, new LinearLayout.LayoutParams(-2, buttonSize));
        controls.addView(next, new LinearLayout.LayoutParams(buttonSize, buttonSize));
        previous.setOnClickListener(v -> {
            if (index > 0) {
                index--;
                showImage();
            }
        });
        next.setOnClickListener(v -> {
            if (index + 1 < files.length) {
                index++;
                showImage();
            }
        });
        FrameLayout.LayoutParams controlLayout = new FrameLayout.LayoutParams(-2, -2, Gravity.BOTTOM | Gravity.CENTER_HORIZONTAL);
        controlLayout.bottomMargin = margin;
        TextView star=Ui.action(context,L.pick("收藏","Favorite"),Ui.MINT,0xff33493c);controls.addView(star);
        star.setOnClickListener(v->{Library.change(context,Library.history(context,files[index]),true);Library.toast(context,L.pick("已收藏","Favorited"));});
        TextView pin=Ui.action(context,L.pick("贴屏","Pin"),Ui.WHITE,0xff33493c);controls.addView(pin);
        pin.setOnClickListener(v->{CaptureService.pinItem(context,Library.history(context,files[index]));dismiss();});
        screen.addView(controls, controlLayout);

        if (Build.VERSION.SDK_INT >= 30) {
            window.setDecorFitsSystemWindows(false);
            screen.setOnApplyWindowInsetsListener((view, insets) -> {
                Insets safe = insets.getInsetsIgnoringVisibility(WindowInsets.Type.systemBars()
                        | WindowInsets.Type.displayCutout());
                closeLayout.leftMargin = margin + safe.left;
                closeLayout.topMargin = margin + safe.top;
                controlLayout.bottomMargin = margin + safe.bottom;
                close.setLayoutParams(closeLayout);
                controls.setLayoutParams(controlLayout);
                return insets;
            });
        }
        setContentView(screen);
    }

    @Override protected void onStart() {
        super.onStart();
        getWindow().setLayout(-1, -1);
        enterFullscreen();
        showImage();
    }

    @Override public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);
        if (focused) enterFullscreen();
    }

    private void enterFullscreen() {
        Window window = getWindow();
        if (Build.VERSION.SDK_INT >= 30) {
            WindowInsetsController bars = window.getInsetsController();
            if (bars != null) {
                bars.setSystemBarsBehavior(WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE);
                bars.hide(WindowInsets.Type.systemBars());
            }
        } else {
            window.getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_LAYOUT_STABLE
                    | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION
                    | View.SYSTEM_UI_FLAG_FULLSCREEN | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION
                    | View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY);
        }
    }

    private void showImage() {
        updateButton(previous, index > 0);
        updateButton(next, index + 1 < files.length);
        page.setText((index + 1) + " / " + files.length);
        if (imageLoad != null) imageLoad.cancel(false);
        image.setImageDrawable(null);
        message.setText("");
        File file = files[index];
        int wanted = ++request;
        int width = getContext().getResources().getDisplayMetrics().widthPixels;
        int height = getContext().getResources().getDisplayMetrics().heightPixels;
        imageLoad = Shots.IMAGE_READS.submit(() -> {
            Bitmap bitmap = Shots.decode(file, width, height);
            image.post(() -> {
                if (!isShowing() || wanted != request) return;
                if (bitmap == null) message.setText(L.pick("这张截图已被清理","This screenshot is no longer available"));
                else image.setImageBitmap(bitmap);
            });
        });
    }

    private void updateButton(ImageButton button, boolean enabled) {
        button.setEnabled(enabled);
        button.setAlpha(enabled ? 1f : 0.35f);
    }

    @Override protected void onStop() {
        request++;
        if (imageLoad != null) imageLoad.cancel(false);
        image.setImageDrawable(null);
        super.onStop();
    }
}

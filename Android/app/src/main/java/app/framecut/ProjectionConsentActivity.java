package app.framecut;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.media.projection.MediaProjectionConfig;
import android.media.projection.MediaProjectionManager;
import android.os.Build;
import android.os.Bundle;
import android.widget.Toast;

/** A short-lived activity that returns to the screen the user was viewing. */
public final class ProjectionConsentActivity extends Activity {
    private static final int SCREEN_REQUEST = 1;

    static Intent screenRequest(Context context) {
        MediaProjectionManager manager = context.getSystemService(MediaProjectionManager.class);
        return Build.VERSION.SDK_INT >= 34
                ? manager.createScreenCaptureIntent(MediaProjectionConfig.createConfigForDefaultDisplay())
                : manager.createScreenCaptureIntent();
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        if (state != null) return;
        try {
            startActivityForResult(screenRequest(this), SCREEN_REQUEST);
        } catch (RuntimeException e) {
            Toast.makeText(this, L.pick("请打开一帧截图重新授权","Open FrameCut to authorize again"), Toast.LENGTH_SHORT).show();
            deliver(null);
            finish();
        }
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (request != SCREEN_REQUEST) return;
        deliver(result == RESULT_OK ? data : null);
        finish();
    }

    private void deliver(Intent consent) {
        if (!CaptureService.isRunning()) return;
        Intent command = new Intent(this, CaptureService.class)
                .setAction(CaptureService.RETURN_FROM_CONSENT)
                .putExtra(CaptureService.CONSENT, consent);
        startService(command);
    }
}

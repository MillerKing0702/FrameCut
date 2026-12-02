package app.framecut;

import android.app.Activity;
import android.graphics.Insets;
import android.os.Build;
import android.os.Bundle;
import android.view.WindowInsets;

/** In-app writing remains available when the user has not enabled the overlay permission. */
public final class TextComposerActivity extends Activity {
    @Override public void onBackPressed() {
        android.view.View view=getCurrentFocus();
        if(view!=null)getSystemService(android.view.inputmethod.InputMethodManager.class)
                .hideSoftInputFromWindow(view.getWindowToken(),0);
    }
    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        TextNoteView page = new TextNoteView(this,this::finish);
        page.compact(getResources().getConfiguration().orientation==android.content.res.Configuration.ORIENTATION_LANDSCAPE);
        if (Build.VERSION.SDK_INT >= 30) {
            int pad=page.getPaddingTop();
            getWindow().setDecorFitsSystemWindows(false);
            page.setOnApplyWindowInsetsListener((v, insets) -> {
                Insets i = insets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout() | WindowInsets.Type.ime());
                v.setPadding(pad + i.left, pad + i.top, pad + i.right, pad + i.bottom);
                return insets;
            });
        }
        setContentView(page);
        page.input.requestFocus();
    }
}

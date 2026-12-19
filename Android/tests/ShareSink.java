package app.framecut.validation;
import android.app.Activity;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;
import android.widget.TextView;
import java.io.InputStream;
import java.security.MessageDigest;
public final class ShareSink extends Activity {
    public void onCreate(Bundle state){super.onCreate(state);TextView result=new TextView(this);setContentView(result);
        if(getIntent().getBooleanExtra("avoidanceFixture",false)){
            android.widget.FrameLayout stage=new android.widget.FrameLayout(this);
            android.widget.Button obstacle=new android.widget.Button(this);
            obstacle.setText("Target");
            final int side=(int)(getResources().getDisplayMetrics().density*64);
            android.widget.FrameLayout.LayoutParams params=new android.widget.FrameLayout.LayoutParams(side,side,
                    android.view.Gravity.RIGHT|android.view.Gravity.CENTER_VERTICAL);
            params.topMargin=side/2;
            stage.addView(obstacle,params);
            android.widget.Button toggle=new android.widget.Button(this);
            toggle.setText("Toggle obstacle");
            toggle.setOnClickListener(v->obstacle.setVisibility(obstacle.isShown()?android.view.View.INVISIBLE:android.view.View.VISIBLE));
            stage.addView(toggle,new android.widget.FrameLayout.LayoutParams(-2,side,
                    android.view.Gravity.LEFT|android.view.Gravity.CENTER_VERTICAL));
            setContentView(stage);return;
        }
        if(getIntent().getBooleanExtra("recordingBands",false)){
            setContentView(new android.view.View(this){
                final android.graphics.Paint paint=new android.graphics.Paint();
                protected void onDraw(android.graphics.Canvas c){c.drawColor(0xffff0000);paint.setColor(0xff0000ff);c.drawRect(getWidth()/2,0,getWidth(),getHeight(),paint);}
                public boolean onTouchEvent(android.view.MotionEvent e){if(e.getActionMasked()==android.view.MotionEvent.ACTION_UP)setContentDescription("Fixture tapped");return true;}
            });return;
        }
        if(getIntent().getBooleanExtra("solidBackground",false)){result.setBackgroundColor(0xff76cbc0);return;}
        if("text/plain".equals(getIntent().getType())){
            result.setText("RECEIVED TEXT\n"+getIntent().getStringExtra(Intent.EXTRA_TEXT));return;
        }
        new Thread(()->{String report;
            try{Uri uri=getIntent().getParcelableExtra(Intent.EXTRA_STREAM);if(uri==null||!"content".equals(uri.getScheme()))throw new Exception("URI missing");
                MessageDigest digest=MessageDigest.getInstance("SHA-256");int n,count=0;byte[] buf=new byte[32768];
                try(InputStream input=getContentResolver().openInputStream(uri)){while((n=input.read(buf))>0){digest.update(buf,0,n);count+=n;}}
                StringBuilder hex=new StringBuilder();for(byte b:digest.digest())hex.append(String.format("%02x",b&255));
                report="RECEIVED "+count+" "+hex;
            }catch(Exception e){report="FAILED "+e.getClass().getSimpleName();}
            final String line=report;runOnUiThread(()->result.setText(line));
        }).start();}
}

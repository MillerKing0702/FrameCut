package app.framecut;

import android.app.Activity;
import android.content.*;
import android.graphics.Insets;
import android.net.Uri;
import android.os.*;
import android.view.*;
import android.widget.*;
import android.provider.DocumentsContract;

public final class MobileSettings extends Activity {
    private LinearLayout page;private SharedPreferences p;
    static void insets(View v){int l=v.getPaddingLeft(),t=v.getPaddingTop(),r=v.getPaddingRight(),b=v.getPaddingBottom();if(Build.VERSION.SDK_INT>=30)v.setOnApplyWindowInsetsListener((x,w)->{
        Insets i=w.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.displayCutout());x.setPadding(l+i.left,t+i.top,r+i.right,b+i.bottom);return w;});}
    @Override public void onCreate(Bundle b){super.onCreate(b);p=Library.prefs(this);show();}
    private int dp(int x){return Ui.dp(this,x);}
    private void show(){
        ScrollView sc=new ScrollView(this);sc.setFillViewport(true);sc.setBackgroundColor(Ui.PAPER);setContentView(sc);insets(sc);
        page=Ui.stack(this);page.setPadding(dp(18),dp(14),dp(18),dp(22));sc.addView(page);
        action(L.pick("‹ 返回","‹ Back"),this::finish);
        action(L.pick("界面语言 · ","Language · ")+(L.english?"English":"简体中文"),()->new android.app.AlertDialog.Builder(this).setTitle("Language / 语言")
            .setItems(new String[]{"简体中文","English"},(dialog,n)->{p.edit().putBoolean("english",n==1).apply();L.english=n==1;show();}).show());
        heading(L.pick("中转站","Shelf"));
        toggle(L.pick("启用中转站","Enable shelf"),"shelf",true,true);
        if(p.getBoolean("shelf",true)){
            toggle(L.pick("第一次点图标打开中转站，再点截图","First tap opens shelf, second captures"),"shelfFirst",true,false);
            toggle(L.pick("空闲时图标收进侧边","Tuck the idle edge button"),"tuck",true,false);
            toggle(L.pick("显示拖放与打开、发送操作","Enable drag, open and send targets"),"dropActions",true,false);
            number(L.pick("中转站宽度","Shelf width"),"shelfW",320,220,620," dp");
            number(L.pick("中转站高度","Shelf height"),"shelfH",370,250,760," dp");
        }
        heading(L.pick("截图与标注","Capture and markup"));toggle(L.pick("轻点识别有边框的区域","Tap to detect bordered regions"),"smartTap",true,false);toggle(L.pick("选区边角放大镜","Magnify selection edges"),"lens",true,false);toggle(L.pick("画圈停顿后规整为椭圆","Smooth held loops into ellipses"),"circles",false,false);
        number(L.pick("历史保存上限","History limit"),"history_limit",100,1,1000,L.pick(" 张"," images"));
        action(L.pick("清理未收藏的导入副本","Clean up unused import copies"), () -> LibraryStorage.cleanup(this));
        heading(L.pick("录屏与 GIF","Video and GIF"));toggle(L.pick("录制完成后自动加入收藏夹","Favorite finished recordings"),"autoFav",true,false);
        number(L.pick("录屏上限（0 不限时）","Video limit (0 = unlimited)"),"videoMinutes",30,0,10080,L.pick(" 分钟"," min"));number(L.pick("GIF 上限（0 不限时）","GIF limit (0 = unlimited)"),"gifMinutes",5,0,10080,L.pick(" 分钟"," min"));
        for(int i=0;i<3;i++){final int kind=i;String key=LibraryStorage.DESTINATIONS[i];
            String name=new String[]{L.pick("截图","Capture"),L.pick("录屏","Video"),"GIF"}[i];String str=p.getString(key,"");
            action(name+L.pick("目录 · "," folder · ")+(str.isEmpty()?L.pick("系统相册","System album"):Uri.parse(str).getLastPathSegment()),()->{
                new android.app.AlertDialog.Builder(this).setTitle(name+L.pick("保存目录"," folder")).setItems(new String[]{L.pick("选择文件夹","Choose folder"),L.pick("恢复默认","Reset to default")},(d,n)->{
                    if(n==1){LibraryStorage.destination(this,key,null);show();}
                    else startActivityForResult(new Intent(Intent.ACTION_OPEN_DOCUMENT_TREE).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION|Intent.FLAG_GRANT_WRITE_URI_PERMISSION|Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION),400+kind);
                }).show();
            });
        }
        page.addView(Ui.text(this,L.pick("中转站可独立关闭。截图、区域录屏和 GIF 始终可以从主页或截图工具进入。录制随停止、锁屏、旋转或系统收回授权结束。","Capture and recording are available with the shelf turned off. Locking, rotating or ending capture permission stops recording."),13,Ui.MUTED));
    }
    private void heading(String s){TextView t=Ui.text(this,s,20,Ui.GREEN);t.setPadding(0,dp(18),0,dp(6));page.addView(t);}
    private void action(String s,Runnable run){TextView b=Ui.action(this,s,Ui.GREEN,Ui.WHITE);page.addView(b,new LinearLayout.LayoutParams(-1,-2));b.setOnClickListener(v->run.run());}
    private void toggle(String label,String key,boolean def,boolean rebuild){
        Switch s=new Switch(this);s.setText(label);s.setChecked(p.getBoolean(key,def));s.setMinHeight(dp(46));page.addView(s);
        s.setOnCheckedChangeListener((b,on)->{p.edit().putBoolean(key,on).apply();if(rebuild)show();});
    }
    private void number(String label,String key,int def,int min,int max,String suffix){
        int value=p.getInt(key,def);action(label+"   "+value+suffix,()->{
            EditText n=new EditText(this);n.setSingleLine(true);n.setInputType(2);n.setText(""+value);n.selectAll();
            android.app.AlertDialog d=new android.app.AlertDialog.Builder(this).setTitle(label+"  "+ min+"–"+max).setView(n)
                .setPositiveButton(L.pick("应用","Apply"),null).setNegativeButton(L.pick("取消","Cancel"),null).create();
            d.setOnShowListener(x->d.getButton(-1).setOnClickListener(v->{try{int k=Integer.parseInt(n.getText().toString());
                if(k<min||k>max)throw new NumberFormatException();p.edit().putInt(key,k).apply();
                if(key.equals("history_limit"))Shots.IO.execute(()->Shots.setLimit(this,k));d.dismiss();show();
            }catch(NumberFormatException e){n.setError(L.pick("请输入 ","Enter ")+min+"–"+max);}}));d.show();
        });
    }
    @Override protected void onActivityResult(int r,int result,Intent i){super.onActivityResult(r,result,i);
        if(r<400||r>402||result!=RESULT_OK||i==null||i.getData()==null)return;
        Uri u=i.getData();try{getContentResolver().takePersistableUriPermission(u,Intent.FLAG_GRANT_WRITE_URI_PERMISSION|Intent.FLAG_GRANT_READ_URI_PERMISSION);
            LibraryStorage.destination(this,LibraryStorage.DESTINATIONS[r-400],u);show();}
        catch(SecurityException e){Library.toast(this,L.pick("文件夹未授予长期写入权限","Persistent write access was not granted"));}
    }
}

package app.framecut;

import android.Manifest;
import android.app.*;
import android.content.*;
import android.content.pm.PackageManager;
import android.database.Cursor;
import android.graphics.Bitmap;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.provider.MediaStore;
import android.view.*;
import android.widget.*;
import java.util.*;

public final class LibraryActivity extends Activity {
    private static final int PHOTOS=271,FILE=272,FOLDER=273;
    private LinearLayout root,body;
    private boolean album,clipboardPending;
    private String bucket;
    private int request;
    private android.view.DragAndDropPermissions dragGrant;
    private final BroadcastReceiver changes=new BroadcastReceiver(){@Override public void onReceive(Context c,Intent i){main.removeCallbacks(reload);main.postDelayed(reload,80);}};
    private final Runnable reload=()->{if(body!=null&&!isFinishing()&&!isDestroyed())refresh();};
    @Override protected void onStart(){super.onStart();IntentFilter filter=new IntentFilter(Shots.CHANGED);
        if(Build.VERSION.SDK_INT>=33)registerReceiver(changes,filter,RECEIVER_NOT_EXPORTED);else registerReceiver(changes,filter);}
    @Override protected void onStop(){main.removeCallbacks(reload);unregisterReceiver(changes);super.onStop();}

    private final android.util.LruCache<String,Bitmap> cache=new android.util.LruCache<String,Bitmap>(8*1024*1024){
        @Override protected int sizeOf(String k,Bitmap b){return b.getAllocationByteCount();}
    };
    private final android.os.Handler main=new android.os.Handler(android.os.Looper.getMainLooper());
    @Override public void onCreate(Bundle state){
        super.onCreate(state);
        boolean shareAlias=getIntent().getComponent()!=null&&getIntent().getComponent().getClassName().endsWith(".ReceiveShare");
        if(shareAlias&&!Intent.ACTION_SEND.equals(getIntent().getAction())&&!Intent.ACTION_SEND_MULTIPLE.equals(getIntent().getAction())){finish();return;}
        album=!shareAlias&&"album".equals(getIntent().getStringExtra("page"));
        if(state!=null){album=state.getBoolean("album",album);bucket=state.getString("bucket");}
        clipboardPending=!shareAlias&&state==null&&"clipboard".equals(getIntent().getStringExtra("page"));
        build();
        if(state==null && (Intent.ACTION_SEND.equals(getIntent().getAction())||Intent.ACTION_SEND_MULTIPLE.equals(getIntent().getAction())))incoming(getIntent());
        else if(!shareAlias&&state==null&&"add".equals(getIntent().getStringExtra("page")))add();
    }
    @Override public void onWindowFocusChanged(boolean focus){
        super.onWindowFocusChanged(focus);
        if(focus&&clipboardPending){clipboardPending=false;main.post(()->{
            try{ClipData data=getSystemService(ClipboardManager.class).getPrimaryClip();
                if(data==null||data.getItemCount()==0){Library.toast(this,L.pick("剪贴板中没有图片","No image on the clipboard"));return;}
                ClipData.Item clip=data.getItemAt(0);Library.Item item=null;
                if(clip.getUri()!=null)item=Library.describe(this,clip.getUri());
                else if(clip.getText()!=null)item=Library.dataImage(this,clip.getText().toString());
                if(item==null||!item.image()){Library.toast(this,L.pick("请先复制一张图片，或从相册选择贴屏","Copy an image or choose a photo to pin"));return;}
                CaptureService.pinItem(this,item);finish();
            }catch(Exception e){Library.toast(this,L.pick("无法读取剪贴板图片，可从系统分享菜单添加","Clipboard image unavailable. Use the system share menu."));}
        });}
    }
    @Override public void onSaveInstanceState(Bundle b){super.onSaveInstanceState(b);b.putBoolean("album",album);b.putString("bucket",bucket);}
    @Override public void onResume(){super.onResume();if(body!=null)refresh();}
    @Override public void onDestroy(){request++;if(dragGrant!=null)dragGrant.release();super.onDestroy();}
    @Override public void onBackPressed(){if(album&&bucket!=null){bucket=null;refresh();}else super.onBackPressed();}
    private void build(){
        root=Ui.stack(this);root.setPadding(dp(16),dp(14),dp(16),dp(12));root.setBackgroundColor(Ui.PAPER);
        setContentView(root);MobileSettings.insets(root);
        root.setOnDragListener((v,event)->{
            if(event.getAction()==DragEvent.ACTION_DRAG_STARTED)return true;
            if(event.getAction()!=DragEvent.ACTION_DROP)return true;
            if(dragGrant!=null)dragGrant.release();dragGrant=requestDragAndDropPermissions(event);
            ClipData clip=event.getClipData();ArrayList<Uri> uris=new ArrayList<>();
            for(int n=0;clip!=null&&n<clip.getItemCount();n++){ClipData.Item i=clip.getItemAt(n);if(i.getUri()!=null)uris.add(i.getUri());
                else if(i.getText()!=null)saveText(i.getText().toString());}
            if(!uris.isEmpty())acceptUris(uris);return true;
        });
        LinearLayout top=new LinearLayout(this);top.setGravity(Gravity.CENTER_VERTICAL);root.addView(top);
        ImageView mark=new ImageView(this);mark.setImageResource(R.drawable.ic_floating_capture);top.addView(mark,new LinearLayout.LayoutParams(dp(38),dp(38)));
        TextView title=Ui.text(this,L.pick("一帧图册","FrameCut Library"),24,Ui.GREEN);top.addView(title,new LinearLayout.LayoutParams(0,-2,1));
        button(top,L.pick("关闭","Close"),this::finish);
        LinearLayout nav=new LinearLayout(this);root.addView(nav);button(nav,L.pick("收藏夹","Favorites"),()->{album=false;refresh();});button(nav,L.pick("相册","Albums"),()->{album=true;bucket=null;refresh();});
        button(nav,L.pick("＋ 收藏","＋ Add"),this::add);body=Ui.stack(this);body.setPadding(0,dp(8),0,0);root.addView(body,new LinearLayout.LayoutParams(-1,0,1));
    }
    private int dp(float v){return Ui.dp(this,v);}
    private void button(LinearLayout parent,String label,Runnable fn){TextView b=Ui.action(this,label,Ui.GREEN,0xffe3f0e5);parent.addView(b);b.setOnClickListener(v->fn.run());}
    private void note(String text){body.addView(Ui.text(this,text,15,Ui.MUTED));}
    private boolean allPhotos(){return checkSelfPermission(Build.VERSION.SDK_INT>=33?Manifest.permission.READ_MEDIA_IMAGES:Manifest.permission.READ_EXTERNAL_STORAGE)==PackageManager.PERMISSION_GRANTED;}
    private boolean partial(){return Build.VERSION.SDK_INT>=34&&checkSelfPermission(Manifest.permission.READ_MEDIA_VISUAL_USER_SELECTED)==PackageManager.PERMISSION_GRANTED;}
    private void permission(){String[] p=Build.VERSION.SDK_INT>=34?new String[]{Manifest.permission.READ_MEDIA_IMAGES,Manifest.permission.READ_MEDIA_VISUAL_USER_SELECTED}:
        new String[]{Build.VERSION.SDK_INT>=33?Manifest.permission.READ_MEDIA_IMAGES:Manifest.permission.READ_EXTERNAL_STORAGE};requestPermissions(p,PHOTOS);}
    @Override public void onRequestPermissionsResult(int n,String[] p,int[] results){super.onRequestPermissionsResult(n,p,results);if(n==PHOTOS)refresh();}
    private void refresh(){
        int token=++request;body.removeAllViews();
        if(!album){ArrayList<Library.Item> all=Library.list(this);if(all.isEmpty()){note(L.pick("通过「＋ 收藏」添加文件、文件夹或文字；也可从其他应用分享到一帧截图。","Use Add for files, folders or text. You can also share items to FrameCut."));return;}
            display(all,false);return;}
        if(!allPhotos()&&!partial()){note(L.pick("授权后按相册查看本机图片。只授权部分照片时，仅显示所选图片。","Allow photo access to browse albums. Limited access shows only the photos you select."));button(body,L.pick("授权查看相册","Allow photo access"),this::permission);return;}
        if(!allPhotos()){button(body,L.pick("管理已授权照片","Manage photo access"),this::permission);}
        String wanted=bucket;TextView loading=Ui.text(this,L.pick("正在读取相册…","Reading albums…"),14,Ui.MUTED);body.addView(loading);
        Shots.IMAGE_READS.execute(()->{
            LinkedHashMap<String,Integer> totals=new LinkedHashMap<>();Map<String,String> titles=new HashMap<>();Map<String,Library.Item> cover=new HashMap<>();ArrayList<Library.Item> pics=new ArrayList<>();String error=null;
            Uri base=MediaStore.Images.Media.EXTERNAL_CONTENT_URI;
            String where="is_pending=0"+(Build.VERSION.SDK_INT>=30?" AND is_trashed=0":"");
            if(wanted!=null)where+=wanted.isEmpty()?" AND (bucket_id IS NULL OR bucket_id='')":" AND bucket_id=?";
            try(Cursor c=getContentResolver().query(base,new String[]{"_id","bucket_id","bucket_display_name","_display_name","mime_type"},
                    where,wanted==null||wanted.isEmpty()?null:new String[]{wanted},"date_added DESC, _id DESC")){
                if(c!=null)while(c.moveToNext()){
                    String key=c.getString(1);if(key==null)key="";
                    totals.put(key,totals.getOrDefault(key,0)+1);titles.put(key,c.getString(2)==null?L.pick("其他图片","Other photos"):c.getString(2));
                    if(wanted!=null||!cover.containsKey(key)){
                        Library.Item photo=new Library.Item(ContentUris.withAppendedId(base,c.getLong(0)).toString(),c.getString(3),c.getString(4));
                        if(wanted!=null)pics.add(photo);else cover.put(key,photo);
                    }
                }
            }catch(RuntimeException e){error=L.pick("无法读取相册，请检查照片权限。","Cannot read albums. Check photo access.");}
            final String problem=error;
            main.post(()->{if(request!=token||isDestroyed())return;body.removeView(loading);
                if(problem!=null){note(problem);return;}if(totals.isEmpty()){note(L.pick("当前没有可访问的图片","No accessible photos"));return;}
                if(wanted!=null){button(body,L.pick("‹ 所有相册","‹ Albums"),()->{bucket=null;refresh();});display(pics,true);return;}
                ArrayList<String> keys=new ArrayList<>(totals.keySet());ArrayList<Library.Item> albums=new ArrayList<>();
                for(String k:keys){Library.Item f=cover.get(k);albums.add(new Library.Item(f.value,titles.get(k)+" · "+totals.get(k),f.type));}
                display(albums,true,keys);});
        });
    }
    private void display(ArrayList<Library.Item> items,boolean photos){display(items,photos,null);}
    private void display(ArrayList<Library.Item> items,boolean photos,ArrayList<String> folders){
        GridView grid=new GridView(this);grid.setNumColumns(photos&&folders==null?3:2);grid.setHorizontalSpacing(dp(6));grid.setVerticalSpacing(dp(6));body.addView(grid,new LinearLayout.LayoutParams(-1,0,1));
        grid.setAdapter(new BaseAdapter(){
            public int getCount(){return items.size();}public Object getItem(int pos){return items.get(pos);}public long getItemId(int pos){return pos;}
            public View getView(int pos,View reused,ViewGroup parent){
                LinearLayout cell=(LinearLayout)reused;if(cell==null){cell=Ui.stack(LibraryActivity.this);cell.setPadding(dp(6),dp(6),dp(6),dp(6));cell.setBackground(Ui.outlined(LibraryActivity.this,Ui.WHITE,12,Ui.LINE));
                    ImageView im=new ImageView(LibraryActivity.this);im.setScaleType(ImageView.ScaleType.CENTER_CROP);cell.addView(im,new LinearLayout.LayoutParams(-1,dp(82)));
                    TextView t=Ui.text(LibraryActivity.this,"",13,Ui.INK);t.setMinLines(2);t.setMinLines(2);t.setMaxLines(2);t.setEllipsize(android.text.TextUtils.TruncateAt.END);cell.addView(t);}
                Library.Item item=items.get(pos);ImageView im=(ImageView)cell.getChildAt(0);im.setTag(item.value);im.setImageDrawable(null);im.setVisibility(View.VISIBLE);
                im.setScaleType(item.image()?ImageView.ScaleType.CENTER_CROP:ImageView.ScaleType.CENTER);
                if(!item.image())im.setImageResource(item.video()?android.R.drawable.ic_media_play:item.text()?android.R.drawable.ic_menu_edit:android.R.drawable.ic_menu_agenda);
                ((TextView)cell.getChildAt(1)).setText(item.label());cell.setContentDescription(item.label());
                if(item.image()){Bitmap cached=cache.get(item.value);if(cached!=null)im.setImageBitmap(cached);
                    else Shots.IMAGE_READS.execute(()->{if(!item.value.equals(im.getTag()))return;try{Bitmap b=Library.preview(LibraryActivity.this,item,256);cache.put(item.value,b);
                        main.post(()->{if(!isDestroyed()&&item.value.equals(im.getTag()))im.setImageBitmap(b);});}catch(Exception|OutOfMemoryError ignored){}});}
                return cell;
            }
        });
        grid.setOnItemClickListener((a,v,pos,id)->{if(folders!=null){bucket=folders.get(pos);refresh();}else inspect(items.get(pos),photos);});
        grid.setOnItemLongClickListener((a,v,pos,id)->{if(folders!=null){bucket=folders.get(pos);refresh();}else inspect(items.get(pos),photos);return true;});
    }
    private void inspect(Library.Item item,boolean photo){
        LinearLayout panel=Ui.stack(this);panel.setPadding(dp(18),dp(8),dp(18),dp(8));
        if(item.image()){ImageView im=new ImageView(this);im.setScaleType(ImageView.ScaleType.FIT_CENTER);panel.addView(im,new LinearLayout.LayoutParams(-1,dp(190)));
            Shots.IMAGE_READS.execute(()->{try{Bitmap b=Library.preview(this,item,1000);main.post(()->{if(!isDestroyed())im.setImageBitmap(b);});}catch(Exception|OutOfMemoryError ignored){}});}
        if(item.text()){TextView full=Ui.text(this,item.value,16,Ui.INK);full.setTextIsSelectable(true);ScrollView sv=new ScrollView(this);sv.addView(full);panel.addView(sv,new LinearLayout.LayoutParams(-1,dp(180)));}
        ScrollView details=new ScrollView(this);details.addView(panel);
        AlertDialog d=new AlertDialog.Builder(this).setTitle(item.name).setView(details).setNegativeButton(L.pick("关闭","Close"),null).create();
        if(photo)button(panel,L.pick("收藏这张图片","Favorite photo"),()->{Library.change(this,item,true);Library.toast(this,L.pick("已收藏","Favorited"));d.dismiss();});
        if(item.image())button(panel,L.pick("编辑图片","Edit image"),()->{CaptureService.editItem(this,item);d.dismiss();});
        if(item.image())button(panel,L.pick("贴到屏幕","Pin to screen"),()->{CaptureService.pinItem(this,item);d.dismiss();});
        if(item.video())button(panel,L.pick("截取 GIF","Export GIF clip"),()->{d.dismiss();MobileRecording.clipDialog(this,item);});
        LinearLayout actions=new LinearLayout(this);panel.addView(actions);
        if(!item.text())button(actions,L.pick("所在位置","Location"),()->Library.locate(this,item));
        button(actions,item.text()?L.pick("复制","Copy"):L.pick("打开","Open"),()->Library.open(this,item));
        button(actions,L.pick("发送","Send"),()->Library.share(this,item));
        if(!photo)button(panel,L.pick("从收藏夹移除","Remove favorite"),()->{Library.change(this,item,false);d.dismiss();refresh();});d.show();
    }
    private void add(){
        new AlertDialog.Builder(this).setTitle(L.pick("添加收藏","Add favorite")).setItems(new String[]{L.pick("文件或图片","Files or images"),L.pick("文件夹","Folder"),L.pick("文字","Text"),L.pick("从系统照片选择器添加","Add with photo picker")},(d,n)->{
            if(n==2){EditText input=new EditText(this);new AlertDialog.Builder(this).setTitle(L.pick("收藏文字","Save text")).setView(input).setPositiveButton(L.pick("收藏","Favorite"),(a,b)->{
                if(input.length()>0){saveText(input.getText().toString());}}).setNegativeButton(L.pick("取消","Cancel"),null).show();return;}
            Intent choose=new Intent(n==1?Intent.ACTION_OPEN_DOCUMENT_TREE:Intent.ACTION_OPEN_DOCUMENT);
            if(n!=1){choose.addCategory(Intent.CATEGORY_OPENABLE).setType(n==3?"image/*":"*/*");choose.putExtra(Intent.EXTRA_ALLOW_MULTIPLE,true);}
            if(n==3&&Build.VERSION.SDK_INT>=33)choose=new Intent(MediaStore.ACTION_PICK_IMAGES).setType("image/*");
            choose.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION|Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION);
            try{startActivityForResult(choose,n==1?FOLDER:FILE);}catch(RuntimeException e){Library.toast(this,L.pick("系统没有可用的选择器","No system picker available"));}
        }).show();
    }
    @Override protected void onActivityResult(int req,int result,Intent intent){super.onActivityResult(req,result,intent);
        if((req!=FILE&&req!=FOLDER)||result!=RESULT_OK||intent==null)return;
        ArrayList<Uri> uris=new ArrayList<>();if(intent.getData()!=null)uris.add(intent.getData());
        if(intent.getClipData()!=null)for(int i=0;i<intent.getClipData().getItemCount();i++){Uri u=intent.getClipData().getItemAt(i).getUri();if(u!=null&&!uris.contains(u))uris.add(u);}
        acceptUris(uris);
    }
    private void acceptUris(ArrayList<Uri> uris){
        ArrayList<Library.Item> temporary=new ArrayList<>();
        for(Uri uri:uris)try{
            Library.Item item=Library.describe(this,uri);
            try{getContentResolver().takePersistableUriPermission(uri,Intent.FLAG_GRANT_READ_URI_PERMISSION);Library.change(this,item,true);}
            catch(SecurityException e){if(uri.getAuthority().equals(getPackageName()+".images") || (uri.getAuthority().equals("media")&&allPhotos()&&(item.image()||Build.VERSION.SDK_INT<=32)))Library.change(this,item,true);else if(item.folder())Library.toast(this,L.pick("请使用文件夹选择器收藏目录","Use the folder picker to save a folder"));else temporary.add(item);}
        }catch(Exception e){Library.toast(this,L.pick("无法读取该项目","Cannot read this item"));}
        album=false;refresh();
        if(!temporary.isEmpty())new AlertDialog.Builder(this).setTitle(L.pick("来源仅提供临时访问","Temporary access only")).setMessage(L.pick("若要在下次打开时继续使用，需要在本机保留一份副本。也可以取消后用文件选择器收藏原位置。","Keep a local copy for future access, or cancel and select the original in the file picker."))
            .setPositiveButton(L.pick("保存副本","Save a copy"),(d,n)->Shots.IO.execute(()->{
                for(Library.Item f:temporary)try{Library.change(this,Library.incomingCopy(this,f.uri(),f.name,f.type),true);}catch(Exception e){main.post(()->Library.toast(this,L.pick("无法保存副本","Could not save copy")));}
                main.post(()->{if(!isDestroyed())refresh();});
            })).setNegativeButton(L.pick("取消","Cancel"),null).show();
    }
    private void saveText(String value){
        if(!value.regionMatches(true,0,"data:image/",0,11)){Library.change(this,Library.text(value),true);album=false;refresh();return;}
        Shots.IO.execute(()->{
            try{Library.Item image=Library.dataImage(this,value);if(image==null)throw new java.io.IOException();
                Library.change(this,image,true);main.post(()->{if(!isDestroyed()){album=false;refresh();}});}
            catch(Exception|OutOfMemoryError e){main.post(()->Library.toast(this,L.pick("图片数据无法识别或过大","Image data is invalid or too large")));}
        });
    }
    private void incoming(Intent intent){
        ArrayList<Uri> uris=new ArrayList<>();
        try{Bundle extras=intent.getExtras();Object stream=extras==null?null:extras.get(Intent.EXTRA_STREAM);
            if(stream instanceof Uri)uris.add((Uri)stream);
            if(stream instanceof ArrayList<?>)for(Object u:(ArrayList<?>)stream)if(u instanceof Uri)uris.add((Uri)u);
            ClipData clip=intent.getClipData();
            for(int n=0;clip!=null&&n<clip.getItemCount();n++){Uri uri=clip.getItemAt(n).getUri();if(uri!=null&&!uris.contains(uri))uris.add(uri);}
        }catch(RuntimeException invalid){Library.toast(this,L.pick("无法读取该项目","Cannot read this item"));return;}
        String text=intent.getStringExtra(Intent.EXTRA_TEXT);
        if(!uris.isEmpty())new AlertDialog.Builder(this).setTitle(L.pick("收藏分享的 ","Favorite ")+uris.size()+L.pick(" 个项目？"," items?")).setPositiveButton(L.pick("收藏","Favorite"),(d,n)->acceptUris(uris)).setNegativeButton(L.pick("取消","Cancel"),null).show();
        else if(text!=null&&!text.trim().isEmpty())new AlertDialog.Builder(this).setTitle(text.regionMatches(true,0,"data:image/",0,11)?L.pick("收藏这张图片？","Favorite this image?"):L.pick("收藏这段文字？","Favorite this text?")).setMessage(text.regionMatches(true,0,"data:image/",0,11)?L.pick("将图片保存在本机，再加入收藏夹。","Keep the image locally and add it to Favorites."):text.length()>160?text.substring(0,160)+"…":text)
            .setPositiveButton(L.pick("收藏","Favorite"),(d,n)->{saveText(text);}).setNegativeButton(L.pick("取消","Cancel"),null).show();
    }
}

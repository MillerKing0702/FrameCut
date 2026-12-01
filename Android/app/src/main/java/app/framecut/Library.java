package app.framecut;

import android.app.Activity;
import android.content.*;
import android.database.Cursor;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.net.Uri;
import android.provider.*;
import android.util.Size;
import android.view.View;
import android.widget.Toast;
import org.json.*;
import java.io.*;
import java.util.*;

final class Library {
    static final class Item {
        final String value,name,type;
        Item(String value,String name,String type){this.value=value;this.name=name==null||name.trim().isEmpty()?L.pick("文件","File"):name;this.type=type==null?"application/octet-stream":type;}
        boolean text(){return type.equals("text/snippet");}
        boolean folder(){return DocumentsContract.Document.MIME_TYPE_DIR.equals(type);}
        boolean image(){return type.startsWith("image/");}
        boolean video(){return type.startsWith("video/");}
        Uri uri(){return Uri.parse(value);}
        String label(){return text()?value.replace('\n',' ').replace('\r',' ').substring(0,Math.min(value.length(),64)):name;}
    }
    static SharedPreferences prefs(Context c){return c.getSharedPreferences("settings",0);}
    static synchronized ArrayList<Item> list(Context c){
        ArrayList<Item> all=new ArrayList<>();
        try{JSONArray a=new JSONArray(c.getSharedPreferences("favorites",0).getString("items","[]"));
            for(int i=0;i<a.length();i++){JSONObject o=a.getJSONObject(i);all.add(new Item(o.getString("v"),o.getString("n"),o.getString("t")));}}
        catch(JSONException e){throw new IllegalStateException(L.pick("收藏数据无法读取","Cannot read favorites"),e);}return all;
    }
    static synchronized void change(Context c,Item item,boolean add){
        ArrayList<Item> all=list(c);all.removeIf(i->i.value.equals(item.value)&&i.text()==item.text());if(add)all.add(0,item);
        JSONArray a=new JSONArray();try{for(Item i:all)a.put(new JSONObject().put("v",i.value).put("n",i.name).put("t",i.type));}
        catch(JSONException e){throw new IllegalStateException(e);}
        c.getSharedPreferences("favorites",0).edit().putString("items",a.toString()).apply();
        if(!add&&!item.text()){
            boolean outputFolder=false;for(String name:new String[]{"photoTree","videoTree","gifTree"})if(item.value.equals(prefs(c).getString(name,"")))outputFolder=true;
            if(!outputFolder)for(UriPermission permission:c.getContentResolver().getPersistedUriPermissions()){
                if(permission.getUri().equals(item.uri())&&permission.isReadPermission())try{
                    c.getContentResolver().releasePersistableUriPermission(item.uri(),Intent.FLAG_GRANT_READ_URI_PERMISSION);
                }catch(SecurityException ignored){}
            }
        }
        Shots.announce(c);
    }
    static Item history(Context c,File f){return new Item(Shots.uri(c,f).toString(),Shots.displayName(f),Shots.MIME);}
    static Item text(String value){return new Item(value,L.pick("文本","Text"),"text/snippet");}
    static Item describe(Context c,Uri uri){
        if(uri==null||!"content".equals(uri.getScheme()))throw new IllegalArgumentException(L.pick("请选择系统文件或相册中的项目","Choose a system document or photo"));
        ContentResolver r=c.getContentResolver();boolean tree=DocumentsContract.isTreeUri(uri)&&uri.getPathSegments().size()==2;
        Uri query=tree?DocumentsContract.buildDocumentUriUsingTree(uri,DocumentsContract.getTreeDocumentId(uri)):uri;
        String name=query.getLastPathSegment(),type=tree?DocumentsContract.Document.MIME_TYPE_DIR:r.getType(query);
        try(Cursor q=r.query(query,new String[]{OpenableColumns.DISPLAY_NAME},null,null,null)){if(q!=null&&q.moveToFirst())name=q.getString(0);}
        return new Item(uri.toString(),name==null?L.pick("文件","File"):name,type==null?"application/octet-stream":type);
    }
    static Bitmap preview(Context c,Item i,int side)throws IOException{
        if(i.value.startsWith("content://"+c.getPackageName()+".images/images/"))
            return Shots.decode(new File(Shots.directory(c),i.uri().getLastPathSegment()),side,side);
        try{return c.getContentResolver().loadThumbnail(i.uri(),new Size(side,side),null);}
        catch(IOException|RuntimeException ignored){
            BitmapFactory.Options o=new BitmapFactory.Options();o.inJustDecodeBounds=true;
            try(InputStream in=c.getContentResolver().openInputStream(i.uri())){BitmapFactory.decodeStream(in,null,o);}
            o.inJustDecodeBounds=false;o.inSampleSize=1;
            while(Math.max(o.outWidth,o.outHeight)/o.inSampleSize>side*2)o.inSampleSize*=2;
            try(InputStream in=c.getContentResolver().openInputStream(i.uri())){Bitmap b=BitmapFactory.decodeStream(in,null,o);if(b==null)throw new IOException(L.pick("图片无法读取","Image unavailable"));return b;}
        }
    }
    static ClipData clip(Context c,Item i){return i.text()?ClipData.newPlainText(L.pick("收藏文本","Saved text"),i.value):
        new ClipData(i.name,new String[]{i.type},new ClipData.Item(i.uri()));}
    static boolean drag(View view,Item i){
        try{return view.startDragAndDrop(clip(view.getContext(),i),new View.DragShadowBuilder(view),i,
            View.DRAG_FLAG_GLOBAL|(i.text()?0:View.DRAG_FLAG_GLOBAL_URI_READ));}catch(RuntimeException e){return false;}
    }
    static void share(Context c,Item i){
        Intent send=new Intent(Intent.ACTION_SEND).setType(i.text()?"text/plain":i.type);
        if(i.text())send.putExtra(Intent.EXTRA_TEXT,i.value);
        else send.putExtra(Intent.EXTRA_STREAM,i.uri()).setClipData(clip(c,i));
        send.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        launch(c,Intent.createChooser(send,L.pick("发送到","Send to")));
    }
    static void open(Context c,Item i){
        if(i.text()){c.getSystemService(ClipboardManager.class).setPrimaryClip(clip(c,i));toast(c,L.pick("已复制全文","Text copied"));return;}
        if(i.folder()){locate(c,i);return;}
        launch(c,new Intent(Intent.ACTION_VIEW).setDataAndType(i.uri(),i.type).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION));
    }
    static void locate(Context c,Item i){
        if(i.text()){open(c,i);return;}
        Uri initial=i.uri();
        if(i.folder())initial=DocumentsContract.buildDocumentUriUsingTree(initial,DocumentsContract.getTreeDocumentId(initial));
        else if("media".equals(initial.getAuthority())){
            try(Cursor q=c.getContentResolver().query(initial,new String[]{MediaStore.MediaColumns.RELATIVE_PATH,MediaStore.MediaColumns.VOLUME_NAME},null,null,null)){
                if(q!=null&&q.moveToFirst()){String vol="external_primary".equals(q.getString(1))?"primary":q.getString(1);
                    initial=DocumentsContract.buildDocumentUri("com.android.externalstorage.documents",vol+":"+q.getString(0).replaceAll("/+$",""));}
            }catch(RuntimeException ignored){}
        }else if(initial.getAuthority().equals(c.getPackageName()+".images")){
            if(initial.getPathSegments().size()==2 && initial.getPathSegments().get(0).equals("images")){
                launch(c,new Intent(c,MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP|Intent.FLAG_ACTIVITY_CLEAR_TOP)
                    .putExtra(MainActivity.HISTORY_FILE,initial.getLastPathSegment()));
            }else toast(c,L.pick("这是应用专属的收藏副本，可通过「发送」导出。","This local favorite copy can be exported with Send."));
            return;
        }
        if(i.folder()){
            Intent browse=new Intent(Intent.ACTION_VIEW).setDataAndType(initial,DocumentsContract.Document.MIME_TYPE_DIR)
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
            if(!(c instanceof Activity))browse.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            try{c.startActivity(browse);return;}catch(android.content.ActivityNotFoundException|SecurityException unavailable){}
        }
        Intent files=new Intent(Intent.ACTION_OPEN_DOCUMENT).setType("*/*").addCategory(Intent.CATEGORY_OPENABLE)
            .putExtra(DocumentsContract.EXTRA_INITIAL_URI,initial);
        launch(c,files);
    }
    static void launch(Context c,Intent i){
        if(!(c instanceof Activity))i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        try{c.startActivity(i);}catch(RuntimeException e){toast(c,L.pick("没有可用应用，或原项目的访问权限已失效","No compatible app or access to the original expired"));}
    }
    static void toast(Context c,String message){Toast.makeText(c,message,Toast.LENGTH_SHORT).show();}
    static Item incomingCopy(Context c,Uri uri,String name,String type)throws IOException{
        File dir=new File(c.getFilesDir(),"imports");dir.mkdirs();
        String ext=android.webkit.MimeTypeMap.getSingleton().getExtensionFromMimeType(type);
        String filename=UUID.randomUUID()+"."+(ext!=null&&ext.matches("[a-zA-Z0-9]{1,10}")?ext:"bin");
        File dest=new File(dir,filename);boolean ok=false;
        try(InputStream in=c.getContentResolver().openInputStream(uri);OutputStream out=new FileOutputStream(dest)){
            if(in==null)throw new IOException(L.pick("无法读取","Cannot read"));copy(in,out);ok=true;
        }finally{if(!ok)dest.delete();}
        return new Item("content://"+c.getPackageName()+".images/imports/"+filename,name,type);
    }
    static Item dataImage(Context c,String text)throws IOException{
        if(text==null||!text.regionMatches(true,0,"data:image/",0,11))return null;
        int comma=text.indexOf(',');if(comma<0||comma>150||!text.substring(0,comma).toLowerCase(Locale.ROOT).endsWith(";base64"))return null;
        if(text.length()>40*1024*1024)throw new IOException(L.pick("图片过大","Image too large"));
        byte[] bytes=android.util.Base64.decode(text.substring(comma+1),android.util.Base64.DEFAULT);
        BitmapFactory.Options opt=new BitmapFactory.Options();opt.inJustDecodeBounds=true;BitmapFactory.decodeByteArray(bytes,0,bytes.length,opt);
        if(opt.outWidth<1||opt.outHeight<1||((long)opt.outWidth)*opt.outHeight>80000000L)throw new IOException(L.pick("图片无效","Invalid image"));
        String ext=android.webkit.MimeTypeMap.getSingleton().getExtensionFromMimeType(opt.outMimeType);
        if(ext==null||!ext.matches("[a-zA-Z0-9]{1,10}"))throw new IOException(L.pick("图片格式不受支持","Unsupported image format"));
        File dir=new File(c.getFilesDir(),"imports");dir.mkdirs();StringBuilder id=new StringBuilder();
        try{for(byte b:java.security.MessageDigest.getInstance("SHA-256").digest(bytes))id.append(String.format(Locale.ROOT,"%02x",b&255));}
        catch(java.security.NoSuchAlgorithmException e){throw new IOException(e);}
        String filename=id+"."+ext;File dest=new File(dir,filename);
        if(!dest.isFile()){File stage=File.createTempFile("import-",".tmp",dir);try{try(FileOutputStream out=new FileOutputStream(stage)){out.write(bytes);}
            if(!stage.renameTo(dest)&&!dest.isFile())throw new IOException("Image commit failed");}finally{stage.delete();}}
        return new Item("content://"+c.getPackageName()+".images/imports/"+filename,L.pick("收藏图片.","Image.")+ext,opt.outMimeType);
    }
    static void copy(InputStream in,OutputStream out)throws IOException{byte[] b=new byte[65536];int n;while((n=in.read(b))>=0)if(n>0)out.write(b,0,n);}
}

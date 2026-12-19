package app.framecut;

import android.app.*;
import android.content.*;
import android.graphics.*;
import android.media.*;
import android.net.Uri;
import android.os.*;
import android.provider.*;
import android.widget.*;
import java.io.*;
import java.nio.ByteBuffer;
import java.util.*;
import java.util.concurrent.atomic.AtomicBoolean;

final class MobileRecording {
    interface Done {void finish(Uri file,String message);}
    private final Context context;private final Rect area,screen;private final boolean gif;
    private final ProjectionFrames projection;private final Done done;private final Handler main=new Handler(Looper.getMainLooper());
    private final HandlerThread thread=new HandlerThread("framecut-region");private Handler worker;private ImageReader reader;
    private Bitmap bitmap,scratch;private Canvas output;private int[] pixels;private ByteBuffer packed;private File temp;private GifFile animation;private MobileVideo video;
    private final RecordingGuide guide;
    private final Rect source=new Rect(),candidate=new Rect(),destination=new Rect();
    private Image retained;
    private final Paint scalePaint=new Paint(Paint.FILTER_BITMAP_FLAG);
    private long start=-1,waiting,limit;private String captureWarning;private int count;private long previousVideo=-1000;private volatile boolean stopping;private boolean ended;private String ext;
    MobileRecording(Context c,ProjectionFrames proj,Rect display,Rect crop,boolean gif,RecordingGuide guide,Done done){
        this.guide=guide;
        context=c.getApplicationContext();projection=proj;screen=new Rect(display);area=new Rect(crop);this.gif=gif;this.done=done;
        if(!new Rect(0,0,display.width(),display.height()).contains(area)||area.isEmpty())throw new IllegalArgumentException(L.pick("选区已失效","Selection no longer valid"));
        limit=Library.prefs(c).getInt(gif?"gifMinutes":"videoMinutes",gif?5:30)*60000L;
    }
    void start(int density){
        thread.start();worker=new Handler(thread.getLooper());
        try{
            reader=ImageReader.newInstance(screen.width(),screen.height(),PixelFormat.RGBA_8888,3);
            projection.recordSurface(reader.getSurface(),screen.width(),screen.height(),density);
            waiting=SystemClock.elapsedRealtime();worker.post(this::tick);
        }catch(RuntimeException e){if(reader!=null)reader.close();thread.quitSafely();throw e;}
    }
    void stop(){
        if(stopping)return;stopping=true;projection.stopRecordingSurface();worker.post(()->end(null));
    }
    private void tick(){
        if(ended||stopping)return;
        try{
            boolean update=false;
            try{
                Image image=reader.acquireLatestImage();
                if(image!=null){if(retained!=null)retained.close();retained=image;}
                // A static app may not generate a new projection buffer just because an overlay moved.
                if(retained!=null && (image!=null||guide.requestedDifferentFrom(source)))update=read(retained,image!=null);
            }
            catch(RuntimeException|IOException e){
                if(count==0)throw e;captureWarning=L.pick("取帧中断，已保存已有画面","Capture interrupted; existing frames saved");end(null);return;
            }
            long now=SystemClock.elapsedRealtime();
            if(bitmap==null){if(now-waiting>3500)throw new IOException(L.pick("系统没有提供画面，请重新授权","No screen frame. Request consent again."));worker.postDelayed(this::tick,35);return;}
            if(start<0){prepare();start=now;}
            long ms=now-start;
            if(limit>0&&ms>=limit){end(null);return;}
            if(gif){if(update||count==0)animation.frame(pixels,ms);else animation.hold(ms);}
            else if(update||ms-previousVideo>=800||count==0)try{video.frame(bitmap,pixels,ms*1000);previousVideo=ms;}
            catch(Exception first){if(count!=0||!"mp4".equals(ext))throw first;
                video.close();video=new MjpegVideo(temp,area.width(),area.height());ext="mkv";video.frame(bitmap,pixels,ms*1000);}
            count++;
            long interval=gif?100:67;long target=start+((SystemClock.elapsedRealtime()-start)/interval+1)*interval;
            worker.postDelayed(this::tick,Math.max(1,target-SystemClock.elapsedRealtime()));
        }catch(Exception|OutOfMemoryError e){end(e);}
    }
    private boolean read(Image img,boolean fresh)throws IOException{
        Image.Plane plane=img.getPlanes()[0];if(plane.getPixelStride()!=4)throw new IOException(L.pick("设备不支持 RGBA 取帧","Unsupported screen pixel format"));
        int w=area.width(),h=area.height(),stride=plane.getRowStride();
        boolean warmingUp=bitmap==null && SystemClock.elapsedRealtime()-waiting<500;
        ByteBuffer buffer=plane.getBuffer();if(!guide.source(buffer,stride,candidate,warmingUp)||(!fresh&&candidate.equals(source)))return false;
        source.set(candidate);
        if(bitmap==null){bitmap=Bitmap.createBitmap(w,h,Bitmap.Config.ARGB_8888);output=new Canvas(bitmap);pixels=new int[Math.multiplyExact(w,h)];}
        int sw=source.width(),sh=source.height(),bytes=Math.multiplyExact(Math.multiplyExact(sw,sh),4);
        if(packed==null || packed.capacity()<bytes){
            long max=(long)screen.width()*screen.height()*4;
            int capacity=(int)Math.min(max,Math.max(bytes,packed==null?bytes:packed.capacity()*1.5));
            packed=ByteBuffer.allocateDirect(capacity);
        }
        int origin=buffer.position(),max=buffer.limit();packed.clear();
        try{for(int y=0;y<sh;y++){
                int row=origin+(source.top+y)*stride+source.left*4;
                buffer.limit(max);buffer.position(row);buffer.limit(row+sw*4);packed.put(buffer);
        }}finally{buffer.limit(max);buffer.position(origin);}
        packed.flip();
        if(sw==w&&sh==h){bitmap.copyPixelsFromBuffer(packed);destination.set(0,0,w,h);}
        else{
            if(scratch==null || scratch.getAllocationByteCount()<bytes){
                if(scratch!=null)scratch.recycle();
                int rows=Math.min(screen.height(),(int)((packed.capacity()/4L+screen.width()-1)/screen.width()));
                scratch=Bitmap.createBitmap(screen.width(),rows,Bitmap.Config.ARGB_8888);
            }
            if(scratch.getWidth()!=sw||scratch.getHeight()!=sh)scratch.reconfigure(sw,sh,Bitmap.Config.ARGB_8888);
            scratch.copyPixelsFromBuffer(packed);
            double scale=Math.min(w/(double)sw,h/(double)sh);
            int dw=Math.max(1,(int)Math.round(sw*scale)),dh=Math.max(1,(int)Math.round(sh*scale));
            int left=(w-dw)/2,top=(h-dh)/2;
            if(destination.width()!=dw||destination.height()!=dh){
                if(dw<w||dh<h)output.drawColor(Color.BLACK);
                destination.set(left,top,left+dw,top+dh);
            }
            output.drawBitmap(scratch,null,destination,scalePaint);
        }
        bitmap.getPixels(pixels,0,w,0,0,w,h);return true;
    }
    private void prepare()throws Exception{
        temp=PendingRecordings.create(context);int w=area.width(),h=area.height();
        if(gif){ext="gif";animation=new GifFile(temp,w,h);return;}
        if((w&1)==0&&(h&1)==0)try{video=new AvcVideo(temp,w,h);ext="mp4";return;}catch(Exception ignored){}
        video=new MjpegVideo(temp,w,h);ext="mkv";
    }
    private void end(Throwable problem){
        if(ended)return;ended=true;stopping=true;
        main.post(projection::stopRecordingSurface);
        Uri result=null;String detail=null;
        try{
            long ms=start<0?0:Math.max(1,SystemClock.elapsedRealtime()-start);if(limit>0)ms=Math.min(ms,limit);
            if(problem!=null)throw new IOException(problem.getMessage(),problem);
            if(count==0)throw new IOException(L.pick("没有可保存的画面","No captured frames"));
            if(animation!=null){animation.finish(ms);animation.close();animation=null;}
            if(video!=null){video.finish(ms*1000);video.close();video=null;}
            File complete=temp;temp=null; // From here on, only the outbox can remove the completed recording.
            PendingRecordings.Result saved=PendingRecordings.complete(context,complete,ext);
            result=saved.uri;detail=saved.message;
            if(captureWarning!=null&&result!=null)detail=captureWarning;
        }catch(Exception|OutOfMemoryError e){detail=L.pick("录制未完成：","Recording incomplete: ")+(e.getMessage()==null?L.pick("设备编码失败","Encoder failed"):e.getMessage());}
        finally{
            try{if(video!=null)video.close();if(animation!=null)animation.close();}catch(Exception ignored){}
            if(retained!=null)retained.close();if(reader!=null)reader.close();if(bitmap!=null)bitmap.recycle();if(scratch!=null)scratch.recycle();if(temp!=null)temp.delete();thread.quitSafely();
        }
        final Uri uri=result;final String message=detail;main.post(()->done.finish(uri,message));
    }
    static Uri output(Context c,String name,String mime,boolean videos,String tree)throws IOException{
        String dir=tree==null?"":Library.prefs(c).getString(tree,"");
        if(!dir.isEmpty()){
            Uri picked=Uri.parse(dir);Uri parent=DocumentsContract.buildDocumentUriUsingTree(picked,DocumentsContract.getTreeDocumentId(picked));
            Uri file=DocumentsContract.createDocument(c.getContentResolver(),parent,mime,name);
            if(file==null)throw new IOException(L.pick("所选目录无法创建文件","Cannot create a file in this folder"));return file;
        }
        ContentValues cv=new ContentValues();cv.put("_display_name",name);cv.put("mime_type",mime);
        cv.put("relative_path",(videos?Environment.DIRECTORY_MOVIES:Environment.DIRECTORY_PICTURES)+"/FrameCut");cv.put("is_pending",1);
        Uri uri=c.getContentResolver().insert(videos?MediaStore.Video.Media.EXTERNAL_CONTENT_URI:MediaStore.Images.Media.EXTERNAL_CONTENT_URI,cv);
        if(uri==null)throw new IOException(L.pick("媒体库无法创建文件","Media library could not create the file"));return uri;
    }
    static void ready(Context c,Uri uri){if("media".equals(uri.getAuthority())){ContentValues cv=new ContentValues();cv.put("is_pending",0);if(c.getContentResolver().update(uri,cv,null,null)!=1)throw new IllegalStateException(L.pick("无法发布媒体文件","Cannot publish the media file"));}}
    static PendingRecordings.Result publish(Context c,File f,String ext,boolean album)throws IOException{
        boolean gif="gif".equals(ext);String mime=gif?"image/gif":"mp4".equals(ext)?"video/mp4":"video/x-matroska";
        String name=f.getName();
        Uri uri=output(c,name,mime,!gif,album?null:(gif?"gifTree":"videoTree"));boolean ok=false;
        try{try(InputStream in=new FileInputStream(f);OutputStream out=c.getContentResolver().openOutputStream(uri)){
                if(out==null)throw new IOException(L.pick("无法写入保存位置","Cannot write to this location"));Library.copy(in,out);}
            ready(c,uri);ok=true;
        }finally{if(!ok)try{c.getContentResolver().delete(uri,null,null);}catch(RuntimeException ignored){}}
        String message=L.pick("已保存","Saved");
        if(Library.prefs(c).getBoolean("autoFav",true))try{
            Library.change(c,new Library.Item(uri.toString(),name,mime),true);
            message=L.pick("已保存并收藏","Saved and favorited");
        }catch(RuntimeException|OutOfMemoryError ignored){
            message=L.pick("文件已保存，自动收藏失败","Saved, but could not favorite");
        }
        return new PendingRecordings.Result(uri,message);
    }
    static void clipDialog(Activity a,Library.Item source){
        LinearLayout panel=Ui.stack(a);EditText from=new EditText(a),to=new EditText(a);
        from.setInputType(8194);to.setInputType(8194);from.setHint(L.pick("开始秒数","Start (seconds)"));to.setHint(L.pick("结束秒数","End (seconds)"));from.setText("0");panel.addView(from);panel.addView(to);
        AlertDialog d=new AlertDialog.Builder(a).setTitle(L.pick("导出 GIF · 起止秒数","Export GIF · start and end in seconds")).setView(panel).setPositiveButton(L.pick("导出","Export"),null).setNegativeButton(L.pick("取消","Cancel"),null).create();
        d.setOnShowListener(x->d.getButton(-1).setOnClickListener(v->{
            try{double start=Double.parseDouble(from.getText().toString());double end=to.length()==0?-1:Double.parseDouble(to.getText().toString());
                if(!Double.isFinite(start)||!Double.isFinite(end)||start<0||(end!=-1&&end<=start))throw new NumberFormatException();
                d.dismiss();AtomicBoolean stop=new AtomicBoolean();ProgressDialog progress=new ProgressDialog(a);progress.setMessage(L.pick("正在导出 GIF…","Exporting GIF…"));progress.setCancelable(true);progress.setOnCancelListener(z->stop.set(true));progress.show();
                new Thread(()->{String message;File tmp=null;
                    try(MjpegFrames mjpeg=(source.name.toLowerCase(java.util.Locale.ROOT).endsWith(".mkv")||source.type.equals("video/x-matroska"))?MjpegFrames.open(a,source.uri()):null;
                        MediaMetadataRetriever media=new MediaMetadataRetriever()){
                        if(mjpeg==null)media.setDataSource(a,source.uri());
                        long duration=mjpeg!=null?mjpeg.duration:Long.parseLong(media.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION));
                        long begin=(long)(start*1000),finish=end==-1?duration:Math.min(duration,(long)(end*1000));
                        long max=Library.prefs(a).getInt("gifMinutes",5)*60000L;
                        if(finish<=begin||max>0&&finish-begin>max)throw new IOException(L.pick("选段为空或超过上限","Empty clip or exceeds the time limit"));
                        tmp=PendingRecordings.create(a);GifFile gif=null;
                        try{int[] pixels=null;
                            for(long time=begin;time<finish;time+=100){if(stop.get()||a.isDestroyed())throw new IOException(L.pick("已取消","Cancelled"));
                                Bitmap b=mjpeg!=null?mjpeg.frame(time):media.getFrameAtTime(time*1000,MediaMetadataRetriever.OPTION_CLOSEST);
                                if(b==null)throw new IOException(L.pick("此手机无法解码这段视频","This device cannot decode the video"));
                                try{if(gif==null){gif=new GifFile(tmp,b.getWidth(),b.getHeight());pixels=new int[b.getWidth()*b.getHeight()];}
                                    b.getPixels(pixels,0,b.getWidth(),0,0,b.getWidth(),b.getHeight());gif.frame(pixels,time-begin);}finally{b.recycle();}
                            }gif.finish(finish-begin);
                        }finally{if(gif!=null)gif.close();}
                        if(stop.get())throw new IOException(L.pick("已取消","Cancelled"));
                        File complete=tmp;tmp=null;
                        message=PendingRecordings.complete(a,complete,"gif").message;
                    }catch(Exception|OutOfMemoryError e){message=L.pick("导出未完成：","Export incomplete: ")+e.getMessage();}
                    finally{if(tmp!=null)tmp.delete();}
                    String result=message;a.runOnUiThread(()->{if(!a.isDestroyed()){progress.dismiss();Library.toast(a,result);}});
                },"framecut-clip").start();
            }catch(NumberFormatException e){to.setError(L.pick("请输入有效的起止秒数","Enter valid start and end times"));}
        }));d.show();
    }
}

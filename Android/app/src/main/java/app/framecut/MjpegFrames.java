package app.framecut;

import android.content.*;
import android.graphics.*;
import android.net.Uri;
import android.os.ParcelFileDescriptor;
import java.io.*;
import java.nio.ByteBuffer;
import java.nio.channels.FileChannel;
import java.util.*;

/** Seekable reader for FrameCut's odd-size MJPEG fallback (also accepts our Windows files). */
final class MjpegFrames implements Closeable {
    final ParcelFileDescriptor.AutoCloseInputStream stream;
    final FileChannel f;final ByteBuffer buf=ByteBuffer.allocate(8);
    int width,height;long duration;boolean ours,jpeg;
    private static final class Span{long time,pos,end;Span(long t,long p,long e){time=t;pos=p;end=e;}}
    final ArrayList<Span> clusters=new ArrayList<>(),frames=new ArrayList<>();int cached=-1;
    private MjpegFrames(ParcelFileDescriptor fd){stream=new ParcelFileDescriptor.AutoCloseInputStream(fd);f=stream.getChannel();}
    static MjpegFrames open(Context c,Uri uri)throws IOException{
        ParcelFileDescriptor fd=c.getContentResolver().openFileDescriptor(uri,"r");if(fd==null)return null;
        MjpegFrames r=new MjpegFrames(fd);boolean ok=false;
        try{
            r.parse(r.f.size(),0);ok=r.ours&&r.jpeg&&r.duration>0&&r.width>0&&r.height>0&&!r.clusters.isEmpty();return ok?r:null;
        }catch(IOException|RuntimeException e){return null;}finally{if(!ok)r.close();}
    }
    private long big(int n)throws IOException{if(n<0||n>8)throw new IOException();buf.clear();buf.limit(n);read(buf);buf.flip();long a=0;
        while(buf.hasRemaining())a=(a<<8)|(buf.get()&255);return a;}
    private void read(ByteBuffer dst)throws IOException{while(dst.hasRemaining())if(f.read(dst)<=0)throw new EOFException();}
    private long vint(boolean id)throws IOException{int first=(int)big(1),mask=128,n=1;while(mask!=0&&(first&mask)==0){mask>>=1;n++;}
        if(mask==0||id&&n>4)throw new IOException();long v=id?first:first-mask;for(int i=1;i<n;i++)v=(v<<8)|big(1);
        return !id&&v==(1L<<(n*7))-1?-1:v;}
    private void parse(long limit,int depth)throws IOException{
        if(depth>5)throw new IOException();
        while(f.position()<limit){int id=(int)vint(true);long len=vint(false),start=f.position();if(len<0&&id!=0x18538067||len>limit-start)throw new IOException();
            long end=len<0?limit:start+len;
            switch(id){
                case 0x18538067:case 0x1549a966:case 0x1654ae6b:case 0xae:case 0xe0:parse(end,depth+1);break;
                case 0x4d80:case 0x86:if(len>=0&&len<128){byte[] bytes=new byte[(int)len];read(ByteBuffer.wrap(bytes));
                    String s=new String(bytes,java.nio.charset.StandardCharsets.US_ASCII);if(id==0x4d80)ours="FrameCut".equals(s);else jpeg="V_MJPEG".equals(s);}break;
                case 0x4489:if(len==8)duration=(long)Double.longBitsToDouble(big(8));break;
                case 0xb0:width=(int)big((int)len);break;case 0xba:height=(int)big((int)len);break;
                case 0x1f43b675:
                    if(!ours||!jpeg)throw new IOException();if(vint(true)!=0xe7)throw new IOException();
                    long t=big((int)vint(false));clusters.add(new Span(t,f.position(),end));break;
            }
            f.position(end);
        }
    }
    private static int index(ArrayList<Span> v,long t){int a=0,b=v.size();while(a+1<b){int m=(a+b)/2;if(v.get(m).time<=t)a=m;else b=m;}return a;}
    Bitmap frame(long ms)throws IOException{
        int ix=index(clusters,ms);if(ix!=cached){Span cluster=clusters.get(ix);frames.clear();f.position(cluster.pos);
            while(f.position()<cluster.end){long id=vint(true),length=vint(false),p=f.position();if(length<0||length>cluster.end-p)throw new IOException();
                long end=p+length;
                if(id==0xa3&&length>4&&big(1)==0x81){long t=cluster.time+(short)big(2);if((big(1)&6)!=0)throw new IOException();
                    frames.add(new Span(t,f.position(),end));}f.position(end);}
            if(frames.isEmpty())throw new IOException();cached=ix;
        }
        Span b=frames.get(index(frames,ms));if(b.end-b.pos>96*1024*1024L)throw new IOException(L.pick("帧过大","Frame too large"));
        byte[] data=new byte[(int)(b.end-b.pos)];f.position(b.pos);read(ByteBuffer.wrap(data));
        Bitmap result=BitmapFactory.decodeByteArray(data,0,data.length);
        if(result==null||result.getWidth()!=width||result.getHeight()!=height)throw new IOException(L.pick("视频帧损坏","Invalid video frame"));return result;
    }
    public void close()throws IOException{stream.close();}
}

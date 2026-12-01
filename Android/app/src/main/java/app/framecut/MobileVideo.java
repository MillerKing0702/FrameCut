package app.framecut;

import android.graphics.Bitmap;
import android.media.*;
import java.io.*;
import java.nio.ByteBuffer;
import java.util.ArrayList;

interface MobileVideo extends Closeable {
    void frame(Bitmap image,int[] pixels,long us)throws Exception;
    void finish(long us)throws Exception;
}

final class AvcVideo implements MobileVideo {
    private MediaCodec codec;private MediaMuxer mux;
    private int track=-1;private final int width,height;
    private final byte[] y,u,v;private final MediaCodec.BufferInfo info=new MediaCodec.BufferInfo();
    AvcVideo(File file,int w,int h)throws Exception{
        width=w;height=h;y=new byte[w*h];u=new byte[w*h/4];v=new byte[u.length];
        try{
            MediaFormat fmt=MediaFormat.createVideoFormat("video/avc",w,h);
            fmt.setInteger(MediaFormat.KEY_COLOR_FORMAT,MediaCodecInfo.CodecCapabilities.COLOR_FormatYUV420Flexible);
            fmt.setInteger(MediaFormat.KEY_BIT_RATE,(int)Math.max(400000,Math.min(30000000L,(long)w*h*3)));
            fmt.setInteger(MediaFormat.KEY_FRAME_RATE,15);fmt.setInteger(MediaFormat.KEY_I_FRAME_INTERVAL,2);
            String id=new MediaCodecList(MediaCodecList.REGULAR_CODECS).findEncoderForFormat(fmt);
            if(id==null)throw new IOException(L.pick("没有适合选区的 AVC 编码器","No AVC encoder supports this area"));
            codec=MediaCodec.createByCodecName(id);codec.configure(fmt,null,null,MediaCodec.CONFIGURE_FLAG_ENCODE);codec.start();
            mux=new MediaMuxer(file.getAbsolutePath(),MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4);
        }catch(Exception e){close();throw e;}
    }
    private int input()throws IOException{
        for(int n=0;n<120;n++){int i=codec.dequeueInputBuffer(10000);if(i>=0)return i;drain(false);}
        throw new IOException(L.pick("视频编码器无响应","Video encoder did not respond"));
    }
    private static void plane(Image.Plane p,byte[] src,int w,int h){
        ByteBuffer dst=p.getBuffer();int offset=dst.position(),stride=p.getRowStride(),step=p.getPixelStride();
        for(int r=0;r<h;r++){int start=offset+r*stride;if(step==1){dst.position(start);dst.put(src,r*w,w);}
            else for(int x=0;x<w;x++)dst.put(start+x*step,src[r*w+x]);}
    }
    public void frame(Bitmap image,int[] pixels,long us)throws Exception{
        int i=input();
        for(int row=0,p=0,c=0;row<height;row++)for(int x=0;x<width;x++,p++){
            int value=pixels[p],r=(value>>16)&255,g=(value>>8)&255,b=value&255;
            y[p]=(byte)(((66*r+129*g+25*b+128)>>8)+16);
            if((row&1)==0&&(x&1)==0){u[c]=(byte)(((-38*r-74*g+112*b+128)>>8)+128);v[c++]=(byte)(((112*r-94*g-18*b+128)>>8)+128);}
        }
        try(Image target=codec.getInputImage(i)){
            if(target==null)throw new IOException(L.pick("AVC 编码器不接受图像输入","The video encoder cannot accept image frames"));
            Image.Plane[] p=target.getPlanes();plane(p[0],y,width,height);plane(p[1],u,width/2,height/2);plane(p[2],v,width/2,height/2);
        }
        codec.queueInputBuffer(i,0,y.length+u.length+v.length,us,0);drain(false);
    }
    private void drain(boolean eos)throws IOException{
        int waits=0;while(true){int i=codec.dequeueOutputBuffer(info,eos?10000:0);
            if(i==MediaCodec.INFO_TRY_AGAIN_LATER){if(!eos)return;if(++waits>250)throw new IOException(L.pick("视频收尾超时","Timed out finishing video"));continue;}
            if(i==MediaCodec.INFO_OUTPUT_FORMAT_CHANGED){track=mux.addTrack(codec.getOutputFormat());mux.start();continue;}
            if(i<0)continue;
            boolean end=(info.flags&MediaCodec.BUFFER_FLAG_END_OF_STREAM)!=0;
            try{if(info.size>0&&(info.flags&MediaCodec.BUFFER_FLAG_CODEC_CONFIG)==0&&track>=0){
                ByteBuffer b=codec.getOutputBuffer(i);b.position(info.offset);b.limit(info.offset+info.size);mux.writeSampleData(track,b,info);
            }}finally{codec.releaseOutputBuffer(i,false);}
            if(end)return;
        }
    }
    public void finish(long us)throws Exception{codec.queueInputBuffer(input(),0,0,us,MediaCodec.BUFFER_FLAG_END_OF_STREAM);drain(true);if(track<0)throw new IOException(L.pick("没有视频帧","No video frames"));info.set(0,0,us,MediaCodec.BUFFER_FLAG_END_OF_STREAM);mux.writeSampleData(track,ByteBuffer.allocate(0),info);mux.stop();}
    public void close(){if(codec!=null){try{codec.stop();}catch(Exception ignored){}codec.release();codec=null;}if(mux!=null){try{mux.release();}catch(RuntimeException ignored){}mux=null;}}
}

final class MjpegVideo implements MobileVideo {
    private final RandomAccessFile f;private final ByteArrayOutputStream jpeg=new ByteArrayOutputStream();
    private long duration,cluster=-1,base;
    MjpegVideo(File target,int w,int h)throws IOException{
        f=new RandomAccessFile(target,"rw");f.setLength(0);
        long e=master(0x1a45dfa3);number(0x4286,1);number(0x42f7,1);number(0x42f2,4);number(0x42f3,8);text(0x4282,"matroska");number(0x4287,4);number(0x4285,2);end(e);
        id(0x18538067);f.writeLong(0x01ffffffffffffffL);
        long info=master(0x1549a966);number(0x2ad7b1,1000000);text(0x4d80,"FrameCut");text(0x5741,"FrameCut");
        id(0x4489);len(8);duration=f.getFilePointer();f.writeDouble(0);end(info);
        long tracks=master(0x1654ae6b),tr=master(0xae);number(0xd7,1);number(0x73c5,1);number(0x83,1);text(0x86,"V_MJPEG");number(0x23e383,66666667);
        long video=master(0xe0);number(0xb0,w);number(0xba,h);end(video);end(tr);end(tracks);
    }
    private void put(long v,int n)throws IOException{for(int i=n-1;i>=0;i--)f.write((int)(v>>(8*i)));}
    private void id(int i)throws IOException{put(i,i>0xffffff?4:i>0xffff?3:i>255?2:1);}
    private void len(long n)throws IOException{int k=1;while(n>=(1L<<(7*k))-1)k++;put(n|(1L<<(7*k)),k);}
    private long master(int i)throws IOException{id(i);long p=f.getFilePointer();f.writeLong(1L<<56);return p;}
    private void end(long p)throws IOException{long q=f.getFilePointer();f.seek(p);f.writeLong((1L<<56)|(q-p-8));f.seek(q);}
    private void number(int i,long v)throws IOException{id(i);int n=1;while(n<8&&v>=(1L<<(8*n)))n++;len(n);put(v,n);}
    private void text(int i,String s)throws IOException{id(i);len(s.length());f.writeBytes(s);}
    public void frame(Bitmap image,int[] pixels,long us)throws IOException{
        long ms=us/1000;if(cluster<0||ms-base>=10000){if(cluster>=0)end(cluster);cluster=master(0x1f43b675);base=ms;number(0xe7,ms);}
        jpeg.reset();if(!image.compress(Bitmap.CompressFormat.JPEG,82,jpeg))throw new IOException(L.pick("JPEG 编码失败","JPEG encoding failed"));
        id(0xa3);len(4L+jpeg.size());f.write(0x81);f.writeShort((int)(ms-base));f.write(0x80);jpeg.writeTo(new OutputStream(){
            public void write(int b)throws IOException{f.write(b);}public void write(byte[] b,int off,int len)throws IOException{f.write(b,off,len);}
        });
    }
    public void finish(long us)throws IOException{if(cluster>=0)end(cluster);f.seek(duration);f.writeDouble(us/1000.0);}
    public void close()throws IOException{f.close();}
}

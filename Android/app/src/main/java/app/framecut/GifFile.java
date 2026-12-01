package app.framecut;

import java.io.*;
import java.util.Arrays;

/** Streaming GIF89a, a fixed 256-color RGB palette and bounded LZW dictionary. */
final class GifFile implements Closeable {
    private final RandomAccessFile out;
    private final int w,h;
    private final byte[] old,indices,block=new byte[255];
    private final int[] keys=new int[8192],codes=new int[8192];
    private int used,bits,bitCount;
    private long delayPos=-1,startCs;
    GifFile(File f,int w,int h)throws IOException{
        if(w<1||h<1||w>65535||h>65535)throw new IOException(L.pick("GIF 尺寸不受支持","Unsupported GIF dimensions"));
        this.w=w;this.h=h;old=new byte[Math.multiplyExact(w,h)];indices=new byte[old.length];
        out=new RandomAccessFile(f,"rw");out.setLength(0);out.writeBytes("GIF89a");word(w);word(h);out.write(0xf7);word(0);
        for(int i=0;i<256;i++){out.write((i>>5)*255/7);out.write(((i>>2)&7)*255/7);out.write((i&3)*255/3);}
        out.write(new byte[]{0x21,(byte)0xff,11});out.writeBytes("NETSCAPE2.0");out.write(new byte[]{3,1,0,0,0});
    }
    private void word(int n)throws IOException{out.write(n);out.write(n>>8);}
    private void header(int l,int t,int width,int height)throws IOException{
        out.write(new byte[]{0x21,(byte)0xf9,4,4});delayPos=out.getFilePointer();word(1);word(0);
        out.write(0x2c);word(l);word(t);word(width);word(height);out.write(0);out.write(8);
    }
    void hold(long millis)throws IOException{
        long cs=(millis+5)/10;
        if(delayPos<0||cs-startCs<500)return;
        delay(cs);header(0,0,1,1);startCs=cs;bits=bitCount=used=0;
        code(256,9);code(old[0]&255,9);code(257,9);
        if(bitCount>0)put(bits);flushBlock();out.write(0);
    }
    private void delay(long cs)throws IOException{
        if(delayPos<0)return;long pos=out.getFilePointer();out.seek(delayPos);word((int)Math.max(1,Math.min(65535,cs-startCs)));out.seek(pos);
    }
    void frame(int[] argb,long millis)throws IOException{
        long cs=(millis+5)/10;
        int l=w,t=h,r=-1,b=-1;
        for(int y=0,p=0;y<h;y++)for(int x=0;x<w;x++,p++){
            int c=argb[p];byte n=(byte)(((c>>16)&0xe0)|((c>>11)&0x1c)|((c>>6)&3));indices[p]=n;
            if(n!=old[p]){l=Math.min(l,x);r=Math.max(r,x);t=Math.min(t,y);b=y;}
        }
        if(delayPos<0){l=t=0;r=w-1;b=h-1;cs=0;}
        else if(r<l){if(cs-startCs<500)return;l=t=r=b=0;}
        delay(cs);header(l,t,r-l+1,b-t+1);startCs=cs;
        Arrays.fill(keys,-1);int next=258,width=9,prefix=-1;bits=bitCount=used=0;code(256,width);
        for(int y=t;y<=b;y++)for(int x=l;x<=r;x++){
            int p=y*w+x,k=indices[p]&255;old[p]=indices[p];
            if(prefix<0){prefix=k;continue;}
            int key=(prefix<<8)|k,slot=((key*0x9e3779b9)>>>19)&8191;
            while(keys[slot]!=-1&&keys[slot]!=key)slot=(slot+1)&8191;
            if(keys[slot]==key){prefix=codes[slot];continue;}
            code(prefix,width);
            if(next==(1<<width)&&width<12)width++;
            if(next<4096){keys[slot]=key;codes[slot]=next++;}
            else{code(256,width);Arrays.fill(keys,-1);next=258;width=9;}
            prefix=k;
        }
        code(prefix,width);if(next==(1<<width)&&width<12)width++;code(257,width);
        if(bitCount>0)put(bits);flushBlock();out.write(0);
    }
    private void code(int value,int width)throws IOException{
        bits|=value<<bitCount;bitCount+=width;while(bitCount>=8){put(bits);bits>>>=8;bitCount-=8;}
    }
    private void put(int value)throws IOException{block[used++]=(byte)value;if(used==255)flushBlock();}
    private void flushBlock()throws IOException{if(used>0){out.write(used);out.write(block,0,used);used=0;}}
    void finish(long ms)throws IOException{delay((ms+5)/10);out.write(0x3b);}
    public void close()throws IOException{out.close();}
}

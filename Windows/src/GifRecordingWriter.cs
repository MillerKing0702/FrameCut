using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace FrameCutDesktop
{
    // Encode one change at a time. No WPF/GDI animation frame collection accumulates over a long recording.
    internal sealed class GifRecordingWriter : IRecordingWriter
    {
        private readonly BinaryWriter output;
        private readonly Size size;
        private IntPtr previous;
        private byte[] pending;
        private int left,top;
        private long firstTick,lastTick;
        private bool started,finished;
        internal GifRecordingWriter(Stream stream,Size size){
            if(size.Width>65535||size.Height>65535)throw new ArgumentOutOfRangeException("size");
            this.size=size;output=new BinaryWriter(stream,Encoding.ASCII,true);
            output.Write(Encoding.ASCII.GetBytes("GIF89a"));Word(size.Width);Word(size.Height);
            output.Write(new byte[]{0xf0,0,0,0,0,0,255,255,255,0x21,0xff,11});
            output.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));output.Write(new byte[]{3,1,0,0,0});
            previous=Marshal.AllocHGlobal(checked(size.Width*size.Height*4));
        }
        private void Word(int n){output.Write((ushort)n);}
        private Rectangle Changed(RegionFrames frame){
            int stride=size.Width*4;
            if(!started)return new Rectangle(Point.Empty,size);
            if(RegionFrames.memcmp(frame.Pixels,previous,(UIntPtr)(uint)frame.Bytes)==0)return Rectangle.Empty;
            int minX=size.Width,maxX=0,minY=size.Height,maxY=0;
            for(int y=0;y<size.Height;y++){
                IntPtr a=IntPtr.Add(frame.Pixels,y*stride), b=IntPtr.Add(previous,y*stride);
                if(RegionFrames.memcmp(a,b,(UIntPtr)(uint)stride)==0)continue;
                minY=Math.Min(minY,y);maxY=y+1;
                int x=0;
                while(x<minX){
                    int count=Math.Min(32,minX-x);
                    if(RegionFrames.memcmp(IntPtr.Add(a,x*4),IntPtr.Add(b,x*4),(UIntPtr)(uint)(count*4))!=0){minX=x;break;}
                    x+=count;
                }
                x=size.Width;
                while(x>maxX){
                    int count=Math.Min(32,x-maxX);
                    if(RegionFrames.memcmp(IntPtr.Add(a,(x-count)*4),IntPtr.Add(b,(x-count)*4),(UIntPtr)(uint)(count*4))!=0){maxX=x;break;}
                    x-=count;
                }
                RegionFrames.Copy(b,a,(UIntPtr)(uint)stride);
            }
            return Rectangle.FromLTRB(minX,minY,maxX,maxY);
        }
        public void Write(RegionFrames frame,long start,long duration){
            Rectangle change=Changed(frame);
            if(!change.IsEmpty){
                FlushPending();
                using(var encoded=new MemoryStream()){
                    if(change.Size==size)frame.Image.Save(encoded,ImageFormat.Gif);
                    else using(var part=frame.Image.Clone(change,PixelFormat.Format24bppRgb))part.Save(encoded,ImageFormat.Gif);
                    pending=encoded.ToArray();
                }
                if(!started)RegionFrames.Copy(previous,frame.Pixels,(UIntPtr)(uint)frame.Bytes);
                started=true;left=change.Left;top=change.Top;firstTick=start;
            }
            lastTick=start+duration;
            // Keep static footage compact and progressively written, even when a screen sits still for hours.
            if(lastTick-firstTick>=TimeSpan.TicksPerSecond*5)FlushPending();
        }
        private void Control(int delay,bool transparent){
            output.Write(new byte[]{0x21,0xf9,4,(byte)(transparent?5:4)});Word(delay);output.Write((ushort)0);
        }
        private void NoChange(int delay){
            Control(delay,true);output.Write((byte)0x2c);Word(0);Word(0);Word(1);Word(1);
            output.Write(new byte[]{0,2,2,0x44,0x01,0});
        }
        private void ImageBlock(byte[] gif,int delay){
            // Convert the single image's global palette to a local palette in the animation.
            int flags=gif[10],palette=13,colors=(flags&0x80)!=0 ? 3*(2<<(flags&7)):0;
            int pos=13+colors;
            while(pos<gif.Length && gif[pos]==0x21){
                pos+=2;while(gif[pos]!=0)pos+=1+gif[pos];pos++;
            }
            if(pos+10>=gif.Length||gif[pos]!=0x2c)throw new InvalidDataException("GIF encoder returned no image.");
            int local=gif[pos+9],data=pos+10;
            if((local&0x80)!=0){flags=local;palette=data;colors=3*(2<<(local&7));data+=colors;}
            if(colors==0)throw new InvalidDataException("GIF encoder returned no palette.");
            Control(delay,false);output.Write((byte)0x2c);Word(left);Word(top);
            output.Write(gif,pos+5,4);output.Write((byte)(0x80|(local&0x40)|(flags&7)));output.Write(gif,palette,colors);
            int end=data+1;while(gif[end]!=0)end+=1+gif[end];output.Write(gif,data,end-data+1);
        }
        private void FlushPending(){
            if(!started||lastTick<=firstTick)return;
            const long cs=TimeSpan.TicksPerMillisecond*10;
            long delay=(lastTick+cs/2)/cs-(firstTick+cs/2)/cs;
            if(delay<=0 && pending==null)return;
            int chunk=(int)Math.Min(65535,Math.Max(1,delay));
            if(pending!=null)ImageBlock(pending,chunk);else NoChange(chunk);
            delay-=chunk;while(delay>0){chunk=(int)Math.Min(65535,delay);NoChange(chunk);delay-=chunk;}
            pending=null;firstTick=lastTick;
        }
        public void Finish(){if(finished)return;FlushPending();output.Write((byte)0x3b);output.Flush();finished=true;}
        public void Dispose(){if(previous!=IntPtr.Zero){Marshal.FreeHGlobal(previous);previous=IntPtr.Zero;}output.Dispose();}
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;

namespace FrameCutDesktop
{
    // Read the exact-size V_MJPEG fallback written by MkvRecordingWriter. Windows' thumbnail provider
    // does not support this codec/container combination on all installations. Other MKVs use Windows.
    internal sealed class MjpegClip
    {
        private struct Element {internal uint Id;internal long Start,End;}
        private struct Interval {internal long Time,Start,End;}
        private readonly List<Interval> clusters=new List<Interval>(), frames=new List<Interval>();
        private int cached=-1;
        internal readonly string Path;
        internal Size Size {get;private set;}
        internal TimeSpan Duration {get;private set;}
        private bool own,codec;

        private MjpegClip(string path){Path=path;}
        private static int Byte(Stream s){int b=s.ReadByte();if(b<0)throw new EndOfStreamException();return b;}
        private static long Vint(Stream s,bool id,out bool unknown){
            int first=Byte(s),mask=128,n=1;
            while(mask>0 && (first&mask)==0){mask>>=1;n++;}
            if(mask==0 || (id&&n>4))throw new InvalidDataException("Invalid EBML header.");
            long value=id?first:first-mask;
            for(int i=1;i<n;i++)value=(value<<8)|((uint)Byte(s));
            unknown=!id && value==(1L<<(7*n))-1;return value;
        }
        private static Element Next(Stream s,long limit){
            bool ignored,unknown;uint id=(uint)Vint(s,true,out ignored);long len=Vint(s,false,out unknown);
            if(unknown && id!=0x18538067 || !unknown && len>limit-s.Position)throw new InvalidDataException("Invalid EBML length.");
            return new Element{Id=id,Start=s.Position,End=unknown?limit:s.Position+len};
        }
        private static ulong Number(Stream s,Element e){
            if(e.End-e.Start>8)throw new InvalidDataException();ulong n=0;
            while(s.Position<e.End)n=(n<<8)|(uint)Byte(s);return n;
        }
        private static string Text(Stream s,Element e){
            if(e.End-e.Start>128)return "";var bytes=new byte[(int)(e.End-e.Start)];
            ReadAll(s,bytes);return Encoding.ASCII.GetString(bytes);
        }
        private static void ReadAll(Stream s,byte[] bytes){
            int n=0;while(n<bytes.Length){int k=s.Read(bytes,n,bytes.Length-n);if(k==0)throw new EndOfStreamException();n+=k;}
        }
        internal static MjpegClip TryOpen(string path){
            var clip=new MjpegClip(path);
            try{using(var f=File.OpenRead(path)){
                while(f.Position<f.Length){
                    Element e=Next(f,f.Length);
                    if(e.Id==0x18538067){clip.Parse(f,e.End,0);break;}f.Position=e.End;
                }
            }}catch(InvalidDataException){return null;}catch(EndOfStreamException){return null;}
            return clip.own&&clip.codec&&clip.Size.Width>0&&clip.Size.Height>0&&clip.Duration>TimeSpan.Zero&&clip.clusters.Count>0?clip:null;
        }
        private void Parse(Stream f,long end,int depth){
            if(depth>5)throw new InvalidDataException();
            while(f.Position<end){
                var e=Next(f,end);
                switch(e.Id){
                case 0x1549a966:case 0x1654ae6b:case 0xae:case 0xe0:Parse(f,e.End,depth+1);break;
                case 0x4d80: own=Text(f,e)=="FrameCut";break;
                case 0x86:codec=Text(f,e)=="V_MJPEG";break;
                case 0x4489:
                    if(e.End-e.Start==8){
                        double ms=BitConverter.Int64BitsToDouble((long)Number(f,e));
                        if(ms>0&&ms<TimeSpan.MaxValue.TotalMilliseconds)Duration=TimeSpan.FromMilliseconds(ms);
                    }break;
                case 0xb0:Size=new Size(checked((int)Number(f,e)),Size.Height);break;
                case 0xba:Size=new Size(Size.Width,checked((int)Number(f,e)));break;
                case 0x1f43b675:
                    if(!own||!codec)return;
                    var time=Next(f,e.End);if(time.Id!=0xe7)throw new InvalidDataException();
                    clusters.Add(new Interval{Time=(long)Number(f,time),Start=time.End,End=e.End});break;
                }
                f.Position=e.End;
            }
        }
        private static int At(List<Interval> entries,long ms){
            int a=0,b=entries.Count;
            while(a+1<b){int m=a+(b-a)/2;if(entries[m].Time<=ms)a=m;else b=m;}return a;
        }
        internal void Render(Stream f,TimeSpan position,Graphics target){
            long ms=position.Ticks/10000;int index=At(clusters,ms);
            if(index!=cached){
                frames.Clear();var cluster=clusters[index];f.Position=cluster.Start;
                while(f.Position<cluster.End){
                    var block=Next(f,cluster.End);
                    if(block.Id==0xa3 && block.End-block.Start>4 && Byte(f)==0x81){
                        long tick=cluster.Time+(short)((Byte(f)<<8)|Byte(f));int flags=Byte(f);
                        if((flags&6)!=0)throw new InvalidDataException();
                        frames.Add(new Interval{Time=tick,Start=f.Position,End=block.End});
                    }
                    f.Position=block.End;
                }
                if(frames.Count==0)throw new InvalidDataException("Empty video cluster.");cached=index;
            }
            var frame=frames[At(frames,ms)];long length=frame.End-frame.Start;
            if(length>128*1024*1024)throw new InvalidDataException("Video frame too large.");
            var data=new byte[checked((int)length)];f.Position=frame.Start;ReadAll(f,data);
            using(var stream=new MemoryStream(data,false))using(var image=Image.FromStream(stream)){
                if(image.Size!=Size)throw new InvalidDataException("Invalid frame dimensions.");
                target.DrawImageUnscaled(image,Point.Empty);
            }
        }
    }
}

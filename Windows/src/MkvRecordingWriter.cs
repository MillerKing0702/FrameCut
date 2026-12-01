using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

namespace FrameCutDesktop
{
    // Motion JPEG in Matroska preserves odd dimensions and works without an installed H.264 encoder.
    // One independently decodable frame per block. Index clusters and patch duration at close.
    internal sealed class MkvRecordingWriter : IRecordingWriter
    {
        private readonly Stream stream;
        private readonly BinaryWriter output;
        private readonly MemoryStream jpeg=new MemoryStream();
        private readonly System.Collections.Generic.List<long> offsets=new System.Collections.Generic.List<long>(), times=new System.Collections.Generic.List<long>();
        private long segment,cluster=-1,clusterTime,durationField,end;
        internal MkvRecordingWriter(Stream stream,Size size,int fps){
            this.stream=stream;output=new BinaryWriter(stream,Encoding.ASCII,true);
            long h=Master(0x1a45dfa3);UInt(0x4286,1);UInt(0x42f7,1);UInt(0x42f2,4);UInt(0x42f3,8);Text(0x4282,"matroska");UInt(0x4287,4);UInt(0x4285,2);Close(h);
            Id(0x18538067);output.Write(new byte[]{1,255,255,255,255,255,255,255});segment=stream.Position;
            long info=Master(0x1549a966);UInt(0x2ad7b1,1000000);Text(0x4d80,"FrameCut");Text(0x5741,"FrameCut");
            Id(0x4489);Length(8);durationField=stream.Position;Big(0,8);Close(info);
            long tracks=Master(0x1654ae6b),track=Master(0xae);
            UInt(0xd7,1);UInt(0x73c5,1);UInt(0x83,1);Text(0x86,"V_MJPEG");UInt(0x23e383,1000000000/fps);
            long video=Master(0xe0);UInt(0xb0,size.Width);UInt(0xba,size.Height);Close(video);Close(track);Close(tracks);
        }
        private void Big(ulong v,int n){for(int i=n-1;i>=0;i--)output.Write((byte)(v>>(i*8)));}
        private void Id(uint n){Big(n,n>0xffffff?4:n>0xffff?3:n>0xff?2:1);}
        private void Length(long n){int k=1;while(n>=((1L<<(7*k))-1))k++;Big((ulong)n|(1UL<<(7*k)),k);}
        private long Master(uint id){Id(id);long pos=stream.Position;Big(1UL<<56,8);return pos;}
        private void Close(long pos){long here=stream.Position;stream.Position=pos;Big((ulong)(here-pos-8)|(1UL<<56),8);stream.Position=here;}
        private void UInt(uint id,long value){Id(id);int n=1;while(n<8 && (ulong)value>=(1UL<<(n*8)))n++;Length(n);Big((ulong)value,n);}
        private void Text(uint id,string s){Id(id);byte[] bytes=Encoding.ASCII.GetBytes(s);Length(bytes.Length);output.Write(bytes);}
        public void Write(RegionFrames frame,long start,long duration){
            long ms=start/10000;end=start+duration;
            if(cluster<0 || ms-clusterTime>=10000){
                if(cluster>=0)Close(cluster);times.Add(ms);offsets.Add(stream.Position-segment);
                cluster=Master(0x1f43b675);clusterTime=ms;UInt(0xe7,ms);
            }
            jpeg.Position=0;jpeg.SetLength(0);frame.Image.Save(jpeg,ImageFormat.Jpeg);
            Id(0xa3);Length(4+jpeg.Length);output.Write((byte)0x81);Big((ulong)(ms-clusterTime),2);output.Write((byte)0x80);
            output.Write(jpeg.GetBuffer(),0,(int)jpeg.Length);
        }
        public void Finish(){
            if(cluster>=0)Close(cluster);
            long cues=Master(0x1c53bb6b);
            for(int i=0;i<times.Count;i++){
                long cue=Master(0xbb);UInt(0xb3,times[i]);long pos=Master(0xb7);UInt(0xf7,1);UInt(0xf1,offsets[i]);Close(pos);Close(cue);
            }
            Close(cues);long tail=stream.Position;stream.Position=durationField;Big((ulong)BitConverter.DoubleToInt64Bits(end/10000.0),8);
            stream.Position=tail;output.Flush();
        }
        public void Dispose(){jpeg.Dispose();output.Dispose();}
    }
}

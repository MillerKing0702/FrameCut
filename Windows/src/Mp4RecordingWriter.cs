using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace FrameCutDesktop
{
    // Media Foundation Sink Writer. All native references belong to the single recording thread.
    // The stream is opened under UserFiles.Enter; the encoder never opens a user-specified URL.
    internal sealed class Mp4RecordingWriter : IRecordingWriter
    {
        [DllImport("mfplat.dll")]private static extern int MFStartup(int version,int flags);
        [DllImport("mfplat.dll")]private static extern int MFShutdown();
        [DllImport("mfplat.dll")]private static extern int MFCreateMediaType(out IntPtr type);
        [DllImport("mfplat.dll")]private static extern int MFCreateSample(out IntPtr sample);
        [DllImport("mfplat.dll")]private static extern int MFCreateMemoryBuffer(int bytes,out IntPtr buffer);
        [DllImport("mfplat.dll")]private static extern int MFCreateMFByteStreamOnStream(IntPtr stream,out IntPtr bytes);
        [DllImport("mfreadwrite.dll",CharSet=CharSet.Unicode)]private static extern int MFCreateSinkWriterFromURL(
            string url,IntPtr bytes,IntPtr attributes,out IntPtr writer);
        [DllImport("shlwapi.dll",CharSet=CharSet.Unicode)]private static extern int SHCreateStreamOnFileEx(
            string path,int mode,int attributes,[MarshalAs(UnmanagedType.Bool)]bool create,IntPtr template,out IntPtr stream);

        private delegate int SetGuid(IntPtr self,ref Guid key,ref Guid value);
        private delegate int SetUInt(IntPtr self,ref Guid key,uint value);
        private delegate int SetWide(IntPtr self,ref Guid key,ulong value);
        private delegate int AddStream(IntPtr self,IntPtr type,out uint stream);
        private delegate int SetInput(IntPtr self,uint stream,IntPtr type,IntPtr parameters);
        private delegate int Plain(IntPtr self);
        private delegate int WriteSample(IntPtr self,uint stream,IntPtr sample);
        private delegate int SetTime(IntPtr self,long value);
        private delegate int AddBuffer(IntPtr self,IntPtr buffer);
        private delegate int SetLength(IntPtr self,int bytes);
        private delegate int BufferLock(IntPtr self,out IntPtr data,out int capacity,out int length);

        // Slots follow the Windows SDK IMFAttributes, IMFSample, IMFMediaBuffer and IMFSinkWriter ABI.
        private static T Method<T>(IntPtr obj,int slot) where T:class {
            return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),slot*IntPtr.Size),typeof(T));
        }
        private static Guid Major=new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Subtype=new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
            FrameSize=new Guid("1652c33d-d6b2-4012-b834-72030849a37d"), FrameRate=new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"),
            Aspect=new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"), Interlace=new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"),
            Bitrate=new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), Stride=new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"),
            Video=new Guid("73646976-0000-0010-8000-00aa00389b71"), H264=new Guid("34363248-0000-0010-8000-00aa00389b71"),
            Rgb32=new Guid("00000016-0000-0010-8000-00aa00389b71");
        private IntPtr writer,byteStream,file;
        private bool mf;
        private uint index;
        private WriteSample write;
        private static void Check(int hr){if(hr<0)Marshal.ThrowExceptionForHR(hr);}
        private static void Release(ref IntPtr p){if(p!=IntPtr.Zero){Marshal.Release(p);p=IntPtr.Zero;}}
        internal Mp4RecordingWriter(string path,Size size,int fps){
            IntPtr output=IntPtr.Zero,input=IntPtr.Zero;
            try{
                Check(MFStartup(0x20070,0));mf=true;
                Check(SHCreateStreamOnFileEx(path,0x1022,0x80,true,IntPtr.Zero,out file));
                Check(MFCreateMFByteStreamOnStream(file,out byteStream));
                Check(MFCreateSinkWriterFromURL("FrameCut.mp4",byteStream,IntPtr.Zero,out writer));
                Check(MFCreateMediaType(out output));Configure(output,size,fps,true);
                Check(Method<AddStream>(writer,3)(writer,output,out index));
                Check(MFCreateMediaType(out input));Configure(input,size,fps,false);
                Check(Method<SetInput>(writer,4)(writer,index,input,IntPtr.Zero));
                Check(Method<Plain>(writer,5)(writer));write=Method<WriteSample>(writer,6);
            }catch{Dispose();throw;}
            finally{Release(ref input);Release(ref output);}
        }
        private static void Configure(IntPtr type,Size size,int fps,bool output){
            var guid=Method<SetGuid>(type,24);var integer=Method<SetUInt>(type,21);var pair=Method<SetWide>(type,22);
            Guid format=output?H264:Rgb32;
            Check(guid(type,ref Major,ref Video));Check(guid(type,ref Subtype,ref format));
            Check(integer(type,ref Interlace,2));Check(pair(type,ref FrameSize,((ulong)size.Width<<32)|(uint)size.Height));
            Check(pair(type,ref FrameRate,((ulong)fps<<32)|1));Check(pair(type,ref Aspect,0x100000001));
            if(output)Check(integer(type,ref Bitrate,(uint)Math.Max(400000,Math.Min(50000000L,(long)size.Width*size.Height*fps/6))));
            else Check(integer(type,ref Stride,(uint)(size.Width*4)));
        }
        public void Write(RegionFrames frame,long start,long duration){
            IntPtr buffer=IntPtr.Zero,sample=IntPtr.Zero,data;int capacity,length;
            try{
                Check(MFCreateMemoryBuffer(frame.Bytes,out buffer));
                Check(Method<BufferLock>(buffer,3)(buffer,out data,out capacity,out length));
                try{RegionFrames.Copy(data,frame.Pixels,(UIntPtr)(uint)frame.Bytes);}
                finally{Check(Method<Plain>(buffer,4)(buffer));}
                Check(Method<SetLength>(buffer,6)(buffer,frame.Bytes));
                Check(MFCreateSample(out sample));Check(Method<AddBuffer>(sample,42)(sample,buffer));
                Check(Method<SetTime>(sample,36)(sample,start));Check(Method<SetTime>(sample,38)(sample,Math.Max(1,duration)));
                Check(write(writer,index,sample));
            }finally{Release(ref sample);Release(ref buffer);}
        }
        public void Finish(){Check(Method<Plain>(writer,11)(writer));}
        public void Dispose(){Release(ref writer);Release(ref byteStream);Release(ref file);if(mf){MFShutdown();mf=false;}}
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DrawingFormat = System.Drawing.Imaging.PixelFormat;

namespace FrameCutDesktop
{
    internal static class FavoriteImages
    {
        private const int MaxBytes = 64 * 1024 * 1024;
        private static readonly HashSet<string> extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".png", ".jpg", ".jpeg", ".jfif", ".gif", ".bmp", ".tif", ".tiff", ".ico", ".webp", ".avif", ".heic", ".heif"
        };
        private static readonly string[] encodedFormats = { "PNG", "image/png", "JFIF", "image/jpeg", "image/gif", "image/webp", "image/tiff", "image/bmp", "image/avif", "image/heic", "FileContents" };
        private static readonly Regex imageTag = new Regex(@"<img\b[^>]*?\s+src\s*=\s*(?:""(?<src>[^""]+)""|'(?<src>[^']+)'|(?<src>[^\s>]+))",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));

        private static readonly Regex htmlTags = new Regex(@"<!--[\s\S]*?-->|<[^>]+>",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(250));
        internal static bool IsImage(string path) { return extensions.Contains(Path.GetExtension(path)); }

        internal static bool CanAccept(IDataObject data) {
            return data!=null && (data.GetDataPresent(DataFormats.FileDrop,false) || data.GetDataPresent(DataFormats.UnicodeText,false)
                || data.GetDataPresent(DataFormats.Text,false) || data.GetDataPresent(DataFormats.Html,false)
                || data.GetDataPresent(DataFormats.Bitmap,true) || data.GetDataPresent(DataFormats.Dib,false)
                || data.GetDataPresent("DeviceIndependentBitmapV5",false) || data.GetDataPresent("Format17",false) || encodedFormats.Any(f=>data.GetDataPresent(f,false)));
        }

        internal static string HtmlSource(string html) {
            if (string.IsNullOrEmpty(html)) return null;
            const string start="<!--StartFragment-->", end="<!--EndFragment-->";
            int first=html.IndexOf(start,StringComparison.OrdinalIgnoreCase), last=html.IndexOf(end,StringComparison.OrdinalIgnoreCase);
            if(first>=0 && last>=first+start.Length)html=html.Substring(first+start.Length,last-first-start.Length);
            try {
                var match=imageTag.Match(html);
                if(!match.Success || match.NextMatch().Success)return null;
                // A selection of prose containing an inline logo should still paste as text.
                if(!string.IsNullOrWhiteSpace(WebUtility.HtmlDecode(htmlTags.Replace(html,""))))return null;
                return WebUtility.HtmlDecode(match.Groups["src"].Value);
            }catch(RegexMatchTimeoutException){return null;}
        }

        internal static bool IsDataImage(string text) {
            return text!=null && text.TrimStart().StartsWith("data:image/",StringComparison.OrdinalIgnoreCase);
        }

        internal static byte[] DataBytes(string text) {
            if(!IsDataImage(text))return null;
            text=text.Trim();
            int comma=text.IndexOf(',');
            if(comma<0 || comma>200 || !text.Substring(0,comma).EndsWith(";base64",StringComparison.OrdinalIgnoreCase))return null;
            if(text.Length-comma>MaxBytes*4L/3+1024*1024)return null;
            try {var bytes=Convert.FromBase64String(text.Substring(comma+1));return bytes.Length<=MaxBytes?bytes:null;}
            catch(FormatException){return null;}
        }

        private static byte[] Bytes(object value) {
            var array=value as byte[];
            if(array!=null)return array.Length<=MaxBytes?array:null;
            var stream=value as Stream;
            if(stream==null)return null;
            long offset=stream.CanSeek?stream.Position:0;
            try {
                if(stream.CanSeek){if(stream.Length>MaxBytes)return null;stream.Position=0;}
                using(var output=new MemoryStream()){
                    var chunk=new byte[81920];int n;
                    while((n=stream.Read(chunk,0,chunk.Length))>0){
                        if(output.Length+n>MaxBytes)return null;
                        output.Write(chunk,0,n);
                    }
                    return output.ToArray();
                }
            }finally{if(stream.CanSeek)stream.Position=offset;}
        }

        private static byte[] DibToBmp(byte[] dib) {
            if(dib==null || dib.Length<40)return null;
            uint header=BitConverter.ToUInt32(dib,0);
            if(header!=40 && header!=52 && header!=56 && header!=108 && header!=124)return null;
            int bpp=BitConverter.ToUInt16(dib,14);uint colors=BitConverter.ToUInt32(dib,32),compression=BitConverter.ToUInt32(dib,16);
            if(colors==0 && bpp<=8)colors=(uint)(1<<bpp);
            long offset=header+4L*colors+(header==40 ? (compression==3?12:compression==6?16:0) : 0);
            if(offset>=dib.Length)return null;
            using(var ms=new MemoryStream())using(var writer=new BinaryWriter(ms)){
                writer.Write((ushort)0x4d42);writer.Write(14+dib.Length);writer.Write(0);writer.Write((int)(14+offset));
                writer.Write(dib);return ms.ToArray();
            }
        }

        internal static Favorite ReadImage(IDataObject data,string text,string root) {
            string html=HtmlSource(data.GetData(DataFormats.Html,false) as string);
            foreach(string source in new[]{html,text}){
                Uri uri;
                if(source!=null && source.StartsWith("file:",StringComparison.OrdinalIgnoreCase) &&
                    Uri.TryCreate(source,UriKind.Absolute,out uri) && uri.IsFile && !uri.IsUnc && IsImage(uri.LocalPath) && File.Exists(uri.LocalPath))
                    return Favorite.FromPath(uri.LocalPath);
            }
            foreach(string source in new[]{text,html}){
                var item=Store(DataBytes(source),root);
                if(item!=null)return item;
            }
            foreach(string format in encodedFormats){
                if(!data.GetDataPresent(format,false))continue;
                var item=Store(Bytes(data.GetData(format,false)),root);
                if(item!=null)return item;
            }
            foreach(string format in new[]{"DeviceIndependentBitmapV5","Format17",DataFormats.Dib}){
                if(!data.GetDataPresent(format,false))continue;
                var item=Store(DibToBmp(Bytes(data.GetData(format,false))),root);
                if(item!=null)return item;
            }
            if(data.GetDataPresent(DataFormats.Bitmap,true)){
                var image=data.GetData(DataFormats.Bitmap,true) as System.Drawing.Image;
                if(image!=null)using(var buffer=new MemoryStream()){
                    image.Save(buffer,ImageFormat.Png);
                    return Store(buffer.ToArray(),root);
                }
            }
            if(IsDataImage(text)||IsDataImage(html))
                throw new InvalidDataException(Words.Pick("图片数据不完整、过大或格式不受支持。请拖入原图文件。","Image data is incomplete, too large, or unsupported. Drop the original image file."));
            if(html!=null && (html.StartsWith("https:",StringComparison.OrdinalIgnoreCase)||html.StartsWith("http:",StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException(Words.Pick("此处只收到网页图片的链接。请在网页选择「复制图片」，或拖入原图文件。","Only a web image link was supplied. Copy the image itself or drop its file."));
            return null;
        }

        private static string Format(byte[] bytes) {
            try{using(var stream=new MemoryStream(bytes,false)){
                var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation|BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
                var frame=decoder.Frames[0];
                if(frame.PixelWidth<1 || frame.PixelHeight<1 || (long)frame.PixelWidth*frame.PixelHeight>120000000)return null;
                double scale=Math.Min(1,32.0/Math.Max(frame.PixelWidth,frame.PixelHeight));
                BitmapSource sample=scale<1 ? (BitmapSource)new TransformedBitmap(frame,new ScaleTransform(scale,scale)) : frame;
                var decoded=new FormatConvertedBitmap(sample,PixelFormats.Bgra32,null,0);
                int stride=decoded.PixelWidth*4;
                decoded.CopyPixels(new byte[stride*decoded.PixelHeight],stride,0);
                // A decoder-recognized raster suffix comes from the bytes, never from the pasted MIME label.
                return decoder.CodecInfo.FileExtensions.Split(',').Select(s=>s.Trim().ToLowerInvariant()).FirstOrDefault(extensions.Contains);
            }}catch(NotSupportedException){return null;}catch(FileFormatException){return null;}catch(ArgumentException){return null;}
            catch(COMException){return null;}catch(IOException){return null;}
        }

        private static bool Matches(string path, byte[] id, int length,SHA256 hash) {
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
                return file.Length==length && hash.ComputeHash(file).SequenceEqual(id);
        }

        internal static Favorite Store(byte[] bytes,string root) {
            if(bytes==null || bytes.Length==0 || bytes.Length>MaxBytes)return null;
            string ext=Format(bytes);if(ext==null)return null;
            using(UserFiles.Enter())using(var hash=SHA256.Create()){
                byte[] id=hash.ComputeHash(bytes);
                string folder=Path.Combine(root,"FavoriteImages");
                string name="Image-"+BitConverter.ToString(id).Replace("-","").ToLowerInvariant()+ext;
                string path=Path.Combine(folder,name);
                if(File.Exists(path) && !Matches(path,id,bytes.Length,hash))
                    path=Path.Combine(folder,"Image-"+Guid.NewGuid().ToString("N")+ext);
                if(!File.Exists(path)){
                    // Our own history may already contain exactly the exported PNG. Reuse that original path.
                    string history=Path.Combine(root,"History");
                    if(Directory.Exists(history))foreach(var file in new DirectoryInfo(history).EnumerateFiles("FrameCut_*.png")){
                        try{
                            if((file.Attributes&FileAttributes.ReparsePoint)!=0 || file.Length!=bytes.Length)continue;
                            using(var f=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
                                if(hash.ComputeHash(f).SequenceEqual(id))return new Favorite(FavoriteKind.File,file.FullName);
                        }catch(IOException){}catch(UnauthorizedAccessException){}
                    }
                    Directory.CreateDirectory(folder);
                    string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                    try{
                        File.WriteAllBytes(tmp,bytes);
                        try{File.Move(tmp,path);}catch(IOException){if(!File.Exists(path) || !Matches(path,id,bytes.Length,hash))throw;}
                    }finally{if(File.Exists(tmp))File.Delete(tmp);}
                }
                return new Favorite(FavoriteKind.File,path);
            }
        }

        internal static Bitmap Preview(string path,Size bounds) {
            using(UserFiles.Enter())using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                var frame=BitmapFrame.Create(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
                if((long)frame.PixelWidth*frame.PixelHeight>120000000)throw new InvalidDataException("Image is too large to preview.");
                double scale=Math.Min(1,Math.Min(bounds.Width/(double)frame.PixelWidth,bounds.Height/(double)frame.PixelHeight));
                BitmapSource scaled=scale<1 ? (BitmapSource)new TransformedBitmap(frame,new ScaleTransform(scale,scale)) : frame;
                var bgra=new FormatConvertedBitmap(scaled,PixelFormats.Pbgra32,null,0);
                var result=new Bitmap(bgra.PixelWidth,bgra.PixelHeight,DrawingFormat.Format32bppPArgb);
                try{
                    var bits=result.LockBits(new Rectangle(Point.Empty,result.Size),ImageLockMode.WriteOnly,result.PixelFormat);
                    try{bgra.CopyPixels(System.Windows.Int32Rect.Empty,bits.Scan0,bits.Stride*result.Height,bits.Stride);}
                    finally{result.UnlockBits(bits);}
                    return result;
                }catch{result.Dispose();throw;}
            }
        }
    }
}

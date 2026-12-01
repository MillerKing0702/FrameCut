using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Media.Editing;
using Windows.Storage;

namespace FrameCutDesktop
{
    // This command belongs to the standard-user shelf, never to the elevated capture process.
    internal sealed class GifClipExport : IDisposable
    {
        private readonly MediaComposition composition;
        private readonly MjpegClip mjpeg;
        internal readonly TimeSpan Duration;
        internal readonly Size Size;
        private GifClipExport(MjpegClip clip){mjpeg=clip;Duration=clip.Duration;Size=clip.Size;}
        private GifClipExport(MediaClip clip){
            composition=new MediaComposition();composition.Clips.Add(clip);
            Duration=clip.OriginalDuration;var video=clip.GetVideoEncodingProperties();
            Size=new Size(checked((int)video.Width),checked((int)video.Height));
            if(Duration<=TimeSpan.Zero||Size.Width<1||Size.Height<1)throw new InvalidDataException("Empty video.");
        }
        private static Task<T> Await<T>(Windows.Foundation.IAsyncOperation<T> operation){
            var completion=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.Completed=delegate(Windows.Foundation.IAsyncOperation<T> result,Windows.Foundation.AsyncStatus status){
                try{if(status==Windows.Foundation.AsyncStatus.Canceled)completion.TrySetCanceled();else completion.TrySetResult(result.GetResults());}
                catch(Exception e){completion.TrySetException(e);}
                finally{result.Close();}
            };
            return completion.Task;
        }
        public void Dispose(){if(composition!=null)composition.Clips.Clear();}
        internal static bool Supported(Favorite f){
            if(f==null || f.Kind!=FavoriteKind.File)return false;
            string ext=System.IO.Path.GetExtension(f.Value).ToLowerInvariant();
            return ext==".mp4"||ext==".mkv"||ext==".mov"||ext==".avi"||ext==".wmv";
        }
        internal static async Task<GifClipExport> Open(string path){
            if(string.Equals(Path.GetExtension(path),".mkv",StringComparison.OrdinalIgnoreCase)){
                var native=await Task.Run(()=>MjpegClip.TryOpen(path)).ConfigureAwait(false);
                if(native!=null)return new GifClipExport(native);
            }
            var file=await Await(StorageFile.GetFileFromPathAsync(path)).ConfigureAwait(false);
            var clip=await Await(MediaClip.CreateFromFileAsync(file)).ConfigureAwait(false);
            return new GifClipExport(clip);
        }
        private static async Task<MemoryStream> ReadFrame(Windows.Graphics.Imaging.ImageStream thumbnail){
            uint length=checked((uint)thumbnail.Size);
            using(var input=thumbnail.GetInputStreamAt(0))using(var reader=new Windows.Storage.Streams.DataReader(input)){
                uint read=await Await<uint>(reader.LoadAsync(length)).ConfigureAwait(false);
                if(read!=length)throw new EndOfStreamException();
                byte[] bytes=new byte[checked((int)read)];reader.ReadBytes(bytes);return new MemoryStream(bytes,false);
            }
        }
        internal async Task<string> Save(ShotStorage storage,TimeSpan from,TimeSpan to,IProgress<int> progress,CancellationToken cancel){
            if(from<TimeSpan.Zero||to<=from||to>Duration)throw new ArgumentOutOfRangeException("to");
            var settings=storage.Recording;
            if(settings.GifMinutes>0&&to-from>TimeSpan.FromMinutes(settings.GifMinutes))
                throw new InvalidOperationException(Words.Pick("所选片段超过 GIF 时长上限。","The clip exceeds your GIF duration limit."));
            Directory.CreateDirectory(settings.GifFolder);
            string path=Path.Combine(Path.GetFullPath(settings.GifFolder),"FrameCut_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")+"_"+Guid.NewGuid().ToString("N").Substring(0,8)+".gif");
            string temp=path+".partial";long duration=(to-from).Ticks, step=TimeSpan.TicksPerSecond/10;
            try{
                using(var jpegSource=mjpeg==null?null:File.OpenRead(mjpeg.Path))
                using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.Read))
                using(var writer=new GifRecordingWriter(file,Size))
                using(var pixels=new RegionFrames(new Rectangle(Point.Empty,Size))){
                    int lastPercent=-1;
                    for(long t=0;t<duration;t+=step){
                        cancel.ThrowIfCancellationRequested();
                        var time=from+TimeSpan.FromTicks(t);
                        using(var g=Graphics.FromImage(pixels.Image)){
                            if(mjpeg!=null)mjpeg.Render(jpegSource,time,g);
                            else using(var thumb=await Await(composition.GetThumbnailAsync(time,Size.Width,Size.Height,
                                    VideoFramePrecision.NearestFrame)).ConfigureAwait(false))
                            using(var stream=await ReadFrame(thumb).ConfigureAwait(false))using(var image=Image.FromStream(stream)){
                                if(image.Size!=Size)throw new InvalidDataException(Words.Pick("解码器返回的画面大小与原片不符。","Decoded frame size differs from the original."));
                                g.DrawImageUnscaled(image,Point.Empty);
                            }
                            g.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
                        }
                        writer.Write(pixels,t,Math.Min(duration-t,step));
                        int pc=(int)((t+Math.Min(duration-t,step))*100L/duration);
                        if(progress!=null&&pc!=lastPercent){progress.Report(pc);lastPercent=pc;}
                    }
                    writer.Finish();
                }
                cancel.ThrowIfCancellationRequested();File.Move(temp,path);
                try{if(settings.AutoFavorite)storage.Favorites.Change(new[]{Favorite.FromPath(path)},true);}
                catch(Exception e){throw new IOException(Words.Pick("GIF 已保存，收藏失败：","GIF saved; could not favorite: ")+path,e);}
                return path;
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }

    internal sealed class GifClipWindow : Form
    {
        private readonly string path;
        private readonly ShotStorage storage;
        private readonly Label status;
        private readonly NumericUpDown from,to;
        private readonly Button export;
        private GifClipExport clip;
        private CancellationTokenSource cancel;
        internal GifClipWindow(ShotStorage storage,string path){
            this.storage=storage;this.path=path;Text=Words.Pick("从录屏导出 GIF","Export a video clip as GIF");
            Font=Theme.Font(10);BackColor=Glass.Canvas;StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;ShowInTaskbar=false;
            AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);ClientSize=new Size(450,205);
            var layout=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(12)};
            status=new Label{Text=Words.Pick("正在读取视频…","Reading video…"),Width=412,Height=46,AutoEllipsis=true};
            layout.Controls.Add(status);from=TimeInput(layout,Words.Pick("开始（秒）","Start (seconds)"));to=TimeInput(layout,Words.Pick("结束（秒）","End (seconds)"));
            var actions=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
            export=Glass.Button(Words.Pick("导出 GIF","Export GIF"),BeginExport,true);export.Enabled=false;
            actions.Controls.Add(export);actions.Controls.Add(Glass.Button(Words.Pick("取消","Cancel"),Close));layout.Controls.Add(actions);Controls.Add(layout);
            Shown+=async delegate{
                try{
                    clip=await GifClipExport.Open(path);if(IsDisposed){clip.Dispose();return;}
                    from.Maximum=to.Maximum=(decimal)clip.Duration.TotalSeconds;
                    to.Value=Math.Min(to.Maximum,10m);export.Enabled=true;
                    status.Text=Path.GetFileName(path)+"   "+clip.Size.Width+" × "+clip.Size.Height+"   "+((long)clip.Duration.TotalHours).ToString("00")+":"+clip.Duration.Minutes.ToString("00")+":"+clip.Duration.Seconds.ToString("00");
                }catch(Exception e){if(!IsDisposed)status.Text=e.Message;}
            };
            FormClosed+=delegate{if(clip!=null)clip.Dispose();};
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(cancel!=null){e.Cancel=true;cancel.Cancel();}};
        }
        private static NumericUpDown TimeInput(FlowLayoutPanel host,string label){
            var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
            row.Controls.Add(new Label{Text=label,Width=132,Padding=new Padding(0,4,0,0)});
            var box=new NumericUpDown{DecimalPlaces=2,Increment=.1m,Width=145};row.Controls.Add(box);host.Controls.Add(row);return box;
        }
        private async void BeginExport(){
            if(clip==null||cancel!=null)return;
            if(to.Value<=from.Value){status.Text=Words.Pick("结束时间需要大于开始时间。","End must be later than start.");return;}
            export.Enabled=from.Enabled=to.Enabled=false;cancel=new CancellationTokenSource();bool close=false;
            try{
                var start=TimeSpan.FromTicks((long)(from.Value*TimeSpan.TicksPerSecond));
                var end=TimeSpan.FromTicks(Math.Min(clip.Duration.Ticks,(long)(to.Value*TimeSpan.TicksPerSecond)));
                var progress=new Progress<int>(pc=>{if(!IsDisposed)status.Text=Words.Pick("正在导出 ","Exporting ")+pc+"%";});
                await Task.Run(()=>clip.Save(storage,start,end,progress,cancel.Token));
                DialogResult=DialogResult.OK;close=true;
            }catch(OperationCanceledException){close=true;}
            catch(Exception e){status.Text=e.Message;}
            finally{cancel.Dispose();cancel=null;if(close)Close();else export.Enabled=from.Enabled=to.Enabled=true;}
        }
    }
}

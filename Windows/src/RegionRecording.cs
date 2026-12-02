using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace FrameCutDesktop
{
    internal sealed class RegionRecording : IDisposable
    {
        private readonly ShotStorage storage;
        private readonly Rectangle area;
        private readonly object regionLock=new object();
        private Rectangle source;
        internal readonly bool Gif;
        private readonly string folder;
        private readonly TimeSpan limit;
        private readonly ManualResetEvent stop=new ManualResetEvent(false);
        private readonly Stopwatch clock=new Stopwatch();
        private readonly Thread worker;
        private readonly Action completed;
        private long stopTicks=-1;
        internal bool Favorited {get;private set;}
        internal string Output {get;private set;}
        internal Exception Error {get;private set;}
        internal string Format {get;private set;}
        internal TimeSpan Elapsed {get{return clock.Elapsed;}}
        internal RegionRecording(ShotStorage storage,Rectangle area,bool gif,Action completed,TimeSpan? testLimit=null){
            this.storage=storage;this.area=source=area;Gif=gif;this.completed=completed;
            folder=Path.GetFullPath(gif?storage.Recording.GifFolder:storage.Recording.VideoFolder);
            limit=testLimit??TimeSpan.FromMinutes(gif?storage.Recording.GifMinutes:storage.Recording.VideoMinutes);
            Format=gif?"GIF":"MP4";worker=new Thread(Run){IsBackground=true,Name="FrameCut region recorder"};
            worker.SetApartmentState(ApartmentState.MTA);
        }
        internal void Start(){worker.Start();}
        internal Rectangle Source {get{lock(regionLock)return source;}}
        internal void Reframe(Rectangle next,Action placeGuide,bool flush){
            lock(regionLock){
                if(source==next || Interlocked.Read(ref stopTicks)>=0)return;
                placeGuide();
                // On systems without window exclusion the border and HUD must leave the new area before it is sampled.
                if(flush)Native.DwmFlush();
                source=next;
            }
        }
        private void Read(RegionFrames frames){lock(regionLock)frames.Read(source);}
        internal void Stop(){
            Interlocked.CompareExchange(ref stopTicks,clock.Elapsed.Ticks,-1);stop.Set();
        }
        private void OnSession(object sender,SessionSwitchEventArgs e){if(e.Reason==SessionSwitchReason.SessionLock || e.Reason==SessionSwitchReason.SessionLogoff)Stop();}
        private void OnPower(object sender,PowerModeChangedEventArgs e){if(e.Mode==PowerModes.Suspend)Stop();}
        private void OnDisplay(object sender,EventArgs e){Stop();}
        private void Run(){
            try {
                SystemEvents.SessionSwitch+=OnSession;SystemEvents.PowerModeChanged+=OnPower;SystemEvents.DisplaySettingsChanged+=OnDisplay;
                using(UserFiles.Enter())Record();
            }catch(Exception e){Error=e;}
            finally{
                clock.Stop();SystemEvents.SessionSwitch-=OnSession;SystemEvents.PowerModeChanged-=OnPower;SystemEvents.DisplaySettingsChanged-=OnDisplay;
                if(completed!=null)completed();
            }
        }
        private static bool NoEncoder(Exception e){return e is COMException || e is ArgumentException || e is NotSupportedException || e is DllNotFoundException || e is EntryPointNotFoundException;}
        private void Record(){
            Directory.CreateDirectory(folder);
            string stem=Path.Combine(folder,"FrameCut_"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff")+"_"+Guid.NewGuid().ToString("N"));
            string partial=stem+".partial";
            int fps=Gif?10:24;
            IRecordingWriter writer=null;FileStream file=null;
            bool ownsPartial=false;
            try{
                using(new FileStream(partial,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
                ownsPartial=true;
                using(var frames=new RegionFrames(area)){
                    if(!Gif && (area.Width&1)==0 && (area.Height&1)==0){
                        try{writer=new Mp4RecordingWriter(partial,area.Size,fps);}
                        catch(Exception e){if(!NoEncoder(e))throw;}
                    }
                    if(writer==null){
                        Format=Gif?"GIF":"MKV";
                        file=new FileStream(partial,FileMode.Create,FileAccess.ReadWrite,FileShare.Read,65536);
                        writer=Gif?(IRecordingWriter)new GifRecordingWriter(file,area.Size):new MkvRecordingWriter(file,area.Size,fps);
                    }
                    Native.DwmFlush();Read(frames);clock.Start();
                    long previous=0,step=TimeSpan.TicksPerSecond/fps,deadline=step;
                    bool wrote=false;
                    while(true){
                            if(limit>TimeSpan.Zero)deadline=Math.Min(deadline,limit.Ticks);
                            long left=deadline-clock.Elapsed.Ticks;
                            if(left>0)stop.WaitOne((int)Math.Ceiling(left/(double)TimeSpan.TicksPerMillisecond));
                            long requested=Interlocked.Read(ref stopTicks);
                            long end=requested>=0?requested:clock.Elapsed.Ticks;
                            if(limit>TimeSpan.Zero)end=Math.Min(end,limit.Ticks);
                            if(end>previous || !wrote){
                                try{writer.Write(frames,previous,Math.Max(1,end-previous));}
                                catch(Exception e){
                                    if(wrote || !(writer is Mp4RecordingWriter) || !NoEncoder(e))throw;
                                    writer.Dispose();writer=null;
                                    Format="MKV";file=new FileStream(partial,FileMode.Create,FileAccess.ReadWrite,FileShare.Read);
                                    writer=new MkvRecordingWriter(file,area.Size,fps);
                                    writer.Write(frames,previous,Math.Max(1,end-previous));
                                }
                                wrote=true;
                            }
                            if(requested>=0 || (limit>TimeSpan.Zero && end>=limit.Ticks))break;
                            previous=end;
                            try{Read(frames);}catch(Exception e){Error=e;break;}
                            // Drop missed capture instants instead of letting a queue of raw frames grow.
                            deadline=(clock.Elapsed.Ticks/step+1)*step;
                    }
                    writer.Finish();
                }
                writer.Dispose();writer=null;if(file!=null){file.Dispose();file=null;}
                string final=stem+"."+Format.ToLowerInvariant();File.Move(partial,final);Output=final;
                if(storage.Recording.AutoFavorite){storage.Favorites.Change(new[]{Favorite.FromPath(final)},true);Favorited=true;}
            }finally{
                if(writer!=null)writer.Dispose();if(file!=null)file.Dispose();
                if(ownsPartial && File.Exists(partial))File.Delete(partial);
            }
        }
        internal void Wait(){worker.Join();}
        public void Dispose(){Stop();if(worker.IsAlive)worker.Join();stop.Dispose();}
    }
}

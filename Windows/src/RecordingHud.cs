using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class RecordingHud : Form
    {
        private readonly Timer tick=new Timer{Interval=400};
        private readonly Label label;
        private readonly Button finish,reveal;
        private readonly RegionRecording recording;
        private readonly RecordingFrame frame;
        private readonly bool excluded;
        [DllImport("user32.dll")]private static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);
        private IntPtr lastForeground;
        private bool begun,done;
        internal RecordingHud(RegionRecording recording,Rectangle area,Action stop,bool exteriorOnly=false){
            this.recording=recording;
            Text=Words.Pick("一帧截图 · 正在录制","FrameCut · Recording");
            FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
            TopMost=true;ShowInTaskbar=false;BackColor=Glass.Canvas;Font=Theme.Font(10);
            AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);ClientSize=new Size(280,45);
            label=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,ForeColor=Glass.Ink};
            finish=Glass.Button(Words.Pick("停止","Stop"),stop,true);finish.Dock=DockStyle.Right;finish.Width=76;
            reveal=Glass.Button(Words.Pick("显示边框","Show grip"),MakeGripSpace);reveal.Dock=DockStyle.Right;reveal.Visible=false;
            Controls.Add(label);Controls.Add(reveal);Controls.Add(finish);
            tick.Tick+=delegate{
                var foreground=Native.GetForegroundWindow();
                if(foreground!=lastForeground){
                    lastForeground=foreground;
                    // A newly activated topmost app can cover another topmost window. Restore our order without taking focus.
                    const uint flags=0x0013; // SWP_NOACTIVATE | SWP_NOSIZE | SWP_NOMOVE
                    SetWindowPos(frame.Handle,new IntPtr(-1),0,0,0,0,flags);
                    if(Visible)SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,flags);
                }
                ShowTime();
            };
            excluded=!exteriorOnly&&RecordingFrame.ExcludeFromCapture(Handle);
            frame=new RecordingFrame(ChangeArea);
            Place(area);ShowTime();
        }
        private void ChangeArea(Rectangle area){
            recording.Reframe(area,()=>Place(area));
        }
        internal bool NeedsGripSpace {get{return frame.MoveHandle.IsEmpty && finish.Enabled;}}
        internal void MakeGripSpace(){
            if(!NeedsGripSpace)return;
            var area=recording.Source;
            int gap=Math.Min(area.Height-1,Math.Max(18,24*Native.DpiForWindow(frame.Handle)/96));
            if(gap>0)ChangeArea(new Rectangle(area.X,area.Y+gap,area.Width,area.Height-gap));
        }
        private void Place(Rectangle area){
            frame.Place(area);
            reveal.Visible=NeedsGripSpace;
            var work=Screen.FromRectangle(area).WorkingArea;
            int x=Theme.Clamp(area.Right-Width,work.Left,work.Right-Width);
            int y=Theme.Clamp(area.Top,work.Top,work.Bottom-Height);
            int gap=Math.Max(6,Native.DpiForWindow(Handle)/12);
            Point[] places={new Point(x,area.Bottom+gap),new Point(x,area.Top-Height-gap),
                new Point(area.Right+gap,y),new Point(area.Left-Width-gap,y)};
            bool found=false;
            foreach(var p in places){
                var box=new Rectangle(p,Size);
                if(work.Contains(box)&&!box.IntersectsWith(frame.MoveHandle)){Location=p;found=true;break;}
            }
            if(!found)Location=new Point(work.Right-Width-gap,work.Bottom-Height-gap);
            if(begun)Visible=found||excluded;
            canShow=found||excluded;
        }
        private bool canShow;
        protected override bool ShowWithoutActivation{get{return true;}}
        internal void Begin(){begun=true;frame.Show();if(canShow)Show();tick.Start();}
        private void ShowTime(){
            var t=recording.Elapsed;var area=recording.Source;
            label.Text=recording.Format+"    "+area.Width+" × "+area.Height+"    "+((long)t.TotalHours).ToString("00")+":"+t.Minutes.ToString("00")+":"+t.Seconds.ToString("00");
        }
        internal void Stopping(){finish.Enabled=false;reveal.Enabled=false;label.Text=Words.Pick("正在保存…","Saving…");tick.Stop();}
        internal void End(){done=true;Close();Dispose();}
        protected override void OnFormClosing(FormClosingEventArgs e){if(!done&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;recording.Stop();Stopping();}base.OnFormClosing(e);}
        protected override void Dispose(bool disposing){if(disposing){tick.Dispose();if(frame!=null)frame.Dispose();}base.Dispose(disposing);}
    }
}

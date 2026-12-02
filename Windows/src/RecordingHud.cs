using System;
using System.Drawing;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class RecordingHud : Form
    {
        private readonly Timer tick=new Timer{Interval=400};
        private readonly Label label;
        private readonly Button finish;
        private readonly RegionRecording recording;
        private readonly RecordingFrame frame;
        private readonly bool excluded;
        private bool begun,done;
        internal RecordingHud(RegionRecording recording,Rectangle area,Action stop,bool exteriorOnly=false){
            this.recording=recording;
            Text=Words.Pick("一帧截图 · 正在录制","FrameCut · Recording");
            FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;
            TopMost=true;ShowInTaskbar=false;BackColor=Glass.Canvas;Font=Theme.Font(10);
            AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);ClientSize=new Size(280,45);
            label=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,ForeColor=Glass.Ink};
            finish=Glass.Button(Words.Pick("停止","Stop"),stop,true);finish.Dock=DockStyle.Right;finish.Width=76;
            Controls.Add(label);Controls.Add(finish);
            tick.Tick+=delegate{ShowTime();};
            excluded=!exteriorOnly&&RecordingFrame.ExcludeFromCapture(Handle);
            frame=new RecordingFrame(ChangeArea,exteriorOnly);
            Place(area);ShowTime();
        }
        private void ChangeArea(Rectangle area){
            recording.Reframe(area,()=>Place(area),!excluded||!frame.Excluded);
        }
        internal bool NeedsGripSpace {get{return !frame.Excluded && frame.MoveHandle.IsEmpty && finish.Enabled;}}
        internal void MakeGripSpace(){
            if(!NeedsGripSpace)return;
            var area=recording.Source;
            int gap=Math.Min(area.Height-1,Math.Max(18,24*Native.DpiForWindow(frame.Handle)/96));
            if(gap>0)ChangeArea(new Rectangle(area.X,area.Y+gap,area.Width,area.Height-gap));
        }
        private void Place(Rectangle area){
            frame.Place(area);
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
        internal void Stopping(){finish.Enabled=false;label.Text=Words.Pick("正在保存…","Saving…");tick.Stop();}
        internal void End(){done=true;Close();Dispose();}
        protected override void OnFormClosing(FormClosingEventArgs e){if(!done&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;recording.Stop();Stopping();}base.OnFormClosing(e);}
        protected override void Dispose(bool disposing){if(disposing){tick.Dispose();if(frame!=null)frame.Dispose();}base.Dispose(disposing);}
    }
}

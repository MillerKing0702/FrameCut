using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class RecordingHud : Form
    {
        [DllImport("user32.dll")]private static extern bool SetWindowDisplayAffinity(IntPtr h,uint flags);
        private readonly Timer tick=new Timer{Interval=400};
        private readonly Label label;
        private readonly Button finish;
        private readonly RegionRecording recording;
        private bool done;
        internal RecordingHud(RegionRecording recording,Rectangle area,Action stop){
            this.recording=recording;
            Text=Words.Pick("一帧截图 · 正在录制","FrameCut · Recording");
            FormBorderStyle=FormBorderStyle.FixedToolWindow;ControlBox=false;StartPosition=FormStartPosition.Manual;
            TopMost=true;ShowInTaskbar=false;BackColor=Glass.Canvas;Font=Theme.Font(10);
            AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);ClientSize=new Size(280,45);
            label=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,ForeColor=Glass.Ink};
            finish=Glass.Button(Words.Pick("停止","Stop"),stop,true);finish.Dock=DockStyle.Right;finish.Width=76;
            Controls.Add(label);Controls.Add(finish);
            tick.Tick+=delegate{ShowTime();};ShowTime();
            var h=Handle;var work=Screen.FromRectangle(area).WorkingArea;
            Point[] places={new Point(area.Right-Width,area.Bottom+5),new Point(area.Right-Width,area.Top-Height-5),
                new Point(area.Right+5,area.Top),new Point(area.Left-Width-5,area.Top)};
            foreach(var p in places){if(work.Contains(new Rectangle(p,Size))){Location=p;return;}}
            Location=new Point(work.Right-Width-8,work.Bottom-Height-8);
            // Without capture exclusion, use the tray Stop action instead of recording the recorder itself.
            CanShow=SetWindowDisplayAffinity(h,0x11) && Environment.OSVersion.Version.Build>=19041;
        }
        internal bool CanShow=true;
        protected override bool ShowWithoutActivation{get{return true;}}
        internal void Begin(){if(CanShow){Show();tick.Start();}}
        private void ShowTime(){var t=recording.Elapsed;label.Text="●  "+recording.Format+"    "+((long)t.TotalHours).ToString("00")+":"+t.Minutes.ToString("00")+":"+t.Seconds.ToString("00");}
        internal void Stopping(){finish.Enabled=false;label.Text=Words.Pick("正在保存…","Saving…");tick.Stop();}
        internal void End(){done=true;Close();Dispose();}
        protected override void OnFormClosing(FormClosingEventArgs e){if(!done&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;recording.Stop();Stopping();}base.OnFormClosing(e);}
        protected override void Dispose(bool disposing){if(disposing)tick.Dispose();base.Dispose(disposing);}
    }
}

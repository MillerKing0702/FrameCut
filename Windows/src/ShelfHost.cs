using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

namespace FrameCutDesktop
{
    internal enum ShelfCommand { Sync=1, Favorites, Collect, HideForCapture, Restore, Quit, SelectFavorite, Reveal, Locate, HasText }
    internal sealed class ShelfClient : IDisposable
    {
        internal static readonly int Message=Native.RegisterWindowMessage("FrameCut.Shelf.Command");
        internal static readonly int PinMessage=Native.RegisterWindowMessage("FrameCut.History.Pin");
        internal static string Title(int pid){return "FrameCut.Shelf."+pid;}
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern IntPtr FindWindow(string type,string title);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("user32.dll",SetLastError=true)] private static extern IntPtr SendMessageTimeout(IntPtr hwnd,int msg,IntPtr wp,
            IntPtr lp,uint flags,uint timeout,out IntPtr result);
        [DllImport("user32.dll")]private static extern bool AllowSetForegroundWindow(uint pid);
        private readonly int parent=Process.GetCurrentProcess().Id;
        private int child;
        private readonly Queue<KeyValuePair<ShelfCommand,int>> pending=new Queue<KeyValuePair<ShelfCommand,int>>();
        private readonly System.Windows.Forms.Timer ready=new System.Windows.Forms.Timer{Interval=75};
        private int attempts;
        internal ShelfClient(){ready.Tick+=delegate{if(Handle!=IntPtr.Zero)Drain();else if(++attempts>=80){ready.Stop();pending.Clear();child=0;if(Failed!=null)Failed();}};}
        private IntPtr Handle {
            get {
                if(child==0)return IntPtr.Zero;
                IntPtr h=FindWindow(null,Title(parent));uint pid;
                return h!=IntPtr.Zero&&GetWindowThreadProcessId(h,out pid)!=0&&pid==child?h:IntPtr.Zero;
            }
        }
        private void Drain()
        {
            ready.Stop();while(pending.Count>0){var item=pending.Dequeue();Deliver(item.Key,item.Value);}
        }
        private void Deliver(ShelfCommand cmd,int arg)
        {
            IntPtr h=Handle,result;
            if(h==IntPtr.Zero)return;
            bool explicitOpen=cmd==ShelfCommand.Reveal||cmd==ShelfCommand.Favorites||cmd==ShelfCommand.SelectFavorite||
                cmd==ShelfCommand.Collect||cmd==ShelfCommand.Locate;
            if(explicitOpen){
                AllowSetForegroundWindow((uint)child);
                if(!Native.PostMessage(h,Message,(IntPtr)(int)cmd,(IntPtr)arg) && Failed!=null)Failed();
                return;
            }
            if((SendMessageTimeout(h,Message,(IntPtr)(int)cmd,(IntPtr)arg,2,1200,out result)==IntPtr.Zero || result==IntPtr.Zero)
                && cmd==ShelfCommand.HideForCapture)
                throw new IOException(Words.Pick("中转站未响应，请重试截图。","Shelf is busy; try capture again."));
        }
        internal event Action Failed;
        internal bool NoteFocused {
            get {
                IntPtr active=Native.GetForegroundWindow();uint pid;
                return child!=0 && active!=IntPtr.Zero && GetWindowThreadProcessId(active,out pid)!=0 && pid==child
                    && active==FindWindow(null,TextNoteWindow.Caption);
            }
        }
        internal void Send(ShelfCommand cmd,bool launch=false,int arg=0)
        {
            if(Handle!=IntPtr.Zero){Drain();Deliver(cmd,arg);return;}
            if(!ready.Enabled&&!launch)return;
            pending.Enqueue(new KeyValuePair<ShelfCommand,int>(cmd,arg));
            if(!ready.Enabled){
                try{child=UserFiles.StartShelf(parent);attempts=0;ready.Start();}
                catch {pending.Clear();throw;}
            }
        }
        internal void Disable(){
            pending.Clear();
            if(Handle!=IntPtr.Zero){
                IntPtr present;
                if(SendMessageTimeout(Handle,Message,(IntPtr)(int)ShelfCommand.HasText,IntPtr.Zero,2,1200,out present)!=IntPtr.Zero && present!=IntPtr.Zero){
                    Deliver(ShelfCommand.Sync,0);return;
                }
                int old=child;Deliver(ShelfCommand.Quit,0);child=0;ready.Stop();
                if(old!=parent)try{using(var p=Process.GetProcessById(old))p.WaitForExit(1200);}catch(ArgumentException){}
            }else if(ready.Enabled)pending.Enqueue(new KeyValuePair<ShelfCommand,int>(ShelfCommand.Quit,0));
        }
        public void Dispose(){Send(ShelfCommand.Quit);ready.Dispose();}
    }

    internal sealed class ShelfHost : ApplicationContext
    {
        private sealed class Receiver : NativeWindow,IDisposable
        {
            private readonly Action<ShelfCommand,int> run;
            internal Func<bool> IsDragging;
            internal Func<bool> HasText;
            internal Receiver(int pid,Action<ShelfCommand,int> run){this.run=run;CreateHandle(new CreateParams{Caption=ShelfClient.Title(pid)});}
            protected override void WndProc(ref Message m){
                if(m.Msg==ShelfClient.Message){
                    var command=(ShelfCommand)m.WParam.ToInt32();
                    if(command==ShelfCommand.HasText){m.Result=HasText!=null&&HasText()?(IntPtr)1:IntPtr.Zero;return;}
                    if(command==ShelfCommand.HideForCapture && IsDragging!=null && IsDragging()){m.Result=IntPtr.Zero;return;}
                    run(command,unchecked((int)m.LParam.ToInt64()));m.Result=(IntPtr)1;return;
                }
                base.WndProc(ref m);
            }
            public void Dispose(){DestroyHandle();}
        }
        [DllImport("kernel32.dll",SetLastError=true)] private static extern SafeWaitHandle OpenProcess(uint access,bool inherit,int pid);
        private readonly Receiver receiver;
        private readonly TransferPanel panel;
        private readonly EdgeBubble bubble;
        private readonly Icon icon;
        private readonly string root,pictures;
        private readonly EventWaitHandle parentWait=new EventWaitHandle(false,EventResetMode.ManualReset);
        private readonly RegisteredWaitHandle parentExit;
        private readonly System.Windows.Forms.Timer parentCheck;
        private bool enabled, captured, resumePanel;
        private bool shelfDisabled;
        private Size shelfSize, configuredSize;

        internal ShelfHost(int parent,string root,string pictures){
            using(var user=WindowsIdentity.GetCurrent())if(new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
                throw new InvalidOperationException("The transfer shelf requires standard user privileges.");
            this.root=root;this.pictures=pictures;
            var storage=new ShotStorage(root,pictures);Words.Use(storage.Language);enabled=storage.ShowBubble;shelfSize=configuredSize=storage.ShelfSize;
            icon=FrameCutIcon.Load(32);
            panel=new TransferPanel(storage,icon,shot=>{
                byte[] key=HistoryKey(shot.Path); if(key==null)return;
                IntPtr target=ShelfClient.FindWindow(null,"FrameCut commands");
                if(target!=IntPtr.Zero)Native.PostMessage(target,ShelfClient.PinMessage,(IntPtr)BitConverter.ToInt32(key,0),(IntPtr)BitConverter.ToInt32(key,4));
            });
            panel.ResizeEnd+=delegate{
                int dpi=Native.DpiForWindow(panel.Handle);
                shelfSize=ShelfSizing.Clamp(new Size(panel.ClientSize.Width*96/dpi,panel.ClientSize.Height*96/dpi));
                ShelfSizing.Apply(panel,shelfSize,Screen.FromControl(panel).WorkingArea);
            };
            bubble=new EdgeBubble(root,()=>{if(panel.Visible)panel.Hide();else ShowPanel(false);});
            panel.VisibleChanged+=delegate{if(!panel.Visible && enabled&&!captured)bubble.Arm();};
            panel.NoteClosed+=delegate{if(shelfDisabled)panel.BeginInvoke((Action)(()=>{if(shelfDisabled&&!panel.HasNote)ExitThread();}));};
            bubble.AutoTuck=storage.ShelfTuck;panel.ShowTargets=storage.ShelfTargets;
            var ui=panel.Handle;
            var parentHandle=OpenProcess(0x00100000,false,parent);
            if(parentHandle.IsInvalid){
                parentHandle.Dispose();
                // Some administrator accounts do not grant SYNCHRONIZE to a medium process.
                // Normal exit still sends Quit; this infrequent fallback only collects an orphan after a crash.
                parentCheck=new System.Windows.Forms.Timer {Interval=30000};
                parentCheck.Tick+=delegate{try{using(var proc=Process.GetProcessById(parent)){}}
                    catch(ArgumentException){ExitThread();}};
                parentCheck.Start();
            }else{
                var original=parentWait.SafeWaitHandle;
                parentWait.SafeWaitHandle=parentHandle;original.Dispose();
                parentExit=ThreadPool.RegisterWaitForSingleObject(parentWait,delegate{
                    try{panel.BeginInvoke((Action)ExitThread);}catch(InvalidOperationException){}
                },null,-1,true);
            }
            receiver=new Receiver(parent,Run){IsDragging=()=>panel.InDrag,HasText=()=>panel.HasNote};
        }
        internal static byte[] HistoryKey(string path){
            string name=Path.GetFileNameWithoutExtension(path);int pos=name.LastIndexOf('_');Guid id;
            return pos>=0 && Guid.TryParseExact(name.Substring(pos+1),"N",out id)?id.ToByteArray():null;
        }
        private void Reveal(bool favorites){
            captured=false;resumePanel=false;
            if(enabled){bubble.Reveal(false);bubble.Show();bubble.Arm();}
            ShowPanel(favorites,true);
        }
        private void ShowPanel(bool favorites,bool recall=false){
            if(captured)return;
            if(favorites)panel.ShowFavorites();else panel.RefreshItems();
            if(panel.WindowState==FormWindowState.Minimized)panel.WindowState=FormWindowState.Normal;
            Rectangle current=Screen.FromPoint(Cursor.Position).WorkingArea;
            if(!panel.Visible || recall && !current.IntersectsWith(panel.Bounds)){
                Rectangle anchor=enabled && current.IntersectsWith(bubble.Bounds)?bubble.Bounds:new Rectangle(Cursor.Position,Size.Empty);
                Rectangle area=Screen.FromRectangle(anchor).WorkingArea;
                ShelfSizing.Apply(panel,shelfSize,area);
                int x=anchor.Left+anchor.Width/2>area.Left+area.Width/2?anchor.Left-panel.Width-6:anchor.Right+6;
                panel.Location=new Point(Theme.Clamp(x,area.Left,area.Right-panel.Width),
                    Theme.Clamp(anchor.Top,area.Top,area.Bottom-panel.Height));
            }
            if(!panel.Visible)panel.Show();
            panel.BringToFront();panel.Activate();
        }
        private void Run(ShelfCommand cmd,int arg){
            switch(cmd){
            case ShelfCommand.Sync:
                var prefs=new ShotStorage(root,pictures);
                shelfDisabled=!prefs.ShelfEnabled;
                if(shelfDisabled){
                    enabled=false;resumePanel=false;panel.Hide();bubble.Hide();
                    if(!panel.HasNote)panel.BeginInvoke((Action)ExitThread);
                    break;
                }
                enabled=prefs.ShowBubble;bubble.AutoTuck=prefs.ShelfTuck;panel.ShowTargets=prefs.ShelfTargets;
                if(configuredSize!=prefs.ShelfSize){
                    shelfSize=configuredSize=prefs.ShelfSize;
                    ShelfSizing.Apply(panel,shelfSize,Screen.FromControl(panel.Visible?(Control)panel:bubble).WorkingArea);
                }
                if(!captured && enabled){bubble.Show();bubble.Arm();}else bubble.Hide();
                if(panel.Visible)panel.RefreshItems();break;
            case ShelfCommand.Locate: captured=false;resumePanel=false;enabled=true;bubble.Reveal(true);bubble.Show();bubble.Arm();break;
            case ShelfCommand.Reveal: Reveal(false);break;
            case ShelfCommand.SelectFavorite: Reveal(true);panel.SelectFavorite(arg);break;
            case ShelfCommand.Favorites: Reveal(true);break;
            case ShelfCommand.Collect:
                bool active=panel.Visible && panel.ContainsFocus;
                Reveal(!active);if(active)panel.AddAction();break;
            case ShelfCommand.HideForCapture:
                if(!captured)resumePanel=panel.Visible;
                captured=true;panel.Hide();bubble.Hide();panel.CaptureText(true);break;
            case ShelfCommand.Restore:
                captured=false;panel.CaptureText(false);if(enabled){bubble.Show();bubble.Arm();}if(resumePanel){resumePanel=false;ShowPanel(false);}break;
            case ShelfCommand.Quit: panel.BeginInvoke((Action)ExitThread);break;
            }
        }
        protected override void Dispose(bool disposing){
            if(disposing){if(parentExit!=null)parentExit.Unregister(null);if(parentCheck!=null)parentCheck.Dispose();parentWait.Dispose();receiver.Dispose();panel.Dispose();bubble.Dispose();icon.Dispose();}
            base.Dispose(disposing);
        }
    }

    internal sealed class EdgeBubble : Form
    {
        private readonly string positionFile;
        private readonly Action open;
        private readonly System.Windows.Forms.Timer idle=new System.Windows.Forms.Timer{Interval=1800};
        private Point down,start;
        private bool pressing,moved,right=true,folded;
        private Rectangle area;
        private int top;
        private int Side {get{return Math.Max(46,Native.DpiForWindow(Handle)*52/96);}}
        internal EdgeBubble(string root,Action open){
            this.open=open;positionFile=Path.Combine(root,"shelf-position.txt");
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;BackColor=Theme.Green;Cursor=Cursors.Hand;Text=Words.Pick("一帧中转站","FrameCut shelf");
            area=Screen.FromPoint(Cursor.Position).WorkingArea;top=area.Top+area.Height/3;
            if(File.Exists(positionFile)){
                var p=File.ReadAllLines(positionFile);int y;
                if(p.Length==3 && int.TryParse(p[2],out y)){
                    foreach(var display in Screen.AllScreens)if(display.DeviceName==p[0])area=display.WorkingArea;
                    right=p[1]=="R";top=area.Top+(int)(area.Height*(Theme.Clamp(y,0,1000)/1000.0));
                }
            }
            idle.Tick+=delegate{idle.Stop();if(!pressing&&Visible&&!Bounds.Contains(Cursor.Position)){folded=true;DockSide();}};
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=DisplayChanged;
            DockSide();
        }
        private void DisplayChanged(object o,EventArgs e){
            if(IsDisposed||!IsHandleCreated)return;
            try{BeginInvoke((Action)delegate{if(!IsDisposed)Reveal(false);});}catch(InvalidOperationException){}
        }
        internal void Reveal(bool reset){
            idle.Stop();folded=false;
            var display=reset?Screen.FromPoint(Cursor.Position):Screen.FromRectangle(Bounds);
            if(reset||!display.WorkingArea.IntersectsWith(area)){right=true;top=display.WorkingArea.Top+display.WorkingArea.Height/3;}
            area=display.WorkingArea;
            DockSide();
            if(reset)Persist();
            if(Visible)Arm();
        }
        private void Persist(){
            try{var display=Screen.FromRectangle(Bounds);AtomicText.Write(positionFile,new[]{display.DeviceName,right?"R":"L",
                ((int)((top-area.Top)*1000.0/Math.Max(1,area.Height))).ToString(CultureInfo.InvariantCulture)});}
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {get{var cp=base.CreateParams;cp.ExStyle|=0x80;return cp;}}
        private bool autoTuck=true;
        internal bool AutoTuck {set{autoTuck=value;if(!value&&folded){folded=false;DockSide();}Arm();}}
        internal void Arm(){idle.Stop();if(autoTuck&&Visible&&!folded)idle.Start();}
        private void DockSide(){
            int size=Side,w=folded?Math.Max(28,(size*3)/5):size;
            top=Theme.Clamp(top,area.Top,area.Bottom-size);
            Bounds=new Rectangle(right?area.Right-w:area.Left,top,w,size);
            using(var path=Glass.Shape(new RectangleF(0,0,w,size),Math.Max(9,size/4))){
                var old=Region;Region=new Region(path);if(old!=null)old.Dispose();
            }
            Invalidate();
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);idle.Stop();if(folded){folded=false;DockSide();}}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);if(!pressing)Arm();}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            Glass.Surface(g,new RectangleF(1,1,Width-3,Height-3),Side/4,Color.FromArgb(56,107,80),
                Theme.Green,Color.FromArgb(219,240,217));
            if(!folded){
                FrameCutIcon.Draw(g,new Rectangle(2,2,Width-4,Height-4));return;
            }
            int pad=Math.Max(2,Width/12),side=Width-2*pad;
            FrameCutIcon.Draw(g,new Rectangle(pad,(Height-side)/3,side,side));
            float x=Width/2f,y=Height*.81f,dir=right?-1:1;
            using(var pen=new Pen(Theme.Mint,Math.Max(1.6f,Width*.065f)){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}){
                g.DrawLines(pen,new[]{new PointF(x-dir*Width*.08f,y-Width*.12f),new PointF(x+dir*Width*.08f,y),new PointF(x-dir*Width*.08f,y+Width*.12f)});
            }
        }
        protected override void OnMouseDown(MouseEventArgs e){if(e.Button!=MouseButtons.Left)return;idle.Stop();down=Cursor.Position;start=Location;pressing=true;moved=false;Capture=true;}
        protected override void OnMouseMove(MouseEventArgs e){
            if(!pressing)return;var p=Cursor.Position;int dx=p.X-down.X,dy=p.Y-down.Y;
            if(!moved&&Math.Abs(dx)+Math.Abs(dy)<SystemInformation.DragSize.Width)return;
            moved=true;Location=new Point(start.X+dx,start.Y+dy);
        }
        protected override void OnMouseUp(MouseEventArgs e){
            if(!pressing||e.Button!=MouseButtons.Left)return;pressing=false;Capture=false;
            if(moved){var display=Screen.FromPoint(Cursor.Position);area=display.WorkingArea;right=Cursor.Position.X>=area.Left+area.Width/2;
                top=Top;DockSide();Persist();}
            else open();Arm();
        }
        protected override void Dispose(bool disposing){if(disposing){Microsoft.Win32.SystemEvents.DisplaySettingsChanged-=DisplayChanged;idle.Dispose();}base.Dispose(disposing);}
    }
}

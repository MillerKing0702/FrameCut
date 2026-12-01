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
    internal enum ShelfCommand { Sync=1, Favorites, Collect, HideForCapture, Restore, Quit, SelectFavorite }
    internal sealed class ShelfClient : IDisposable
    {
        internal static readonly int Message=Native.RegisterWindowMessage("FrameCut.Shelf.Command");
        internal static readonly int PinMessage=Native.RegisterWindowMessage("FrameCut.History.Pin");
        internal static string Title(int pid){return "FrameCut.Shelf."+pid;}
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern IntPtr FindWindow(string type,string title);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("user32.dll",SetLastError=true)] private static extern IntPtr SendMessageTimeout(IntPtr hwnd,int msg,IntPtr wp,
            IntPtr lp,uint flags,uint timeout,out IntPtr result);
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
            if(h!=IntPtr.Zero && (SendMessageTimeout(h,Message,(IntPtr)(int)cmd,(IntPtr)arg,2,1000,out result)==IntPtr.Zero || result==IntPtr.Zero)
                && cmd==ShelfCommand.HideForCapture) throw new IOException(Words.Pick("中转站未响应，请重试截图。","Shelf is busy; try capture again."));
        }
        internal event Action Failed;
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
        public void Dispose(){Send(ShelfCommand.Quit);ready.Dispose();}
    }

    internal sealed class ShelfHost : ApplicationContext
    {
        private sealed class Receiver : NativeWindow,IDisposable
        {
            private readonly Action<ShelfCommand,int> run;
            internal Func<bool> IsDragging;
            internal Receiver(int pid,Action<ShelfCommand,int> run){this.run=run;CreateHandle(new CreateParams{Caption=ShelfClient.Title(pid)});}
            protected override void WndProc(ref Message m){
                if(m.Msg==ShelfClient.Message){
                    var command=(ShelfCommand)m.WParam.ToInt32();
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

        internal ShelfHost(int parent,string root,string pictures){
            using(var user=WindowsIdentity.GetCurrent())if(new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
                throw new InvalidOperationException("The transfer shelf requires standard user privileges.");
            this.root=root;this.pictures=pictures;
            var storage=new ShotStorage(root,pictures);Words.Use(storage.Language);enabled=storage.ShowBubble;
            using(var stream=typeof(ShelfHost).Assembly.GetManifestResourceStream("FrameCut.ico"))
            using(var image=new Icon(stream))icon=(Icon)image.Clone();
            panel=new TransferPanel(storage,icon,shot=>{
                byte[] key=HistoryKey(shot.Path); if(key==null)return;
                IntPtr target=ShelfClient.FindWindow(null,"FrameCut commands");
                if(target!=IntPtr.Zero)Native.PostMessage(target,ShelfClient.PinMessage,(IntPtr)BitConverter.ToInt32(key,0),(IntPtr)BitConverter.ToInt32(key,4));
            });
            bubble=new EdgeBubble(icon,root,()=>{if(panel.Visible)panel.Hide();else ShowPanel(false);});
            panel.VisibleChanged+=delegate{if(!panel.Visible && enabled&&!captured)bubble.Arm();};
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
            receiver=new Receiver(parent,Run){IsDragging=()=>panel.InDrag};
        }
        internal static byte[] HistoryKey(string path){
            string name=Path.GetFileNameWithoutExtension(path);int pos=name.LastIndexOf('_');Guid id;
            return pos>=0 && Guid.TryParseExact(name.Substring(pos+1),"N",out id)?id.ToByteArray():null;
        }
        private void ShowPanel(bool favorites){
            if(captured)return;
            if(favorites)panel.ShowFavorites();else panel.RefreshItems();
            if(!panel.Visible){
                Rectangle anchor=enabled?bubble.Bounds:new Rectangle(Cursor.Position,Size.Empty);
                Rectangle area=Screen.FromRectangle(anchor).WorkingArea;
                int x=anchor.Left+anchor.Width/2>area.Left+area.Width/2?anchor.Left-panel.Width-6:anchor.Right+6;
                panel.Location=new Point(Theme.Clamp(x,area.Left,area.Right-panel.Width),
                    Theme.Clamp(anchor.Top,area.Top,area.Bottom-panel.Height));
                panel.Show();
            }
            panel.Activate();
        }
        private void Run(ShelfCommand cmd,int arg){
            switch(cmd){
            case ShelfCommand.Sync:
                enabled=new ShotStorage(root,pictures).ShowBubble;
                if(!captured && enabled){bubble.Show();bubble.Arm();}else bubble.Hide();
                if(panel.Visible)panel.RefreshItems();break;
            case ShelfCommand.SelectFavorite: ShowPanel(true);panel.SelectFavorite(arg);break;
            case ShelfCommand.Favorites: ShowPanel(true);break;
            case ShelfCommand.Collect:
                bool active=panel.Visible && panel.ContainsFocus;
                ShowPanel(!active);if(active)panel.AddAction();break;
            case ShelfCommand.HideForCapture:
                if(!captured)resumePanel=panel.Visible;
                captured=true;panel.Hide();bubble.Hide();break;
            case ShelfCommand.Restore:
                captured=false;if(enabled){bubble.Show();bubble.Arm();}if(resumePanel){resumePanel=false;ShowPanel(false);}break;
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
        private readonly Icon icon;
        private readonly string positionFile;
        private readonly Action open;
        private readonly System.Windows.Forms.Timer idle=new System.Windows.Forms.Timer{Interval=1800};
        private Point down,start;
        private bool pressing,moved,right=true,folded;
        private Rectangle area;
        private int top;
        private int Side { get {return Math.Max(36,Native.DpiForWindow(Handle)*42/96);} }
        internal EdgeBubble(Icon icon,string root,Action open){
            this.icon=icon;this.open=open;positionFile=Path.Combine(root,"shelf-position.txt");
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
            DockSide();
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {get{var cp=base.CreateParams;cp.ExStyle|=0x80;return cp;}}
        internal void Arm(){idle.Stop();if(Visible&&!folded)idle.Start();}
        private void DockSide(){
            int size=Side,w=folded?Math.Max(12,size/3):size;
            top=Theme.Clamp(top,area.Top,area.Bottom-size);
            Bounds=new Rectangle(right?area.Right-w:area.Left,top,w,size);Invalidate();
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);idle.Stop();if(folded){folded=false;DockSide();}}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);if(!pressing)Arm();}
        protected override void OnPaint(PaintEventArgs e){
            if(folded){using(var pen=new Pen(Theme.Mint,2)){int x=Width/2;e.Graphics.DrawLine(pen,x,Height/3,x,Height*2/3);}return;}
            int pad=Side/6;e.Graphics.DrawIcon(icon,new Rectangle(pad,pad,Width-2*pad,Height-2*pad));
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
                top=Top;DockSide();try{AtomicText.Write(positionFile,new[]{display.DeviceName,right?"R":"L",
                    ((int)((top-area.Top)*1000.0/area.Height)).ToString(CultureInfo.InvariantCulture)});}catch(IOException){}}
            else open();Arm();
        }
        protected override void Dispose(bool disposing){if(disposing)idle.Dispose();base.Dispose(disposing);}
    }
}

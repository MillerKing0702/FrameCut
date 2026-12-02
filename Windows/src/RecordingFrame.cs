using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class RecordingFrame : Form
    {
        [Flags] internal enum Grip { None=0, Left=1, Top=2, Right=4, Bottom=8, Move=16 }
        [DllImport("user32.dll")]private static extern bool SetWindowDisplayAffinity(IntPtr window,uint flags);
        [DllImport("user32.dll")]private static extern uint GetMessagePos();
        private static Point MouseMessagePoint(){
            // The HWND can move between queuing and dispatching mouse input. Use the message's original desktop point.
            uint pos=GetMessagePos();return new Point(unchecked((short)pos),unchecked((short)(pos>>16)));
        }
        internal static bool ExcludeFromCapture(IntPtr window){
            return Environment.OSVersion.Version.Build>=19041 && SetWindowDisplayAffinity(window,0x11);
        }

        private readonly Action<Rectangle> change;
        private readonly bool excluded;
        private Rectangle source,ring,hole,handle,initial,dragMonitor;
        private Point press;
        private Grip dragging;
        private int dpi;
        internal bool Excluded {get{return excluded;}}
        internal Rectangle MoveHandle {get{return handle.IsEmpty?Rectangle.Empty:RectangleToScreen(handle);}}

        internal RecordingFrame(Action<Rectangle> change,bool exteriorOnly){
            this.change=change;
            Text=Words.Pick("录制范围","Recording area");
            AccessibleDescription=Words.Pick("拖把手移动，拖边或角调整范围","Drag the grip to move, or an edge or corner to resize");
            FormBorderStyle=FormBorderStyle.None;TopMost=true;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.None;BackColor=Color.FromArgb(21,76,56);
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint,true);
            excluded=!exteriorOnly && ExcludeFromCapture(Handle);
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {
            get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x80;return p;} // no activation, tool window
        }
        private int Px(int value){return Math.Max(1,(value*dpi+48)/96);}
        private static Rectangle Local(Rectangle r,Point origin){r.Offset(-origin.X,-origin.Y);return r;}

        internal void Place(Rectangle area){
            var screen=Screen.FromRectangle(area).Bounds;
            int nextDpi=Native.DpiForWindow(Handle);
            bool scaleChanged=nextDpi!=dpi;dpi=nextDpi;
            int border=Px(5),inner=excluded?Px(3):0;
            Rectangle outer=Rectangle.Inflate(area,border,border);
            int w=Math.Min(Px(48),screen.Width),h=Px(12);
            int x=Theme.Clamp(area.Left+(area.Width-w)/2,screen.Left,screen.Right-w);
            Rectangle grip=new Rectangle(x,outer.Top-h,w,h);
            if(grip.Top<screen.Top){
                grip.Y=outer.Bottom;
                if(grip.Bottom>screen.Bottom){
                    int y=Theme.Clamp(area.Top+(area.Height-w)/2,screen.Top,screen.Bottom-w);
                    if(outer.Left-h>=screen.Left)grip=new Rectangle(outer.Left-h,y,h,w);
                    else if(outer.Right+h<=screen.Right)grip=new Rectangle(outer.Right,y,h,w);
                    else if(excluded)grip.Y=area.Top;
                    else grip=Rectangle.Empty;
                }
            }
            Rectangle bounds=Rectangle.Intersect(screen,grip.IsEmpty?outer:Rectangle.Union(outer,grip));
            Rectangle newRing=Local(outer,bounds.Location);
            Rectangle newHole=Local(Rectangle.Inflate(area,-inner,-inner),bounds.Location);
            Rectangle newGrip=grip.IsEmpty?Rectangle.Empty:Local(grip,bounds.Location);
            bool newShape=Region==null||scaleChanged||newRing!=ring||newHole!=hole||newGrip!=handle||bounds.Size!=Size;
            source=area;ring=newRing;hole=newHole;handle=newGrip;
            if(Bounds!=bounds)Bounds=bounds;
            if(newShape){
                var shape=new Region(ring);
                if(hole.Width>0&&hole.Height>0)shape.Exclude(hole);
                if(!handle.IsEmpty)shape.Union(handle);
                var old=Region;Region=shape;if(old!=null)old.Dispose();
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            Rectangle outline=Local(source,Bounds.Location);
            if(!excluded)outline.Inflate(Px(2),Px(2));
            using(var pen=new Pen(Color.FromArgb(130,245,170),Px(2))){
                if(outline.Width>0&&outline.Height>0)e.Graphics.DrawRectangle(pen,outline.X,outline.Y,outline.Width-1,outline.Height-1);
                int length=Math.Min(Px(10),(Math.Min(outline.Width,outline.Height)-1)/2);
                if(length>1){
                    pen.Color=Color.FromArgb(229,255,235);pen.Width=Px(3);
                    for(int corner=0;corner<4;corner++){
                        bool left=(corner&1)==0,top=(corner&2)==0;
                        int x=left?outline.Left:outline.Right-1,y=top?outline.Top:outline.Bottom-1;
                        e.Graphics.DrawLine(pen,x,y,x+(left?length:-length),y);
                        e.Graphics.DrawLine(pen,x,y,x,y+(top?length:-length));
                    }
                }
            }
            if(!handle.IsEmpty){
                if(handle.Width>=handle.Height)e.Graphics.FillRectangle(Brushes.White,handle.Left+handle.Width/4,handle.Top+handle.Height/2-Px(1),handle.Width/2,Px(2));
                else e.Graphics.FillRectangle(Brushes.White,handle.Left+handle.Width/2-Px(1),handle.Top+handle.Height/4,Px(2),handle.Height/2);
            }
        }

        private Grip Hit(Point local){
            if(handle.Contains(local))return Grip.Move;
            Point p=PointToScreen(local);
            int corner=Px(13);
            int left=Math.Abs(p.X-source.Left),right=Math.Abs(p.X-(source.Right-1));
            int top=Math.Abs(p.Y-source.Top),bottom=Math.Abs(p.Y-(source.Bottom-1));
            Grip edge=Grip.None;
            if(Math.Min(left,right)<=corner)edge|=left<=right?Grip.Left:Grip.Right;
            if(Math.Min(top,bottom)<=corner)edge|=top<=bottom?Grip.Top:Grip.Bottom;
            return edge;
        }
        private static Cursor Pointer(Grip g){
            if(g==Grip.Move)return Cursors.SizeAll;
            if(g==Grip.Left||g==Grip.Right)return Cursors.SizeWE;
            if(g==Grip.Top||g==Grip.Bottom)return Cursors.SizeNS;
            if(g==(Grip.Left|Grip.Top)||g==(Grip.Right|Grip.Bottom))return Cursors.SizeNWSE;
            return g==Grip.None?Cursors.Default:Cursors.SizeNESW;
        }
        internal static Rectangle DragBounds(Rectangle start,Grip g,int dx,int dy,Rectangle monitor){
            if(g==Grip.Move){
                int w=Math.Min(start.Width,monitor.Width),h=Math.Min(start.Height,monitor.Height);
                return new Rectangle(Theme.Clamp(start.Left+dx,monitor.Left,monitor.Right-w),
                    Theme.Clamp(start.Top+dy,monitor.Top,monitor.Bottom-h),w,h);
            }
            int l=start.Left,r=start.Right,t=start.Top,b=start.Bottom;
            if((g&Grip.Left)!=0)l=Theme.Clamp(l+dx,monitor.Left,r-1);
            if((g&Grip.Right)!=0)r=Theme.Clamp(r+dx,l+1,monitor.Right);
            if((g&Grip.Top)!=0)t=Theme.Clamp(t+dy,monitor.Top,b-1);
            if((g&Grip.Bottom)!=0)b=Theme.Clamp(b+dy,t+1,monitor.Bottom);
            return Rectangle.FromLTRB(l,t,r,b);
        }
        protected override void OnMouseDown(MouseEventArgs e){
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left)return;
            dragging=Hit(e.Location);
            if(dragging==Grip.None)return;
            press=MouseMessagePoint();initial=source;dragMonitor=Screen.FromRectangle(source).Bounds;
            Capture=true;Cursor=Pointer(dragging);
        }
        private void DragTo(Point p){
            Rectangle monitor=dragging==Grip.Move?Screen.FromPoint(p).Bounds:dragMonitor;
            Rectangle next=DragBounds(initial,dragging,p.X-press.X,p.Y-press.Y,monitor);
            if(next!=source)change(next);
        }
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);
            if(dragging==Grip.None)Cursor=Pointer(Hit(e.Location));
            else if((e.Button&MouseButtons.Left)!=0)DragTo(MouseMessagePoint());
        }
        protected override void OnMouseUp(MouseEventArgs e){
            base.OnMouseUp(e);
            if(e.Button!=MouseButtons.Left||dragging==Grip.None)return;
            DragTo(MouseMessagePoint());dragging=Grip.None;Capture=false;
        }
        protected override void OnMouseCaptureChanged(EventArgs e){
            base.OnMouseCaptureChanged(e);if(!Capture)dragging=Grip.None;
        }
    }
}

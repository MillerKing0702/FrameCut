using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal static class Glass
    {
        internal static readonly Color Ink=Color.FromArgb(30,39,59), Muted=Color.FromArgb(88,102,126),
            Accent=Color.FromArgb(65,81,170), Canvas=Color.FromArgb(240,244,251);
        internal static int Px(Control c,int value){return (int)Math.Round(value*(c.IsHandleCreated?Native.DpiForWindow(c.Handle):96)/96.0);}
        internal static GraphicsPath Shape(RectangleF r,float radius){
            var path=new GraphicsPath();float d=Math.Min(radius*2,Math.Min(r.Width,r.Height));
            if(d<1){path.AddRectangle(r);return path;}
            path.AddArc(r.Left,r.Top,d,d,180,90);path.AddArc(r.Right-d,r.Top,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.Left,r.Bottom-d,d,d,90,90);path.CloseFigure();return path;
        }
        internal static void Surface(Graphics g,RectangleF r,float radius,Color top,Color bottom,Color edge){
            if(r.Width<2||r.Height<2)return;
            using(var path=Shape(r,radius))using(var fill=new LinearGradientBrush(r,top,bottom,85f))
            using(var rim=new Pen(edge)){g.FillPath(fill,path);g.DrawPath(rim,path);}
        }
        internal static void Wash(Graphics g,Rectangle canvas,Rectangle paint){
            if(canvas.Width<1||canvas.Height<1)return;
            using(var brush=new LinearGradientBrush(canvas,Color.FromArgb(214,238,246),Color.FromArgb(229,219,249),22f))
                g.FillRectangle(brush,paint);
            using(var brush=new LinearGradientBrush(canvas,Color.FromArgb(0,255,255,255),Color.FromArgb(230,248,250,253),88f))
                g.FillRectangle(brush,paint);
        }
        // Rounded controls must replace their entire native backing surface after a layout or state change.
        internal static void Under(Graphics g,Control control){
            Control p=control.Parent;Point offset=control.Location;
            while(p!=null){
                if(p is GlassForm){
                    Wash(g,new Rectangle(-offset.X,-offset.Y,p.ClientSize.Width,p.ClientSize.Height),control.ClientRectangle);break;
                }
                if(p.BackColor.A==255 && !(p is GlassSwitch)){
                    g.Clear(p.BackColor);break;
                }
                offset.Offset(p.Left,p.Top);p=p.Parent;
            }
            if(p==null)g.Clear(Canvas);
            var segment=control.Parent as GlassSwitch;
            if(segment!=null){
                var r=new RectangleF(-control.Left,-control.Top,segment.Width-1,segment.Height-1);
                Surface(g,r,Px(segment,12),Color.FromArgb(215,225,240),Color.FromArgb(231,237,246),Color.FromArgb(202,214,231));
            }
        }
        internal static void Mark(Graphics g,RectangleF r){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Surface(g,r,r.Width*.29f,Color.FromArgb(126,150,244),Color.FromArgb(68,87,179),Color.FromArgb(192,206,255));
            using(var pen=new Pen(Color.White,r.Width*.072f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}){
                float x=r.Left,y=r.Top,w=r.Width;
                g.DrawLines(pen,new[]{new PointF(x+w*.29f,y+w*.58f),new PointF(x+w*.29f,y+w*.30f),new PointF(x+w*.59f,y+w*.30f)});
                g.DrawLines(pen,new[]{new PointF(x+w*.42f,y+w*.71f),new PointF(x+w*.71f,y+w*.71f),new PointF(x+w*.71f,y+w*.42f)});
            }
        }
        internal static Label Label(string text,float size,bool bold=false){
            return new Label{AutoSize=true,Text=text,BackColor=Color.Transparent,ForeColor=bold?Ink:Muted,
                Font=Theme.Font(size,bold?FontStyle.Bold:FontStyle.Regular),Margin=new Padding(0)};
        }
        internal static Button Button(string text,Action action,bool primary=false){
            var b=new GlassButton{Text=text,Primary=primary};b.Click+=delegate{action();};return b;
        }
    }

    internal class GlassForm : Form
    {
        [DllImport("dwmapi.dll")]private static extern int DwmSetWindowAttribute(IntPtr hwnd,int key,ref int value,int bytes);
        protected override void OnHandleCreated(EventArgs e){
            base.OnHandleCreated(e);
            // Unsupported DWM attributes are ignored on older versions of Windows.
            int corners=2,backdrop=2,light=0;
            DwmSetWindowAttribute(Handle,33,ref corners,4);DwmSetWindowAttribute(Handle,38,ref backdrop,4);
            DwmSetWindowAttribute(Handle,20,ref light,4);
        }
        protected override void OnPaintBackground(PaintEventArgs e){
            Glass.Wash(e.Graphics,ClientRectangle,e.ClipRectangle);
        }
    }

    internal sealed class GlassCard : Panel
    {
        internal GlassCard(){DoubleBuffered=true;SetStyle(ControlStyles.SupportsTransparentBackColor,true);
            BackColor=Color.Transparent;Padding=new Padding(12);ResizeRedraw=true;}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            var r=new RectangleF(1,1,Width-3,Height-4);
            Glass.Surface(e.Graphics,r,Glass.Px(this,15),Color.FromArgb(248,255,255,255),Color.FromArgb(225,249,251,255),Color.White);
        }
    }

    internal sealed class GlassButton : Button
    {
        internal bool Primary,Segment,Selected;
        private bool hot,pressed;
        internal GlassButton(){
            FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;AutoSize=true;
            SetStyle(ControlStyles.UserPaint|ControlStyles.SupportsTransparentBackColor|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            BackColor=Color.Transparent;MinimumSize=new Size(66,34);Padding=new Padding(11,2,11,2);Margin=new Padding(3);
            Cursor=Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hot=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hot=pressed=false;Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);pressed=true;Invalidate();}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);pressed=false;Invalidate();}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;Glass.Under(g,this);
            var r=new RectangleF(1,1,Width-3,Height-3);
            bool filled=Primary&&Enabled;
            if(!Segment || Selected || hot){
                Color c1=filled?Color.FromArgb(104,124,224):Color.White;
                Color c2=filled?Color.FromArgb(68,85,179):Color.FromArgb(244,247,252);
                if(pressed || hot && !Segment)c2=filled?Glass.Accent:Color.FromArgb(222,231,249);
                Glass.Surface(g,r,Glass.Px(this,Segment?9:11),c1,c2,filled?Color.FromArgb(90,107,200):Color.FromArgb(207,217,230));
            }
            var color=!Enabled?Color.Gray:filled?Color.White:Segment&&!Selected?Glass.Muted:Glass.Ink;
            TextRenderer.DrawText(g,Text,Font,ClientRectangle,color,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-5,-5));
        }
    }

    internal sealed class GlassSwitch : Panel
    {
        private readonly GlassButton[] buttons=new GlassButton[2];
        internal event Action<int> Changed;
        internal int Index {get;private set;}
        internal GlassSwitch(string first,string second){
            Size=new Size(224,39);BackColor=Color.Transparent;DoubleBuffered=true;
            for(int i=0;i<2;i++){
                int index=i;buttons[i]=new GlassButton{Text=i==0?first:second,Segment=true,Selected=i==0,AutoSize=false,
                    TabIndex=i,AccessibleRole=AccessibleRole.PageTab,Padding=Padding.Empty,Margin=Padding.Empty};
                buttons[i].Click+=delegate{Choose(index);};Controls.Add(buttons[i]);
            }
        }
        internal void Choose(int index){
            if(index==Index)return;Index=index;
            for(int i=0;i<2;i++){buttons[i].Selected=i==index;buttons[i].Invalidate();}
            if(Changed!=null)Changed(index);
        }
        protected override void OnLayout(LayoutEventArgs e){base.OnLayout(e);if(buttons==null||buttons[1]==null)return;
            int pad=Glass.Px(this,3),w=(Width-2*pad)/2;
            for(int i=0;i<2;i++)buttons[i].SetBounds(pad+i*w,pad,w,Height-2*pad);
        }
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;Glass.Under(e.Graphics,this);
            Glass.Surface(e.Graphics,new RectangleF(0,0,Width-1,Height-1),Glass.Px(this,12),
                Color.FromArgb(215,225,240),Color.FromArgb(231,237,246),Color.FromArgb(202,214,231));}
    }

    internal sealed class GlassMark : Control
    {
        internal GlassMark(){SetStyle(ControlStyles.SupportsTransparentBackColor,true);BackColor=Color.Transparent;Size=new Size(42,42);}
        protected override void OnPaint(PaintEventArgs e){float w=Math.Min(Width,Height)-3;Glass.Mark(e.Graphics,new RectangleF(1,1,w,w));}
    }
}

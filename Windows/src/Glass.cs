using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal static class Glass
    {
        internal static readonly Color Ink=Theme.Ink, Muted=Theme.Muted, Accent=Theme.Green,
            Canvas=Color.FromArgb(239,246,239), Sheet=Color.FromArgb(248,251,247),
            Inspector=Color.FromArgb(239,247,239), Line=Color.FromArgb(204,222,208),
            SelectionLight=Color.FromArgb(230,247,222), SelectionShade=Color.FromArgb(207,234,210),
            SelectionRim=Color.FromArgb(150,194,158);
        internal static void SegmentTrack(Graphics g,RectangleF bounds,int radius){
            Surface(g,bounds,radius,Color.FromArgb(196,220,202),Color.FromArgb(220,235,217),Color.FromArgb(179,204,184));
        }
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
            using(var brush=new LinearGradientBrush(canvas,Color.FromArgb(185,222,201),Color.FromArgb(223,237,204),22f))
                g.FillRectangle(brush,paint);
            using(var brush=new LinearGradientBrush(canvas,Color.FromArgb(0,255,255,255),Color.FromArgb(228,245,250,244),88f))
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
                SegmentTrack(g,r,Px(segment,12));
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
            Glass.Surface(e.Graphics,r,Glass.Px(this,15),Color.FromArgb(248,255,255,255),Color.FromArgb(225,246,252,245),Color.White);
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
                Color c1=filled?Color.FromArgb(48,104,78):Color.White;
                Color c2=filled?Theme.Green:Selected?Glass.SelectionLight:Glass.Sheet;
                if(pressed || hot && !Segment)c2=filled?Glass.Accent:Glass.SelectionShade;
                Glass.Surface(g,r,Glass.Px(this,Segment?9:11),c1,c2,filled?Theme.Green:Selected?Glass.SelectionRim:Glass.Line);
            }
            var color=!Enabled?Color.Gray:filled?Color.White:Segment&&!Selected?Glass.Muted:Glass.Ink;
            TextRenderer.DrawText(g,Text,Font,ClientRectangle,color,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-5,-5));
        }
    }

    internal sealed class GlassSwitch : Panel
    {
        private readonly GlassButton[] buttons;
        internal event Action<int> Changed;
        internal int Index {get;private set;}
        internal GlassSwitch(params string[] labels){
            buttons=new GlassButton[labels.Length];
            Size=new Size(labels.Length==2?224:252,39);BackColor=Color.Transparent;DoubleBuffered=true;
            for(int i=0;i<labels.Length;i++){
                int index=i;buttons[i]=new GlassButton{Text=labels[i],Segment=true,Selected=i==0,AutoSize=false,
                    TabIndex=i,AccessibleRole=AccessibleRole.PageTab,Padding=Padding.Empty,Margin=Padding.Empty};
                buttons[i].Click+=delegate{Choose(index);};Controls.Add(buttons[i]);
            }
        }
        internal void Choose(int index){
            if(index==Index)return;Index=index;
            for(int i=0;i<buttons.Length;i++){buttons[i].Selected=i==index;buttons[i].Invalidate();}
            if(Changed!=null)Changed(index);
        }
        protected override void OnLayout(LayoutEventArgs e){base.OnLayout(e);if(buttons==null||buttons[buttons.Length-1]==null)return;
            int pad=Glass.Px(this,3),w=(Width-2*pad)/buttons.Length;
            for(int i=0;i<buttons.Length;i++)buttons[i].SetBounds(pad+i*w,pad,w,Height-2*pad);
        }
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;Glass.Under(e.Graphics,this);
            Glass.SegmentTrack(e.Graphics,new RectangleF(0,0,Width-1,Height-1),Glass.Px(this,12));}
    }

    internal static class FrameCutIcon
    {
        internal static Icon Load(int pixels){
            using(var stream=typeof(FrameCutIcon).Assembly.GetManifestResourceStream("FrameCut.ico"))
            using(var icon=new Icon(stream,pixels,pixels))return (Icon)icon.Clone();
        }

        // All in-app brand surfaces use the same high-resolution artwork as the EXE and tray.
        private static readonly Lazy<Bitmap> artwork=new Lazy<Bitmap>(delegate{
            using(var icon=Load(128))return icon.ToBitmap();
        });

        internal static void Draw(Graphics graphics,Rectangle bounds){
            int side=Math.Min(bounds.Width,bounds.Height);
            if(side<1)return;
            var target=new Rectangle(bounds.X+(bounds.Width-side)/2,bounds.Y+(bounds.Height-side)/2,side,side);
            var state=graphics.Save();
            try{
                graphics.InterpolationMode=InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode=PixelOffsetMode.Half;
                Bitmap image=artwork.Value;
                using(var edges=new System.Drawing.Imaging.ImageAttributes()){
                    edges.SetWrapMode(WrapMode.TileFlipXY);
                    graphics.DrawImage(image,target,0,0,image.Width,image.Height,GraphicsUnit.Pixel,edges);
                }
            }finally{graphics.Restore(state);}
        }
    }

    internal sealed class BrandIcon : Control
    {
        internal BrandIcon(){SetStyle(ControlStyles.SupportsTransparentBackColor,true);BackColor=Color.Transparent;Size=new Size(42,42);}
        protected override void OnPaint(PaintEventArgs e){FrameCutIcon.Draw(e.Graphics,ClientRectangle);}
    }
}

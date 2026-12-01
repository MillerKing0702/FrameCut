using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class PinnedShot : Form
    {
        private readonly Bitmap bitmap;
        private readonly PinSurface surface = new PinSurface();
        private Rectangle pendingZoom;
        private double wheelScale;
        private readonly ContextMenuStrip menu;
        private Point down;
        private Rectangle initial;
        private int horizontal;
        private int vertical;
        private bool passThrough;
        private byte alpha=255;
        internal void SetPassThrough(bool value){
            passThrough=value;if(IsHandleCreated)Native.ClickThrough(Handle,value);
        }
        private bool tracking;
        private bool moved;
        internal bool SelectedPin { get; private set; }
        internal event EventHandler SelectionChanged;

        internal PinnedShot(Bitmap bitmap, Rectangle bounds, Action closeSelected, Action closeAll)
        {
            this.bitmap = bitmap;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Text = Words.Pick("一帧截图 · 贴图", "FrameCut · Pin");
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
            BackColor = Color.FromArgb(18, 34, 28);
            Bounds = bounds;
            menu = new ContextMenuStrip();
            menu.Items.Add(Words.Pick("关闭这张贴图", "Close this pin"), null, delegate { Close(); });
            menu.Items.Add(Words.Pick("取消选中贴图", "Close selected pins"), null, delegate { closeSelected(); });
            menu.Items.Add(Words.Pick("一键取消全部贴图", "Close all pins"), null, delegate { closeAll(); });
            var opacity=new ToolStripMenuItem(Words.Pick("透明度","Opacity"));
            foreach(int percent in new[]{100,75,50,30}){
                int level=percent;
                opacity.DropDownItems.Add(level+"%",null,delegate {alpha=(byte)(255*level/100);surface.Present(Handle,Bounds,PaintFrame,alpha);});
            }
            menu.Items.Add(opacity);
            menu.Items.Add(Words.Pick("鼠标穿透（从托盘恢复）","Click through (restore from tray)"),null,delegate{SetPassThrough(true);});
            ContextMenuStrip = menu;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= 0x80 | 0x80000 | (passThrough?0x20:0); // WS_EX_TOOLWINDOW | WS_EX_LAYERED
                return parameters;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            surface.Present(Handle, Bounds, PaintFrame,alpha);
            base.OnShown(e);
        }

        private void ResizePin(Rectangle target)
        {
            if (target == Bounds) return;
            surface.Present(Handle, target, PaintFrame,alpha);
            UpdateBounds(); // ULW changes the native rectangle without a WinForms layout notification.
        }

        private void FlushZoom()
        {
            Rectangle target = pendingZoom;
            pendingZoom = Rectangle.Empty;
            if (!target.IsEmpty && !IsDisposed && IsHandleCreated) ResizePin(target);
        }

        internal void SetSelected(bool selected)
        {
            if (SelectedPin == selected) return;
            FlushZoom();
            SelectedPin = selected;
            wheelScale = 0;
            if (IsHandleCreated) surface.Present(Handle, Bounds, PaintFrame,alpha);
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        private int Dp(int size) { return (size * Native.DpiForWindow(Handle) + 48) / 96; }

        private void PaintFrame(Graphics g, Rectangle target)
        {
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            int border = Dp(3);
            if (target.Size == bitmap.Size) g.DrawImageUnscaled(bitmap, Point.Empty);
            else g.DrawImage(bitmap, target, 0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel);
            using (var pen = new Pen(SelectedPin ? Theme.Red : Theme.Mint, border)) {
                pen.Alignment = PenAlignment.Inset;
                g.DrawRectangle(pen, 0, 0, target.Width - 1, target.Height - 1);
            }
            using (var pen = new Pen(SelectedPin ? Theme.Red : Theme.Mint, Dp(2))) {
                int s = Dp(12);
                int r = target.Width - 2, b = target.Height - 2;
                g.DrawLines(pen, new[] { new Point(1,s),new Point(1,1),new Point(s,1) });
                g.DrawLines(pen, new[] { new Point(r-s,1),new Point(r,1),new Point(r,s) });
                g.DrawLines(pen, new[] { new Point(1,b-s),new Point(1,b),new Point(s,b) });
                g.DrawLines(pen, new[] { new Point(r-s,b),new Point(r,b),new Point(r,b-s) });
            }
        }

        private int Edge(int coordinate, int length)
        {
            int threshold = Math.Min(length / 2, Dp(18));
            return coordinate < threshold ? -1 : coordinate >= length - threshold ? 1 : 0;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            FlushZoom();
            wheelScale = 0;
            tracking = true;
            moved = false;
            down = Cursor.Position;
            initial = Bounds;
            horizontal = Edge(e.X, Width);
            vertical = Edge(e.Y, Height);
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!tracking) {
                int x = Edge(e.X, Width), y = Edge(e.Y, Height);
                Cursor = x != 0 && y != 0 ? (x == y ? Cursors.SizeNWSE : Cursors.SizeNESW) : Cursors.SizeAll;
                return;
            }
            MoveOrResize(Cursor.Position);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!tracking || e.Button != MouseButtons.Left) return;
            MoveOrResize(Cursor.Position);
            tracking = false;
            Capture = false;
            if (!moved) SetSelected(!SelectedPin);
        }

        private void MoveOrResize(Point p)
        {
            int dx = p.X - down.X, dy = p.Y - down.Y;
            if (!moved && Math.Abs(dx) + Math.Abs(dy) < Dp(4)) return;
            moved = true;
            if (horizontal != 0 && vertical != 0) ResizeFromCorner(dx, dy);
            else {
                Rectangle area = Screen.FromPoint(p).WorkingArea;
                int grip = Dp(28);
                Location = new Point(Theme.Clamp(initial.X + dx, area.Left - Width + grip, area.Right - grip),
                    Theme.Clamp(initial.Y + dy, area.Top, area.Bottom - grip));
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!SelectedPin || tracking || e.Delta == 0) return;
            bool queued = !pendingZoom.IsEmpty;
            Rectangle basis = queued ? pendingZoom : Bounds;
            Point anchor = PointToScreen(e.Location);
            Rectangle area = Screen.FromPoint(anchor).WorkingArea;
            double upper = Math.Min(8, Math.Min(.9 * area.Width / bitmap.Width, .9 * area.Height / bitmap.Height));
            double lower = Math.Min(upper, Math.Max(.125, Math.Min(1, Dp(48) / (double)Math.Max(bitmap.Width,bitmap.Height))));
            if (wheelScale <= 0) wheelScale = basis.Width / (double)bitmap.Width;
            if ((e.Delta > 0 && wheelScale >= upper) || (e.Delta < 0 && wheelScale <= lower)) return;
            double ticks = (double)e.Delta / SystemInformation.MouseWheelScrollDelta;
            wheelScale = Math.Max(lower, Math.Min(upper, wheelScale * Math.Pow(1.15,ticks)));
            int width = Math.Max(1,(int)Math.Round(bitmap.Width*wheelScale));
            int height = Math.Max(1,(int)Math.Round(bitmap.Height*wheelScale));
            int left = anchor.X - (int)Math.Round((anchor.X-basis.Left) * (double)width / basis.Width);
            int top = anchor.Y - (int)Math.Round((anchor.Y-basis.Top) * (double)height / basis.Height);
            pendingZoom = new Rectangle(Theme.Clamp(left,area.Left,area.Right-width),
                Theme.Clamp(top,area.Top,area.Bottom-height),width,height);
            if (!queued) BeginInvoke((Action)FlushZoom);
        }

        private void ResizeFromCorner(int dx, int dy)
        {
            int x = horizontal > 0 ? initial.Left : initial.Right;
            int y = vertical > 0 ? initial.Top : initial.Bottom;
            Rectangle area = Screen.FromPoint(new Point(horizontal > 0 ? x : x - 1, vertical > 0 ? y : y - 1)).WorkingArea;
            int roomX = horizontal > 0 ? area.Right - x : x - area.Left;
            int roomY = vertical > 0 ? area.Bottom - y : y - area.Top;
            double w = initial.Width, h = initial.Height;
            double maximum = Math.Max(1.0, Math.Min(roomX / w, roomY / h));
            double minimum = Math.Min(maximum, Math.Max(Dp(48) / w, Dp(42) / h));
            double factor = 1.0 + (horizontal * w * dx + vertical * h * dy) / (w * w + h * h);
            factor = Math.Max(minimum, Math.Min(maximum, factor));
            int width = (int)Math.Round(w * factor);
            int height = (int)Math.Round(h * factor);
            ResizePin(new Rectangle(horizontal > 0 ? x : x - width, vertical > 0 ? y : y - height, width, height));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { surface.Dispose(); bitmap.Dispose(); menu.Dispose(); }
            base.Dispose(disposing);
        }
    }

    internal sealed class HistoryViewer : Form
    {
        private readonly SavedShot[] shots;
        private readonly FlowLayoutPanel controls;
        private readonly Button previous;
        private readonly Button next;
        private readonly Label position;
        private Bitmap photo;
        private int index;

        private readonly Action<SavedShot[]> favorite;
        internal void FavoriteCurrent(){favorite(new[]{shots[index]});}
        internal HistoryViewer(SavedShot[] shots, int index, Rectangle screen, Action<SavedShot> pin, Action<SavedShot[]> favorite)
        {
            this.shots = shots;
            this.favorite=favorite;
            this.index = index;
            Text = Words.Pick("一帧截图 · 查看历史", "FrameCut · History");
            Font = Theme.Font(10f);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = screen;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.Black;
            DoubleBuffered = true;
            controls = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false, BackColor = Color.FromArgb(29, 43, 38), Padding = new Padding(4) };
            previous = Theme.Button(Words.Pick("← 上一张", "← Previous"), () => Navigate(-1));
            next = Theme.Button(Words.Pick("下一张 →", "Next →"), () => Navigate(1));
            position = new Label { Width = 100, Height = 40, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.White };
            controls.Controls.Add(previous);
            controls.Controls.Add(position);
            controls.Controls.Add(next);
            controls.Controls.Add(Theme.Button(Words.Pick("贴到屏幕","Pin to screen"),delegate{var shot=shots[this.index];Close();pin(shot);}));
            var star=Theme.Button(Words.Pick("收藏","Favorite"),FavoriteCurrent);
            controls.Controls.Add(star);
            controls.Controls.Add(Theme.Button(Words.Pick("关闭", "Close"), Close));
            Controls.Add(controls);
            LoadCurrent();
        }

        private void Navigate(int step)
        {
            int target = index + step;
            if (target < 0 || target >= shots.Length) return;
            index = target;
            LoadCurrent();
        }

        private void LoadCurrent()
        {
            if (photo != null) photo.Dispose();
            photo = null;
            try { photo = ShotStorage.Read(shots[index].Path); }
            catch (IOException) { }
            catch (ArgumentException) { }
            previous.Enabled = index > 0;
            next.Enabled = index < shots.Length - 1;
            position.Text = (index + 1) + " / " + shots.Length;
            Invalidate();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (controls == null) return;
            Size size = controls.GetPreferredSize(Size.Empty);
            controls.Location = new Point(Math.Max(0, (ClientSize.Width - size.Width) / 2),
                Math.Max(0, ClientSize.Height - size.Height - 22));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (photo != null) {
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                e.Graphics.DrawImage(photo, Theme.Fit(photo.Size, ClientRectangle));
            } else TextRenderer.DrawText(e.Graphics, Words.Pick("这张截图已被清理", "This screenshot is no longer available"), Font, ClientRectangle,
                Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        internal bool CanRun(Command action)
        {
            return action == Command.CloseViewer || (action == Command.PreviousImage && index > 0)
                || (action == Command.NextImage && index < shots.Length - 1);
        }

        internal void Run(Command action)
        {
            if (action == Command.CloseViewer) Close();
            if (action == Command.PreviousImage) Navigate(-1);
            if (action == Command.NextImage) Navigate(1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && photo != null) photo.Dispose();
            base.Dispose(disposing);
        }
    }
}

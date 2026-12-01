using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class PinnedShot : Form
    {
        private readonly Bitmap bitmap;
        private readonly ContextMenuStrip menu;
        private Point down;
        private Rectangle initial;
        private int horizontal;
        private int vertical;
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
            ContextMenuStrip = menu;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= 0x80;
                return parameters;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowPosition
        {
            internal IntPtr Window, After;
            internal int X, Y, Width, Height;
            internal uint Flags;
        }

        protected override void WndProc(ref Message message)
        {
            const int wmWindowPosChanging = 0x46;
            const uint noSize = 1, noCopyBits = 0x100;
            if (message.Msg == wmWindowPosChanging && message.LParam != IntPtr.Zero) {
                var position = (WindowPosition)Marshal.PtrToStructure(message.LParam, typeof(WindowPosition));
                if ((position.Flags & noSize) == 0) {
                    position.Flags |= noCopyBits;
                    Marshal.StructureToPtr(position, message.LParam, false);
                }
            }
            base.WndProc(ref message);
        }

        private void ResizePin(Rectangle target)
        {
            if (target == Bounds) return;
            Bounds = target;
            // A scaled bitmap changes every client pixel, including the previous selection border.
            // Complete the full back-buffer before the next wheel or corner-drag event.
            Invalidate();
            Update();
        }

        internal void SetSelected(bool selected)
        {
            if (SelectedPin == selected) return;
            SelectedPin = selected;
            Invalidate();
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        private int Dp(int size) { return (size * Native.DpiForWindow(Handle) + 48) / 96; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            int border = Dp(3);
            if (ClientSize == bitmap.Size) g.DrawImageUnscaled(bitmap, Point.Empty);
            else g.DrawImage(bitmap, ClientRectangle);
            using (var pen = new Pen(SelectedPin ? Theme.Red : Theme.Mint, border)) {
                pen.Alignment = PenAlignment.Inset;
                g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            }
            using (var pen = new Pen(SelectedPin ? Theme.Red : Theme.Mint, Dp(2))) {
                int s = Dp(12);
                int r = ClientSize.Width - 2, b = ClientSize.Height - 2;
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

        private int wheelRemainder;
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!SelectedPin || tracking) return;
            wheelRemainder += e.Delta;
            int steps = wheelRemainder / SystemInformation.MouseWheelScrollDelta;
            if (steps == 0) return;
            wheelRemainder %= SystemInformation.MouseWheelScrollDelta;
            Point anchor = PointToScreen(e.Location);
            Rectangle area = Screen.FromPoint(anchor).WorkingArea;
            double upper = Math.Min(8, Math.Min(.9 * area.Width / bitmap.Width, .9 * area.Height / bitmap.Height));
            double lower = Math.Min(upper, Math.Max(.125, Math.Min(1, Dp(48) / (double)Math.Max(bitmap.Width, bitmap.Height))));
            double current = Width / (double)bitmap.Width;
            if (steps > 0 && current >= upper || steps < 0 && current <= lower) return;
            double scale = Math.Max(lower, Math.Min(upper, current * Math.Pow(1.15, steps)));
            int width = Math.Max(1, (int)Math.Round(bitmap.Width * scale));
            int height = Math.Max(1, (int)Math.Round(bitmap.Height * scale));
            int left = anchor.X - (int)Math.Round(e.X * (double)width / Width);
            int top = anchor.Y - (int)Math.Round(e.Y * (double)height / Height);
            ResizePin(new Rectangle(Theme.Clamp(left, area.Left, area.Right - width),
                Theme.Clamp(top, area.Top, area.Bottom - height), width, height));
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
            if (disposing) { bitmap.Dispose(); menu.Dispose(); }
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

        internal HistoryViewer(SavedShot[] shots, int index, Rectangle screen)
        {
            this.shots = shots;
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

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal enum CaptureAction { Save, Copy, Pin }

    internal sealed class CaptureResult
    {
        internal readonly Bitmap Image;
        internal readonly CaptureAction Action;
        internal readonly Rectangle Bounds;
        internal CaptureResult(Bitmap image, CaptureAction action, Rectangle bounds) { Image = image; Action = action; Bounds = bounds; }
    }

    internal sealed class CaptureOverlay : Form
    {
        private readonly string hint;
        private readonly WindowRegions regions;
        private readonly ShotStorage storage;
        private Font hintFont;
        private Rectangle hintBounds;
        private Rectangle hover;
        private bool mosaic;
        private bool dragged;
        private enum Gesture { None, Select, Move, Resize, Draw }
        [Flags] private enum Edge { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8 }

        private readonly Bitmap frame;
        private readonly Rectangle screen;
        private readonly FlowLayoutPanel tools;
        private readonly Button brushButton;
        private readonly Button pinButton;
        private readonly ToolTip toolTip;
        private readonly ContextMenuStrip brushMenu;
        private readonly List<InkStroke> strokes = new List<InkStroke>();
        private static Color customColor = Color.FromArgb(86, 148, 247);
        private Color ink = Color.FromArgb(255, 69, 69);
        private Rectangle selection;
        private Rectangle initial;
        private Point start;
        private Gesture gesture;
        private Edge edges;
        private bool drawing;
        private InkStroke liveInk;
        private int dpi = 96;
        internal CaptureResult Result { get; private set; }

        internal CaptureOverlay(Bitmap frame, Rectangle screen, ShotStorage storage)
        {
            this.storage = storage;
            if (storage.DetectWindows) regions = new WindowRegions(screen, this, delegate {
                if (gesture == Gesture.None) UpdateHover(PointToClient(Cursor.Position));
            }, frame);
            hint = regions == null ? Words.Pick("拖动框选    Esc 取消", "Drag to select    Esc to cancel") : Words.Pick("单击选框 · 滚轮切换层级 · 拖动自由框选 · Esc 取消", "Click to select · Wheel for parent/detail · Drag to draw · Esc to cancel");
            this.frame = frame;
            this.screen = screen;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = screen;
            TopMost = true;
            ShowInTaskbar = false;
            KeyPreview = true;
            Text = Words.Pick("一帧截图 · 框选", "FrameCut · Capture");
            BackColor = Color.Black;
            DoubleBuffered = true;
            SetStyle(ControlStyles.Opaque, true);
            Cursor = Cursors.Cross;

            tools = new FlowLayoutPanel {
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false, BackColor = Color.FromArgb(237, 246, 240),
                Padding = new Padding(4), Visible = false,
                Font = Theme.Font(10f), Cursor = Cursors.Default
            };
            tools.Controls.Add(Theme.Button(Words.Pick("保存", "Save"), () => Commit(CaptureAction.Save), true));
            brushButton = Theme.Button(Words.Pick("画笔", "Brush"), () => { mosaic = false; SetDrawing(!drawing); });
            tools.Controls.Add(brushButton);
            tools.Controls.Add(Theme.Button(Words.Pick("复制", "Copy"), () => Commit(CaptureAction.Copy)));
            pinButton = Theme.Button("", () => Commit(CaptureAction.Pin));
            pinButton.AutoSize = false;
            pinButton.Padding = Padding.Empty;
            pinButton.MinimumSize = Size.Empty;
            pinButton.Size = new Size(40, 34);
            pinButton.AccessibleName = Words.Pick("置顶贴图", "Pin to screen");
            pinButton.Paint += PaintPin;
            toolTip = new ToolTip();
            toolTip.SetToolTip(pinButton, Words.Pick("置顶贴图", "Pin to screen"));
            tools.Controls.Add(pinButton);
            Controls.Add(tools);
            brushMenu = new ContextMenuStrip();
            AddColor(Words.Pick("红色", "Red"), Color.FromArgb(255, 69, 69));
            AddColor(Words.Pick("黄色", "Yellow"), Color.FromArgb(255, 211, 77));
            AddColor(Words.Pick("绿色", "Green"), Color.FromArgb(55, 219, 146));
            AddColor(Words.Pick("白色", "White"), Color.White);
            brushMenu.Items.Add(Words.Pick("自定义颜色…", "Custom color…"), null, delegate {
                BeginInvoke((Action)ChooseColor);
            });
            brushMenu.Items.Add(Words.Pick("马赛克", "Mosaic"), null, delegate { mosaic = true; SetDrawing(true); });
            brushMenu.Items.Add(new ToolStripSeparator());
            brushMenu.Items.Add(Words.Pick("撤销一笔", "Undo last stroke"), null, delegate { Undo(); });
            brushButton.ContextMenuStrip = brushMenu;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Bounds = screen;
            dpi = Native.DpiForWindow(Handle);
            hintFont = new Font(Font.FontFamily, Dp(22), FontStyle.Bold, GraphicsUnit.Pixel);
            Size measured = TextRenderer.MeasureText(hint, hintFont);
            int hintWidth = Math.Min(ClientSize.Width, measured.Width + Dp(32));
            hintBounds = new Rectangle((ClientSize.Width - hintWidth) / 2, Dp(18), hintWidth, measured.Height + Dp(16));
            UpdateHover(PointToClient(Cursor.Position));
            foreach (Control button in tools.Controls) {
                if (button == pinButton) button.Size = new Size(Dp(40), Dp(34));
                else button.MinimumSize = new Size(Dp(68), Dp(34));
            }
            Activate();
        }

        private int Dp(int value) { return Math.Max(1, (int)Math.Round(value * dpi / 96.0)); }

        private void PaintPin(object sender, PaintEventArgs e)
        {
            GraphicsState state = e.Graphics.Save();
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TranslateTransform(pinButton.ClientSize.Width / 2f, pinButton.ClientSize.Height / 2f);
            float scale = Dp(20) / 24f;
            e.Graphics.ScaleTransform(scale, scale);
            e.Graphics.RotateTransform(36);
            using (var pen = new Pen(Theme.Green, 1.75f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
                e.Graphics.DrawPolygon(pen, new [] { new PointF(-5,-10), new PointF(5,-10), new PointF(3,-6),
                    new PointF(3,-1), new PointF(6,3), new PointF(-6,3), new PointF(-3,-1), new PointF(-3,-6) });
                e.Graphics.DrawLine(pen, 0, 3, 0, 11);
            }
            e.Graphics.Restore(state);
        }

        private void ChooseColor()
        {
            if (IsDisposed || Disposing) return;
            using (var picker = new ColorDialog { FullOpen = true, AllowFullOpen = true, AnyColor = true,
                Color = customColor, CustomColors = (int[])storage.Palette.Clone() }) {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                ink = customColor = picker.Color;
                mosaic = false;
                SetDrawing(true);
                int[] slots = picker.CustomColors;
                if (System.Linq.Enumerable.SequenceEqual(slots, storage.Palette)) return;
                try { storage.SavePalette(slots); }
                catch (Exception e) {
                    MessageBox.Show(this, Words.Pick("颜色已选中，但调色板保存失败。", "Color selected, but the palette could not be saved.")
                        + Environment.NewLine + e.Message, "FrameCut");
                }
            }
        }

        private void AddColor(string name, Color color)
        {
            var swatch = new Bitmap(16, 16);
            using (Graphics graphics = Graphics.FromImage(swatch)) graphics.Clear(color);
            brushMenu.Items.Add(name, swatch, delegate {
                mosaic = false;
                ink = color;
                SetDrawing(true);
            });
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Rectangle paint = Rectangle.Intersect(e.ClipRectangle, ClientRectangle);
            if (paint.Width <= 0 || paint.Height <= 0) return;
            var g = e.Graphics;
            GraphicsState state = g.Save();
            try {
                g.SetClip(paint, CombineMode.Intersect);
                Rectangle imagePart = Rectangle.Intersect(paint, new Rectangle(Point.Empty, frame.Size));
                if (imagePart != paint) g.FillRectangle(Brushes.Black, paint);
                if (imagePart.Width > 0 && imagePart.Height > 0) {
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(frame, imagePart, imagePart, GraphicsUnit.Pixel);
                }
                using (var dim = new SolidBrush(Color.FromArgb(148, 10, 21, 18))) {
                    Rectangle lit = selection.IsEmpty ? hover : selection;
                    if (lit.IsEmpty) g.FillRectangle(dim, paint);
                    else using (var shadow = new Region(paint)) {
                        shadow.Exclude(lit);
                        g.FillRegion(dim, shadow);
                    }
                }
                if (selection.IsEmpty) {
                    if (!hover.IsEmpty) using (var outline = new Pen(Theme.Mint, Dp(2)))
                        g.DrawRectangle(outline, hover.X, hover.Y, hover.Width - 1, hover.Height - 1);
                    Rectangle hintArea = hintBounds;
                    if (hintArea.IntersectsWith(paint)) {
                        using (var brush = new SolidBrush(Color.FromArgb(225, 23, 53, 43))) g.FillRectangle(brush, hintArea);
                        TextRenderer.DrawText(g, hint, hintFont ?? Font, hintArea, Color.White, TextFormatFlags.HorizontalCenter |
                            TextFormatFlags.VerticalCenter | TextFormatFlags.PreserveGraphicsClipping);
                    }
                } else {
                    PaintSelection(g, paint);
                }
            } finally {
                g.Restore(state);
            }
        }

        private void UpdateHover(Point p)
        {
            if (regions == null || !selection.IsEmpty) return;
            Rectangle next = regions.At(p);
            ChangeHover(next);
        }

        private int wheelDelta;
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (regions==null || gesture!=Gesture.None || !selection.IsEmpty) return;
            wheelDelta+=e.Delta;
            int steps=wheelDelta/SystemInformation.MouseWheelScrollDelta;
            wheelDelta%=SystemInformation.MouseWheelScrollDelta;
            if (steps!=0) ChangeHover(regions.Step(e.Location,hover,steps));
        }

        private void ChangeHover(Rectangle next)
        {
            if (next == hover) return;
            Rectangle previous = hover;
            hover = next;
            InvalidateChange(previous, next);
        }

        private void PaintSelection(Graphics g, Rectangle paint)
        {
            if ((strokes.Count > 0 || liveInk != null) && selection.IntersectsWith(paint)) {
                GraphicsState state = g.Save();
                g.SetClip(selection, CombineMode.Intersect);
                RenderInk(g);
                g.Restore(state);
            }
            using (var line = new Pen(Theme.Mint, Dp(1))) {
                g.DrawRectangle(line, selection.Left, selection.Top, selection.Width - 1, selection.Height - 1);
            }
            if (!drawing && gesture == Gesture.None) {
                using (var grip = new SolidBrush(Theme.Mint)) {
                    int radius = Dp(3);
                    foreach (Point p in new[] { selection.Location, new Point(selection.Right - 1, selection.Top),
                                 new Point(selection.Left, selection.Bottom - 1), new Point(selection.Right - 1, selection.Bottom - 1) })
                        g.FillEllipse(grip, p.X - radius, p.Y - radius, radius * 2, radius * 2);
                }
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right) { Close(); return; }
            if (e.Button != MouseButtons.Left || Result != null) return;
            start = Clip(e.Location);
            UpdateHover(start);
            initial = selection;
            dragged = false;
            if (drawing) {
                if (!selection.Contains(e.Location)) return;
                liveInk = new InkStroke(ink, Dp(3), start, mosaic ? frame : null, Dp(12));
                gesture = Gesture.Draw;
            } else {
                edges = HitEdges(start);
                if (edges != Edge.None) gesture = Gesture.Resize;
                else if (selection.Contains(start)) gesture = Gesture.Move;
                else gesture = Gesture.Select;
            }
            Capture = true;
            tools.Visible = false;
            InvalidateBorder();
            if (liveInk != null) InvalidateInk(Rectangle.Inflate(new Rectangle(start, new Size(1, 1)), Dp(mosaic ? 26 : 4), Dp(mosaic ? 26 : 4)));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (gesture == Gesture.None) {
                UpdateHover(e.Location);
                Cursor = CursorAt(e.Location);
                return;
            }
            UpdateGesture(Clip(e.Location));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || gesture == Gesture.None) return;
            UpdateGesture(Clip(e.Location));
            Rectangle previous = selection;
            Rectangle previousVisual = selection.IsEmpty ? hover : selection;
            bool replaced = false;
            if (gesture == Gesture.Select && (selection.Width < Dp(4) || selection.Height < Dp(4))) {
                selection = !dragged && initial.IsEmpty ? hover : initial;
            } else if (gesture == Gesture.Select) {
                replaced = strokes.Count > 0;
                strokes.Clear();
            } else if (gesture == Gesture.Draw && liveInk != null) {
                if (storage.SmoothCircles && liveInk.FinishEllipse()) Invalidate(selection);
                strokes.Add(liveInk);
                liveInk = null;
            }
            if (selection == hover) hover = Rectangle.Empty;
            else if (!selection.IsEmpty) ChangeHover(Rectangle.Empty);
            else UpdateHover(e.Location);
            gesture = Gesture.None;
            Capture = false;
            PositionTools();
            Cursor = CursorAt(e.Location);
            if (previous.IsEmpty != selection.IsEmpty) Invalidate(hintBounds);
            InvalidateChange(previousVisual, selection.IsEmpty ? hover : selection);
            InvalidateBorder();
            if (replaced) Invalidate(selection);
        }

        private Point Clip(Point p)
        {
            return new Point(Theme.Clamp(p.X, 0, ClientSize.Width), Theme.Clamp(p.Y, 0, ClientSize.Height));
        }

        private Edge HitEdges(Point p)
        {
            int near = Dp(9);
            Rectangle target = selection;
            if (target.IsEmpty) return Edge.None;
            target.Inflate(near, near);
            if (!target.Contains(p)) return Edge.None;
            int l = Math.Abs(p.X - selection.Left), r = Math.Abs(p.X - selection.Right);
            int t = Math.Abs(p.Y - selection.Top), b = Math.Abs(p.Y - selection.Bottom);
            Edge hit = Edge.None;
            if (Math.Min(l, r) <= near) hit |= l < r ? Edge.Left : Edge.Right;
            if (Math.Min(t, b) <= near) hit |= t < b ? Edge.Top : Edge.Bottom;
            return hit;
        }

        private Cursor CursorAt(Point p)
        {
            if (drawing) return Cursors.Cross;
            Edge hit = HitEdges(p);
            if (hit == (Edge.Left | Edge.Top) || hit == (Edge.Right | Edge.Bottom)) return Cursors.SizeNWSE;
            if (hit == (Edge.Right | Edge.Top) || hit == (Edge.Left | Edge.Bottom)) return Cursors.SizeNESW;
            if ((hit & (Edge.Left | Edge.Right)) != 0) return Cursors.SizeWE;
            if ((hit & (Edge.Top | Edge.Bottom)) != 0) return Cursors.SizeNS;
            return selection.Contains(p) ? Cursors.SizeAll : Cursors.Cross;
        }

        private void UpdateGesture(Point p)
        {
            Rectangle previous = selection;
            int dx = p.X - start.X, dy = p.Y - start.Y;
            switch (gesture) {
                case Gesture.Select:
                    if (!dragged && Math.Max(Math.Abs(dx), Math.Abs(dy)) < Dp(4)) return;
                    dragged = true;
                    ChangeHover(Rectangle.Empty);
                    selection = Rectangle.FromLTRB(Math.Min(start.X, p.X), Math.Min(start.Y, p.Y),
                        Math.Max(start.X, p.X), Math.Max(start.Y, p.Y));
                    if (selection.Width == 0 || selection.Height == 0) selection = Rectangle.Empty;
                    break;
                case Gesture.Move:
                    selection = initial;
                    selection.Offset(Theme.Clamp(dx, -initial.Left, ClientSize.Width - initial.Right),
                                     Theme.Clamp(dy, -initial.Top, ClientSize.Height - initial.Bottom));
                    break;
                case Gesture.Resize:
                    int l = initial.Left, t = initial.Top, r = initial.Right, b = initial.Bottom;
                    int w = Math.Min(initial.Width, Dp(6)), h = Math.Min(initial.Height, Dp(6));
                    if ((edges & Edge.Left) != 0) l = Theme.Clamp(l + dx, 0, r - w);
                    if ((edges & Edge.Right) != 0) r = Theme.Clamp(r + dx, l + w, ClientSize.Width);
                    if ((edges & Edge.Top) != 0) t = Theme.Clamp(t + dy, 0, b - h);
                    if ((edges & Edge.Bottom) != 0) b = Theme.Clamp(b + dy, t + h, ClientSize.Height);
                    selection = Rectangle.FromLTRB(l, t, r, b);
                    break;
                case Gesture.Draw:
                    InvalidateInk(liveInk.Add(p));
                    return;
            }
            InvalidateSelectionChange(previous);
        }

        private void InvalidateSelectionChange(Rectangle previous)
        {
            InvalidateChange(previous, selection);
        }

        private void InvalidateChange(Rectangle previous, Rectangle next)
        {
            if (previous == next) return;
            using (var damage = new Region(previous)) {
                damage.Xor(next);
                IncludeBorder(damage, previous);
                IncludeBorder(damage, next);
                if (previous.IsEmpty != next.IsEmpty) damage.Union(hintBounds);
                Invalidate(damage);
            }
        }

        private void IncludeBorder(Region damage, Rectangle rectangle)
        {
            if (rectangle.IsEmpty) return;
            int margin = Dp(6);
            using (var border = new Region(Rectangle.Inflate(rectangle, margin, margin))) {
                Rectangle inner = Rectangle.Inflate(rectangle, -margin, -margin);
                if (inner.Width > 0 && inner.Height > 0) border.Exclude(inner);
                damage.Union(border);
            }
        }

        private void InvalidateBorder()
        {
            if (selection.IsEmpty) return;
            using (var damage = new Region(Rectangle.Empty)) {
                IncludeBorder(damage, selection);
                Invalidate(damage);
            }
        }

        private void InvalidateInk(Rectangle inkBounds)
        {
            Rectangle paint = Rectangle.Intersect(selection, inkBounds);
            if (paint.Width > 0 && paint.Height > 0) Invalidate(paint);
        }

        private void PositionTools()
        {
            tools.Visible = !selection.IsEmpty;
            if (!tools.Visible) return;
            Size size = tools.GetPreferredSize(Size.Empty);
            int margin = Dp(8);
            int x = Theme.Clamp(selection.Right - size.Width, margin, ClientSize.Width - size.Width - margin);
            int y = selection.Bottom + margin;
            if (y + size.Height > ClientSize.Height - margin) y = selection.Top - size.Height - margin;
            tools.Location = new Point(x, Theme.Clamp(y, margin, ClientSize.Height - size.Height - margin));
        }

        private void SetDrawing(bool value)
        {
            drawing = value && !selection.IsEmpty;
            brushButton.Text = mosaic && drawing ? Words.Pick("马赛克", "Mosaic") : Words.Pick("画笔", "Brush");
            brushButton.BackColor = drawing ? Theme.Mint : Color.White;
            Cursor = CursorAt(PointToClient(Cursor.Position));
            InvalidateBorder();
        }

        private void Undo()
        {
            if (strokes.Count == 0) return;
            strokes.RemoveAt(strokes.Count - 1);
            if (!selection.IsEmpty) Invalidate(selection);
        }

        private void RenderInk(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (InkStroke stroke in strokes) stroke.Render(g);
            if (liveInk != null) liveInk.Render(g);
        }

        private void Commit(CaptureAction action)
        {
            if (selection.IsEmpty || gesture != Gesture.None || Result != null) return;
            var image = new Bitmap(selection.Width, selection.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(image)) {
                g.DrawImage(frame, new Rectangle(Point.Empty, selection.Size), selection, GraphicsUnit.Pixel);
                g.TranslateTransform(-selection.X, -selection.Y);
                RenderInk(g);
            }
            Result = new CaptureResult(image, action, new Rectangle(PointToScreen(selection.Location), selection.Size));
            Close();
        }

        internal bool CanRun(Command action)
        {
            if (brushMenu.Visible) return false;
            if (action == Command.CancelCapture) return true;
            return !selection.IsEmpty && gesture == Gesture.None &&
                (action == Command.SaveCapture || action == Command.CopyCapture || action == Command.PinCapture ||
                 action == Command.ToggleBrush || action == Command.UndoInk);
        }

        internal void Run(Command action)
        {
            switch (action) {
                case Command.CancelCapture: Close(); break;
                case Command.SaveCapture: Commit(CaptureAction.Save); break;
                case Command.CopyCapture: Commit(CaptureAction.Copy); break;
                case Command.UndoInk: Undo(); break;
                case Command.ToggleBrush: SetDrawing(!drawing); break;
                case Command.PinCapture: Commit(CaptureAction.Pin); break;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                if (hintFont != null) hintFont.Dispose();
                if (regions != null) regions.Dispose();
                frame.Dispose();
                toolTip.Dispose();
                foreach (ToolStripItem item in brushMenu.Items)
                    if (item.Image != null) item.Image.Dispose();
                brushMenu.Dispose();
            }
            base.Dispose(disposing);
        }

        private sealed class InkStroke
        {
            private readonly List<Point> points = new List<Point>();
            private readonly Color color;
            private readonly float width;
            private readonly Bitmap mosaicSource;
            private readonly int tile;
            private readonly Dictionary<Point,Color> blocks = new Dictionary<Point,Color>();
            private Rectangle ellipse;
            private Point settled;
            private long movedAt;
            private static long Now { get { return System.Diagnostics.Stopwatch.GetTimestamp(); } }

            internal InkStroke(Color color, float width, Point start, Bitmap mosaicSource, int tile)
            {
                this.color = color;
                this.width = width;
                this.mosaicSource = mosaicSource;
                this.tile = tile;
                points.Add(start);
                settled = start;
                movedAt = Now;
                if (mosaicSource != null) Stamp(start);
            }

            private void Stamp(Point point)
            {
                int col = point.X / tile, row = point.Y / tile;
                for (int y = Math.Max(0, row - 1); y <= row + 1; y++)
                    for (int x = Math.Max(0, col - 1); x <= col + 1; x++) {
                        Point key = new Point(x * tile, y * tile);
                        if (key.X >= mosaicSource.Width || key.Y >= mosaicSource.Height || blocks.ContainsKey(key)) continue;
                        int r = 0, g = 0, b = 0;
                        for (int j = 0; j < 3; j++) for (int i = 0; i < 3; i++) {
                            Color sample = mosaicSource.GetPixel(Math.Min(key.X + (2*i+1)*tile/6, mosaicSource.Width-1),
                                Math.Min(key.Y + (2*j+1)*tile/6, mosaicSource.Height-1));
                            r += sample.R; g += sample.G; b += sample.B;
                        }
                        blocks.Add(key, Color.FromArgb(r/9, g/9, b/9));
                    }
            }

            internal Rectangle Add(Point p)
            {
                Point last = points[points.Count - 1];
                if (last == p) return Rectangle.Empty;
                points.Add(p);
                if (Math.Abs(p.X-settled.X) + Math.Abs(p.Y-settled.Y) > width) { movedAt = Now; settled = p; }
                int margin = (int)Math.Ceiling(width / 2) + 2;
                if (mosaicSource != null) {
                    int steps = Math.Max(Math.Abs(p.X-last.X), Math.Abs(p.Y-last.Y)) / Math.Max(1,tile/2) + 1;
                    for (int k = 1; k <= steps; k++)
                        Stamp(new Point(last.X+(p.X-last.X)*k/steps, last.Y+(p.Y-last.Y)*k/steps));
                    margin = tile * 2;
                }
                return Rectangle.FromLTRB(Math.Min(last.X, p.X) - margin, Math.Min(last.Y, p.Y) - margin,
                    Math.Max(last.X, p.X) + margin + 1, Math.Max(last.Y, p.Y) + margin + 1);
            }

            internal bool FinishEllipse()
            {
                if (mosaicSource != null || points.Count < 12 ||
                    (Now - movedAt) < System.Diagnostics.Stopwatch.Frequency * .32) return false;
                int l = points[0].X, r = l, t = points[0].Y, b = t;
                foreach (Point p in points) { l = Math.Min(l,p.X); r = Math.Max(r,p.X); t = Math.Min(t,p.Y); b = Math.Max(b,p.Y); }
                double rx = (r-l)/2.0, ry = (b-t)/2.0;
                if (Math.Min(rx, ry) < width*2) return false;
                Point first = points[0], last = points[points.Count-1];
                if (Math.Pow((first.X-last.X)/rx,2) + Math.Pow((first.Y-last.Y)/ry,2) > .28) return false;
                int sectors = 0;
                double error = 0;
                foreach (Point p in points) {
                    double x = (p.X-l-rx)/rx, y = (p.Y-t-ry)/ry;
                    error += Math.Abs(Math.Sqrt(x*x+y*y)-1);
                    sectors |= 1 << ((int)((Math.Atan2(y,x)+Math.PI)*6/Math.PI) % 12);
                }
                if (sectors != 4095 || error/points.Count > .19) return false;
                ellipse = Rectangle.FromLTRB(l,t,r,b);
                return true;
            }

            internal void Render(Graphics g)
            {
                if (mosaicSource != null) {
                    RectangleF clip = g.VisibleClipBounds;
                    foreach (var block in blocks) {
                        Rectangle cell = new Rectangle(block.Key.X, block.Key.Y,tile,tile);
                        if (clip.IntersectsWith(cell)) using (var brush = new SolidBrush(block.Value))
                            g.FillRectangle(brush, cell);
                    }
                    return;
                }
                if (!ellipse.IsEmpty) {
                    using (var pen = new Pen(color,width)) g.DrawEllipse(pen,ellipse);
                    return;
                }
                if (points.Count == 1) {
                    using (var brush = new SolidBrush(color)) {
                        Point p = points[0];
                        g.FillEllipse(brush, p.X - width / 2, p.Y - width / 2, width, width);
                    }
                    return;
                }
                using (var pen = new Pen(color, width) {
                    StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
                    g.DrawLines(pen, points.ToArray());
                }
            }
        }
    }
}

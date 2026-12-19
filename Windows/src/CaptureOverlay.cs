using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal enum CaptureAction { Save, Copy, Pin, RecordVideo, RecordGif }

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
        private readonly CaptureAction? recordingMode;
        private readonly ContextMenuStrip recordMenu=new ContextMenuStrip();
        private readonly WindowRegions regions;
        private readonly ShotStorage storage;
        private Font hintFont;
        private Rectangle hintBounds;
        private Rectangle hover, lens;
        private Point lensPoint;
        private bool mosaic;
        private bool dragged;
        private enum Gesture { None, Select, Move, Resize, Draw }
        [Flags] private enum Edge { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8 }

        private readonly Bitmap frame;
        private readonly Rectangle screen;
        private readonly FlowLayoutPanel tools;
        private readonly Button brushButton;
        private readonly Button pinButton;
        private readonly Button sizeButton;
        private ToolStripDropDown sizeMenu;
        private int brushWidth, mosaicWidth;
        private readonly Dictionary<int,TextureBrush> mosaicPatterns = new Dictionary<int,TextureBrush>();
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
        internal event Action<bool> CancelScopeChanged;
        private bool colorDialogOpen;
        private InkStroke liveInk;
        private int dpi = 96;
        internal CaptureResult Result { get; private set; }

        internal CaptureOverlay(Bitmap frame, Rectangle screen, ShotStorage storage,CaptureAction? recordingMode=null)
        {
            this.storage = storage;
            this.recordingMode=recordingMode;
            brushWidth = storage.BrushWidth;
            mosaicWidth = storage.MosaicWidth;
            if (storage.DetectWindows) regions = new WindowRegions(screen, this, delegate {
                if (gesture == Gesture.None) UpdateHover(PointToClient(Cursor.Position));
            }, frame);
            hint = regions == null ? Words.Pick("拖动框选    Esc 取消", "Drag to select    Esc to cancel") : Words.Pick("单击选框 · 滚轮切换层级 · 拖动自由框选 · Esc 取消", "Click to select · Wheel for parent/detail · Drag to draw · Esc to cancel");
            if(recordingMode.HasValue)hint=(recordingMode==CaptureAction.RecordGif?"GIF":Words.Pick("录屏","Video"))+
                Words.Pick(" · 框选后点击开始或按 Enter"," · Select the area, then click Start or press Enter");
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
            brushButton = Theme.Button(Words.Pick("画笔", "Brush"), () => { bool enable = !drawing || mosaic; mosaic = false; SetDrawing(enable); });
            tools.Controls.Add(brushButton);
            sizeButton = Theme.Button(Words.Pick("粗细","Size"), ShowWidthPicker);
            tools.Controls.Add(sizeButton);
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
            if(recordingMode.HasValue){
                foreach(Control tool in tools.Controls)tool.Visible=false;
                tools.Controls.Add(Theme.Button(recordingMode==CaptureAction.RecordGif?Words.Pick("开始录 GIF","Start GIF"):Words.Pick("开始录屏","Start video"),
                    ()=>Commit(recordingMode.Value),true));
                tools.Controls.Add(Theme.Button(Words.Pick("取消","Cancel"),Close));
            }else{
                var record=Theme.Button(Words.Pick("录制 ▾","Record ▾"),delegate{});
                recordMenu.Items.Add(Words.Pick("区域录屏","Record video"),null,delegate{Commit(CaptureAction.RecordVideo);});
                recordMenu.Items.Add(Words.Pick("制作 GIF 动图","Record GIF"),null,delegate{Commit(CaptureAction.RecordGif);});
                record.Click+=delegate{recordMenu.Show(record,0,record.Height);};tools.Controls.Add(record);
            }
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
            using (var picker = new CaptureColorDialog(customColor, storage.Palette, storage.PaletteMask)) {
                colorDialogOpen = true;
                if (CancelScopeChanged != null) CancelScopeChanged(true);
                DialogResult result;
                try { result = picker.ShowDialog(this); }
                finally {
                    colorDialogOpen = false;
                    if (CancelScopeChanged != null) CancelScopeChanged(false);
                }
                if (result != DialogResult.OK) return;
                ink = customColor = picker.Color;
                mosaic = false;
                SetDrawing(true);
                int[] slots = picker.HasSlotGrid ? picker.Slots : picker.CustomColors;
                int occupied = picker.Occupied;
                if (!picker.HasSlotGrid) for (int i=0; i<slots.Length; i++)
                    if (slots[i]!=0xffffff) occupied |= 1<<i;
                if (occupied == storage.PaletteMask && System.Linq.Enumerable.SequenceEqual(slots, storage.Palette)) return;
                try { storage.SavePalette(slots,occupied); }
                catch (Exception e) {
                    MessageBox.Show(this, Words.Pick("颜色已选中，但调色板保存失败。", "Color selected, but the palette could not be saved.")
                        + Environment.NewLine + e.Message, "FrameCut");
                }
            }
        }

        internal static int MosaicBlockSize(int width)
        {
            return width < 16 ? 3 : width < 32 ? 5 : width < 60 ? 9 : 15;
        }

        private TextureBrush MosaicPattern(int width)
        {
            int tile = MosaicBlockSize(width);
            TextureBrush brush;
            if (mosaicPatterns.TryGetValue(tile,out brush)) return brush;
            using (var small = new Bitmap((frame.Width+tile-1)/tile,(frame.Height+tile-1)/tile)) {
                using (var graphics = Graphics.FromImage(small))
                using (var attributes = new ImageAttributes()) {
                    attributes.SetWrapMode(WrapMode.TileFlipXY);
                    graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    graphics.PixelOffsetMode = PixelOffsetMode.Half;
                    graphics.DrawImage(frame, new Rectangle(Point.Empty,small.Size),0,0,frame.Width,frame.Height,
                        GraphicsUnit.Pixel,attributes);
                }
                brush = new TextureBrush(small,WrapMode.Clamp);
                brush.ScaleTransform((float)frame.Width/small.Width,(float)frame.Height/small.Height);
                mosaicPatterns.Add(tile,brush);
                return brush;
            }
        }

        private void ShowWidthPicker()
        {
            if (selection.IsEmpty || (sizeMenu != null && sizeMenu.Visible)) return;
            if (sizeMenu != null) sizeMenu.Dispose();
            SetDrawing(true);
            bool forMosaic = mosaic;
            var picker = new StrokeWidthPanel(forMosaic,ink,forMosaic ? mosaicWidth : brushWidth,dpi);
            var host = new ToolStripControlHost(picker) { AutoSize = false, Size = picker.Size,
                Padding = Padding.Empty, Margin = Padding.Empty };
            var menu = new ToolStripDropDown { Padding = Padding.Empty };
            menu.Items.Add(host);
            sizeMenu = menu;
            menu.Closed += delegate {
                if (forMosaic) mosaicWidth = picker.WidthInPixels;
                else brushWidth = picker.WidthInPixels;
                if (storage.BrushWidth != brushWidth || storage.MosaicWidth != mosaicWidth) {
                    try { storage.SaveWidths(brushWidth,mosaicWidth); }
                    catch (Exception ex) { MessageBox.Show(this,ex.Message,"FrameCut"); }
                }
            };
            menu.Show(sizeButton,new Point(0,sizeButton.Height));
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
                    if(!lens.IsEmpty && lens.IntersectsWith(paint))PaintLens(g);
                }
            } finally {
                g.Restore(state);
            }
        }

        private void SetLens(Point p,bool visible)
        {
            Rectangle old=lens;
            lens=Rectangle.Empty;
            if(visible){
                int w=Dp(126),h=Dp(100);
                int x=p.X+Dp(18);if(x+w>ClientSize.Width)x=p.X-w-Dp(18);
                int y=p.Y-h-Dp(12);if(y<0)y=p.Y+Dp(16);
                lens=new Rectangle(Theme.Clamp(x,0,ClientSize.Width-w),Theme.Clamp(y,0,ClientSize.Height-h),w,h);
                lensPoint=new Point(Theme.Clamp(p.X,0,frame.Width-1),Theme.Clamp(p.Y,0,frame.Height-1));
            }
            if(!old.IsEmpty)Invalidate(old);
            if(!lens.IsEmpty)Invalidate(lens);
        }
        private void PaintLens(Graphics g)
        {
            int footer=Dp(24), zoom=Dp(5);
            int sx=Math.Min(frame.Width,Math.Max(1,lens.Width/zoom)),sy=Math.Min(frame.Height,Math.Max(1,(lens.Height-footer)/zoom));
            int x=Theme.Clamp(lensPoint.X-sx/2,0,frame.Width-sx),y=Theme.Clamp(lensPoint.Y-sy/2,0,frame.Height-sy);
            var imageArea=new Rectangle(lens.X+1,lens.Y+1,lens.Width-2,lens.Height-footer-2);
            g.FillRectangle(Brushes.Black,lens);
            g.InterpolationMode=InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.DrawImage(frame,imageArea,new Rectangle(x,y,sx,sy),GraphicsUnit.Pixel);
            int px=imageArea.Left+(int)((lensPoint.X-x+.5)*imageArea.Width/sx);
            int py=imageArea.Top+(int)((lensPoint.Y-y+.5)*imageArea.Height/sy);
            g.DrawLine(Pens.LimeGreen,px-6,py,px+6,py);g.DrawLine(Pens.LimeGreen,px,py-6,px,py+6);
            TextRenderer.DrawText(g,selection.Width+" × "+selection.Height,Font,new Rectangle(lens.X,lens.Bottom-footer,lens.Width,footer),
                Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if (CanRun(Command.CancelCapture) && storage.Shortcuts[Command.CancelCapture].MatchesKeyMessage(key)) {
                Run(Command.CancelCapture);
                return true;
            }
            if(recordingMode.HasValue && key==Keys.Enter && !selection.IsEmpty){Commit(recordingMode.Value);return true;}
            Keys direction=key&Keys.KeyCode;
            bool resize=(key&Keys.Modifiers)==Keys.Shift;
            if(!selection.IsEmpty && gesture==Gesture.None && !brushMenu.Visible && (sizeMenu==null||!sizeMenu.Visible)
                && (resize||(key&Keys.Modifiers)==Keys.None) &&
                (direction==Keys.Left||direction==Keys.Up||direction==Keys.Right||direction==Keys.Down)){
                int dx=direction==Keys.Left?-1:direction==Keys.Right?1:0;
                int dy=direction==Keys.Up?-1:direction==Keys.Down?1:0;
                var old=selection;
                if(resize)selection.Size=new Size(Theme.Clamp(selection.Width+dx,1,ClientSize.Width-selection.X),
                    Theme.Clamp(selection.Height+dy,1,ClientSize.Height-selection.Y));
                else selection.Offset(Theme.Clamp(dx,-selection.Left,ClientSize.Width-selection.Right),
                    Theme.Clamp(dy,-selection.Top,ClientSize.Height-selection.Bottom));
                InvalidateSelectionChange(old);PositionTools();return true;
            }
            return base.ProcessCmdKey(ref msg,key);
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
                liveInk = new InkStroke(ink, mosaic ? mosaicWidth : brushWidth, start, mosaic ? MosaicPattern(mosaicWidth) : null);
                gesture = Gesture.Draw;
            } else {
                edges = HitEdges(start);
                if (edges != Edge.None) gesture = Gesture.Resize;
                else if (selection.Contains(start)) gesture = Gesture.Move;
                else gesture = Gesture.Select;
            }
            if(gesture==Gesture.Resize)SetLens(start,true);
            Capture = true;
            tools.Visible = false;
            InvalidateBorder();
            if (liveInk != null) InvalidateInk(Rectangle.Inflate(new Rectangle(start, new Size(1, 1)), liveInk.Margin, liveInk.Margin));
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
            if(gesture==Gesture.Resize)SetLens(Clip(e.Location),true);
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
            SetLens(Point.Empty,false);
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
            if(action==CaptureAction.RecordGif || action==CaptureAction.RecordVideo){
                Result=new CaptureResult(null,action,new Rectangle(PointToScreen(selection.Location),selection.Size));
                Hide();Close();return;
            }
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
            if (action == Command.CancelCapture) return !colorDialogOpen && !IsDisposed && !Disposing;
            if (recordMenu.Visible || brushMenu.Visible || (sizeMenu != null && sizeMenu.Visible)) return false;
            if(recordingMode.HasValue)return !selection.IsEmpty && gesture==Gesture.None &&
                (action==Command.SaveCapture || action==(recordingMode==CaptureAction.RecordGif?Command.RecordGif:Command.RecordVideo));
            return !selection.IsEmpty && gesture == Gesture.None &&
                (action == Command.SaveCapture || action == Command.CopyCapture || action == Command.PinCapture || action==Command.RecordVideo || action==Command.RecordGif ||
                 action == Command.ToggleBrush || action == Command.UndoInk);
        }

        internal void Run(Command action)
        {
            switch (action) {
                case Command.CancelCapture:
                    if (!CanRun(action)) break;
                    Hide();
                    Close();
                    break;
                case Command.RecordVideo: Commit(CaptureAction.RecordVideo); break;
                case Command.RecordGif: Commit(CaptureAction.RecordGif); break;
                case Command.SaveCapture: Commit(recordingMode??CaptureAction.Save); break;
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
                if (sizeMenu != null) sizeMenu.Dispose();
                foreach (var pattern in mosaicPatterns.Values) pattern.Dispose();
                frame.Dispose();
                toolTip.Dispose();
                foreach (ToolStripItem item in brushMenu.Items)
                    if (item.Image != null) item.Image.Dispose();
                brushMenu.Dispose();recordMenu.Dispose();
            }
            base.Dispose(disposing);
        }

        private sealed class InkStroke
        {
            private readonly List<Point> points = new List<Point>();
            private readonly Color color;
            private readonly float width;
            private readonly TextureBrush mosaicPattern;
            internal int Margin { get { return (int)Math.Ceiling(width/2)+2; } }
            private Rectangle ellipse;
            private Point settled;
            private long movedAt;
            private static long Now { get { return System.Diagnostics.Stopwatch.GetTimestamp(); } }

            internal InkStroke(Color color, float width, Point start, TextureBrush mosaicPattern)
            {
                this.color = color;
                this.width = width;
                this.mosaicPattern = mosaicPattern;
                points.Add(start);
                settled = start;
                movedAt = Now;
            }

            internal Rectangle Add(Point p)
            {
                Point last = points[points.Count - 1];
                if (last == p) return Rectangle.Empty;
                points.Add(p);
                if (Math.Abs(p.X-settled.X) + Math.Abs(p.Y-settled.Y) > width) { movedAt = Now; settled = p; }
                int margin = Margin;
                return Rectangle.FromLTRB(Math.Min(last.X, p.X) - margin, Math.Min(last.Y, p.Y) - margin,
                    Math.Max(last.X, p.X) + margin + 1, Math.Max(last.Y, p.Y) + margin + 1);
            }

            internal bool FinishEllipse()
            {
                if (mosaicPattern != null || points.Count < 12 ||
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
                if (mosaicPattern != null) g.InterpolationMode = InterpolationMode.NearestNeighbor;
                if (!ellipse.IsEmpty) {
                    using (var pen = new Pen(color,width)) g.DrawEllipse(pen,ellipse);
                    return;
                }
                if (points.Count == 1) {
                    Point p = points[0];
                    var dot = new RectangleF(p.X-width/2,p.Y-width/2,width,width);
                    if (mosaicPattern != null) g.FillEllipse(mosaicPattern,dot);
                    else using (var brush = new SolidBrush(color)) g.FillEllipse(brush,dot);
                    return;
                }
                using (var pen = mosaicPattern == null ? new Pen(color,width) : new Pen(mosaicPattern,width)) {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, points.ToArray());
                }
            }
        }
    }
}

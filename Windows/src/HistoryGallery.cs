using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class HistoryGallery : ScrollableControl
    {
        private readonly HashSet<int> selected = new HashSet<int>();
        private readonly Dictionary<string, Bitmap> thumbnails = new Dictionary<string, Bitmap>(StringComparer.Ordinal);
        private readonly HashSet<string> loading = new HashSet<string>(StringComparer.Ordinal);
        private readonly Queue<string> cacheOrder = new Queue<string>();
        private readonly System.Windows.Forms.Timer edgeScroll;
        private SavedShot[] shots = new SavedShot[0];
        private int columns = 1;
        private int anchor = -1;
        private int dragOrigin = -1;
        private Point down;
        private Point pointer;
        private bool dragging;
        private HashSet<int> dragBase;
        private int LeftMargin {get{return Glass.Px(this,7);}}
        private int CardWidth {get{return Math.Max(1,(ClientSize.Width-2*LeftMargin)/Math.Max(1,columns));}}
        private int RowHeight {get{return Glass.Px(this,152);}}

        internal bool IsSelecting { get; private set; }
        internal event Action<int> OpenImage;
        internal event Action<SavedShot[]> DeleteRequested;
        private int contextIndex=-1;
        internal event Action SelectionChanged;

        internal HistoryGallery()
        {
            AutoScroll = true;
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.FromArgb(250,251,254);
            TabStop = true;
            AccessibleName = Words.Pick("截图历史", "History");
            edgeScroll = new System.Windows.Forms.Timer { Interval = 20 };
            var menu=new ContextMenuStrip();
            menu.Items.Add(Words.Pick("查看截图","Open screenshot"),null,delegate{if(contextIndex>=0 && OpenImage!=null)OpenImage(contextIndex);});
            menu.Items.Add(Words.Pick("删除历史截图…","Delete from history…"),null,delegate{
                if(contextIndex>=0 && contextIndex<shots.Length && DeleteRequested!=null)
                    DeleteRequested(selected.Contains(contextIndex)?SelectedShots():new[]{shots[contextIndex]});
            });
            menu.Opening+=delegate(object sender,System.ComponentModel.CancelEventArgs e){e.Cancel=contextIndex<0||contextIndex>=shots.Length;};
            ContextMenuStrip=menu;Disposed+=delegate{menu.Dispose();};
            edgeScroll.Tick += delegate { ScrollDuringDrag(); };
        }

        internal SavedShot[] Shots { get { return shots; } }

        internal SavedShot[] SelectedShots()
        {
            return selected.Where(index => index >= 0 && index < shots.Length)
                .OrderBy(index => index).Select(index => shots[index]).ToArray();
        }

        internal void Replace(SavedShot[] items)
        {
            CancelDrag();
            var chosen = new HashSet<string>(SelectedShots().Select(shot => shot.Path), StringComparer.Ordinal);
            shots = items;
            selected.Clear();
            for (int i = 0; i < shots.Length; i++)
                if (chosen.Contains(shots[i].Path)) selected.Add(i);
            anchor = -1;
            if (selected.Count == 0) IsSelecting = false;
            UpdateScrollExtent();
            Changed();
        }

        internal void SelectMode(bool active)
        {
            CancelDrag();
            IsSelecting = active;
            if (!active) { selected.Clear(); anchor = -1; }
            Changed();
        }

        internal void SelectAll()
        {
            if (shots.Length == 0) return;
            IsSelecting = true;
            for (int i = 0; i < shots.Length; i++) selected.Add(i);
            Changed();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateScrollExtent();
        }

        private void UpdateScrollExtent()
        {
            columns = Math.Max(1, (ClientSize.Width - LeftMargin * 2) / Math.Max(1,Glass.Px(this,177)));
            AutoScrollMinSize = new Size(0, shots.Length == 0 ? 0 :
                12 + ((shots.Length + columns - 1) / columns) * RowHeight);
        }

        private Rectangle Card(int index)
        {
            return new Rectangle(LeftMargin + (index % columns) * CardWidth, 10 + (index / columns) * RowHeight
                + AutoScrollPosition.Y, Math.Max(1,CardWidth - Glass.Px(this,9)), RowHeight - Glass.Px(this,10));
        }

        private int ItemAt(Point p, bool nearest)
        {
            int row = (p.Y - 10 - AutoScrollPosition.Y) / RowHeight;
            int col = (p.X - LeftMargin) / CardWidth;
            if (nearest) {
                row = Theme.Clamp(row, 0, Math.Max(0, (shots.Length - 1) / columns));
                col = Theme.Clamp(col, 0, columns - 1);
            }
            if (row < 0 || col < 0 || col >= columns) return -1;
            int item = row * columns + col;
            if (nearest) return Math.Min(shots.Length - 1, item);
            return item < shots.Length && Card(item).Contains(p) ? item : -1;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            base.OnPaint(e);
            if (shots.Length == 0) {
                TextRenderer.DrawText(e.Graphics, Words.Pick("还没有截图\r\n按截图快捷键框选一张", "No screenshots yet\r\nPress the capture shortcut to take one"), Font, ClientRectangle, Theme.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
                return;
            }
            int first = Math.Max(0, -AutoScrollPosition.Y / RowHeight * columns);
            int last = Math.Min(shots.Length, first + (ClientSize.Height / RowHeight + 2) * columns);
            for (int index = first; index < last; index++) {
                Rectangle tile = Card(index);
                int pad=Glass.Px(this,5),footer=Glass.Px(this,28);
                var imageArea=new Rectangle(tile.Left+pad,tile.Top+pad,Math.Max(1,tile.Width-2*pad),Math.Max(1,tile.Height-footer-pad));
                bool picked=selected.Contains(index);
                Glass.Surface(e.Graphics,tile,Glass.Px(this,11),picked?Color.FromArgb(231,237,255):Color.White,
                    picked?Color.FromArgb(222,233,255):Color.FromArgb(245,248,253),picked?Glass.Accent:Color.FromArgb(219,227,238));
                using(var cut=Glass.Shape(imageArea,Glass.Px(this,8))){
                    var state=e.Graphics.Save();
                    e.Graphics.SetClip(cut,System.Drawing.Drawing2D.CombineMode.Intersect);
                    using(var fill=new SolidBrush(Color.FromArgb(229,234,242)))e.Graphics.FillRectangle(fill,imageArea);
                    Bitmap thumbnail;string path=shots[index].Path;
                    if(thumbnails.TryGetValue(path,out thumbnail)){
                        if(thumbnail!=null)e.Graphics.DrawImage(thumbnail,Theme.Fit(thumbnail.Size,imageArea));
                    }else QueueThumbnail(path,imageArea.Size);
                    e.Graphics.Restore(state);
                }
                var timeArea=new Rectangle(tile.X+pad*2,imageArea.Bottom,tile.Width-pad*4,footer);
                TextRenderer.DrawText(e.Graphics,shots[index].Created.ToString("MM-dd   HH:mm"),Font,timeArea,Glass.Ink,
                    TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
                if (picked) {
                    var check = new Rectangle(tile.Right - 25, tile.Top + 7, 18, 18);
                    using (var green = new SolidBrush(Glass.Accent)) e.Graphics.FillEllipse(green, check);
                    using (var white = new Pen(Color.White, 1.8f)) e.Graphics.DrawLines(white,
                        new[] { new Point(check.X + 4,check.Y + 9), new Point(check.X + 8,check.Y + 13), new Point(check.X + 14,check.Y + 5) });
                }
            }
        }

        private void QueueThumbnail(string path, Size size)
        {
            if (!loading.Add(path)) return;
            ThreadPool.QueueUserWorkItem(delegate {
                Bitmap bitmap = null;
                try { bitmap = ShotStorage.Thumbnail(path, size); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
                try {
                    BeginInvoke((MethodInvoker)delegate {
                        loading.Remove(path);
                        if (IsDisposed) { if (bitmap != null) bitmap.Dispose(); return; }
                        thumbnails[path] = bitmap;
                        cacheOrder.Enqueue(path);
                        while (cacheOrder.Count > 80) {
                            string removed = cacheOrder.Dequeue();
                            Bitmap old = thumbnails[removed];
                            if (old != null) old.Dispose();
                            thumbnails.Remove(removed);
                        }
                        Invalidate();
                    });
                } catch (InvalidOperationException) {
                    if (bitmap != null) bitmap.Dispose();
                }
            });
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            int index = ItemAt(e.Location, false);
            if(e.Button==MouseButtons.Right){contextIndex=index;return;}
            if (index == -1) return;
            if (e.Button != MouseButtons.Left) return;
            down = e.Location;
            dragOrigin = index;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Cursor = ItemAt(e.Location, false) < 0 ? Cursors.Default : Cursors.Hand;
            if (dragOrigin < 0 || (e.Button & MouseButtons.Left) == 0) return;
            pointer = e.Location;
            if (!dragging) {
                if (Math.Abs(pointer.X - down.X) + Math.Abs(pointer.Y - down.Y) < 6) return;
                dragging = true;
                IsSelecting = true;
                dragBase = new HashSet<int>(selected);
            }
            IncludeDragRange();
            edgeScroll.Enabled = EdgeStep() != 0;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || dragOrigin < 0) return;
            int index = ItemAt(e.Location, false);
            if (dragging) {
                pointer = e.Location;
                IncludeDragRange();
                anchor = dragOrigin;
                CancelDrag();
                return;
            }
            bool click = index == dragOrigin;
            CancelDrag();
            if (!click) return;
            if ((ModifierKeys & Keys.Shift) != 0 && anchor >= 0) {
                IsSelecting = true;
                for (int i = Math.Min(anchor, index); i <= Math.Max(anchor, index); i++) selected.Add(i);
                Changed();
            } else if (IsSelecting || (ModifierKeys & Keys.Control) != 0) Toggle(index);
            else if (OpenImage != null) OpenImage(index);
        }

        private void Toggle(int index)
        {
            IsSelecting = true;
            if (!selected.Add(index)) selected.Remove(index);
            anchor = index;
            if (selected.Count == 0) IsSelecting = false;
            Changed();
        }

        private void IncludeDragRange()
        {
            int endpoint = ItemAt(pointer, true);
            if (endpoint < 0) return;
            selected.Clear();
            selected.UnionWith(dragBase);
            for (int i = Math.Min(dragOrigin, endpoint); i <= Math.Max(dragOrigin, endpoint); i++) selected.Add(i);
            Changed();
        }

        private int EdgeStep()
        {
            if (pointer.Y < 70) return -Math.Min(32, 4 + (70 - pointer.Y) / 3);
            if (pointer.Y > ClientSize.Height - 70) return Math.Min(32, 4 + (pointer.Y - ClientSize.Height + 70) / 3);
            return 0;
        }

        private void ScrollDuringDrag()
        {
            if (!dragging || !Capture) { CancelDrag(); return; }
            int old = -AutoScrollPosition.Y;
            int target = Theme.Clamp(old + EdgeStep(), 0, Math.Max(0, AutoScrollMinSize.Height - ClientSize.Height));
            if (old == target) { edgeScroll.Stop(); return; }
            AutoScrollPosition = new Point(0, target);
            IncludeDragRange();
        }

        private void CancelDrag()
        {
            edgeScroll.Stop();
            dragOrigin = -1;
            dragging = false;
            dragBase = null;
            Capture = false;
        }

        private void Changed()
        {
            Invalidate();
            if (SelectionChanged != null) SelectionChanged();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                edgeScroll.Dispose();
                foreach (Bitmap bitmap in thumbnails.Values) if (bitmap != null) bitmap.Dispose();
                thumbnails.Clear();
            }
            base.Dispose(disposing);
        }
    }
}

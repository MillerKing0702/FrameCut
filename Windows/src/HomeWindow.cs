using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class HomeWindow : Form
    {
        private readonly ShotStorage storage;
        private readonly HistoryGallery gallery;
        private readonly DesktopShare desktopShare = new DesktopShare();
        private readonly Label count;
        private readonly Label shortcut;
        private readonly Label selected;
        private readonly Button selectButton;
        private readonly Button shareButton;
        private readonly Button deleteButton;
        private readonly TableLayoutPanel selectionBar;
        private readonly Label help;
        private HistoryViewer viewer;
        private bool sharing;
        private readonly FlowLayoutPanel favoritesBar;
        private readonly Action<int> selectFavorite;
        private readonly Action<SavedShot> pinHistory;
        private readonly Action favoritesChanged;
        internal bool AllowClose { private get; set; }

        internal HomeWindow(ShotStorage storage, Icon appIcon, Action capture, Action settings, Action openFavorites, Action<int> selectFavorite, Action<SavedShot> pinHistory, Action favoritesChanged)
        {
            this.storage = storage;
            this.selectFavorite=selectFavorite;
            this.pinHistory=pinHistory; this.favoritesChanged=favoritesChanged;
            Icon = appIcon;
            Text = Words.Pick("一帧截图", "FrameCut");
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(872, 650);
            MinimumSize = new Size(600, 480);
            Font = Theme.Font(10f);
            BackColor = Theme.Paper;
            DoubleBuffered = true;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5,
                Padding = new Padding(16, 10, 16, 10), BackColor = Theme.Paper };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var header = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Theme.Green,
                AutoSize = true, Padding = new Padding(14, 8, 14, 8), RowCount = 1, ColumnCount = 3 };
            header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var mark = new PictureBox { Image = appIcon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(48, 48),
                Margin = new Padding(0, 0, 12, 0), Anchor = AnchorStyles.Left };
            header.Controls.Add(mark, 0, 0);
            var headingStack = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false,
                FlowDirection = FlowDirection.TopDown, Margin = Padding.Empty };
            var heading = new Label { Text = Words.Pick("一帧截图", "FrameCut"), Font = Theme.Font(17, FontStyle.Bold), ForeColor = Color.White,
                AutoSize = true, Margin = new Padding(0, 0, 0, 2) };
            headingStack.Controls.Add(heading);
            shortcut = new Label { ForeColor = Theme.Mint, AutoSize = true, Margin = Padding.Empty };
            headingStack.Controls.Add(shortcut);
            header.Controls.Add(headingStack, 1, 0);
            var headerButtons = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right,
                FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            headerButtons.Controls.Add(Theme.Button(Words.Pick("设置", "Settings"), settings));
            headerButtons.Controls.Add(Theme.Button(Words.Pick("中转站","Shelf"),openFavorites));
            var screenshot = Theme.Button(Words.Pick("截图", "Capture"), capture);
            screenshot.BackColor = Theme.Mint;
            headerButtons.Controls.Add(screenshot);
            header.Controls.Add(headerButtons, 2, 0);
            layout.Controls.Add(header, 0, 0);

            var listHeader = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, RowCount = 1, ColumnCount = 3,
                Padding = new Padding(5, 3, 0, 3) };
            listHeader.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            listHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            listHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            listHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var listTitle = new Label { Text = Words.Pick("截图历史", "History"), Font = Theme.Font(14, FontStyle.Bold), ForeColor = Theme.Ink,
                AutoSize = true, Anchor = AnchorStyles.Left };
            listHeader.Controls.Add(listTitle, 0, 0);
            count = new Label { AutoSize = true, ForeColor = Theme.Muted, Anchor = AnchorStyles.Left, Margin = new Padding(10, 0, 0, 0) };
            listHeader.Controls.Add(count, 1, 0);
            selectButton = Theme.Button(Words.Pick("多选", "Select"), () => gallery.SelectMode(!gallery.IsSelecting));
            selectButton.Anchor = AnchorStyles.Right;
            listHeader.Controls.Add(selectButton, 2, 0);
            favoritesBar=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,WrapContents=true,BackColor=Color.White};
            layout.Controls.Add(favoritesBar,0,1);
            layout.Controls.Add(listHeader, 0, 2);

            gallery = new HistoryGallery { Dock = DockStyle.Fill, Margin = new Padding(0), Font = Theme.Font(9f) };
            gallery.OpenImage += ViewShot;
            gallery.SelectionChanged += UpdateSelection;
            layout.Controls.Add(gallery, 0, 3);

            var footer = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
                BackColor = Theme.Paper };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            help = new Label { Dock = DockStyle.Fill, AutoSize = true, ForeColor = Theme.Muted, Padding = new Padding(12, 8, 0, 8),
                TextAlign = ContentAlignment.MiddleLeft, Text = Words.Pick("单击查看大图 · Ctrl 加点选 · 按住鼠标可拖选", "Click to view · Ctrl-click to select · Drag to select a range") };
            footer.Controls.Add(help, 0, 0);
            selectionBar = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1,
                Padding = new Padding(8), BackColor = Color.White };
            selectionBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            selectionBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            selectionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            selectionBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            deleteButton = Theme.Button(Words.Pick("删除", "Delete"), DeleteSelection);
            deleteButton.ForeColor = Color.FromArgb(160, 40, 52);
            deleteButton.Anchor = AnchorStyles.Left;
            deleteButton.Margin = new Padding(0);
            selectionBar.Controls.Add(deleteButton, 0, 0);
            selected = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Ink };
            selectionBar.Controls.Add(selected, 1, 0);
            shareButton = Theme.Button(Words.Pick("分享", "Share"), ShareSelection, true);
            shareButton.Anchor = AnchorStyles.Right;
            shareButton.Margin = new Padding(0);
            var outputs=new FlowLayoutPanel {AutoSize=true,WrapContents=false};
            outputs.Controls.Add(Theme.Button(Words.Pick("收藏","Favorite"),()=>FavoriteSelection()));
            outputs.Controls.Add(shareButton);
            selectionBar.Controls.Add(outputs, 2, 0);
            footer.Controls.Add(selectionBar, 0, 1);
            layout.Controls.Add(footer, 0, 4);
            Controls.Add(layout);
            Reload();
        }

        private void RefreshFavoriteBar(){
            if(favoritesBar==null)return;
            favoritesBar.SuspendLayout();
            try{
                while(favoritesBar.Controls.Count>0)favoritesBar.Controls[0].Dispose();
                var label=new Label{AutoSize=true,Padding=new Padding(6,9,3,4),ForeColor=Theme.Green,Text=Words.Pick("收藏夹","Favorites")};
                favoritesBar.Controls.Add(label);
                var recent=storage.Favorites.List().Take(3).ToArray();
                if(recent.Length==0)favoritesBar.Controls.Add(new Label{AutoSize=true,Padding=new Padding(3,9,3,4),
                    ForeColor=Theme.Muted,Text=Words.Pick("从截图历史收藏，或拖入中转站","Favorite a screenshot or drop items into the shelf")});
                foreach(var item in recent){
                    var favorite=item;string title=favorite.Name;
                    var button=Theme.Button(title.Length>18?title.Substring(0,17)+"…":title,()=>selectFavorite(favorite.SelectionKey));
                    button.AccessibleDescription=favorite.Kind==FavoriteKind.Text?favorite.Name:favorite.Value;favoritesBar.Controls.Add(button);
                }
            }finally{favoritesBar.ResumeLayout();}
        }
        internal void Reload()
        {
            RefreshFavoriteBar();
            gallery.Replace(storage.List());
            count.Text = gallery.Shots.Length + " / " + storage.Limit;
        }

        internal void UpdateShortcut(bool registered)
        {
            Shortcut capture = storage.Shortcuts[Command.Capture];
            shortcut.Text = !registered ? Words.Pick("快捷键暂不可用", "Capture shortcuts unavailable") : capture.Count == 0 ? Words.Pick("截图快捷键未设置", "Capture shortcut unassigned") : capture + Words.Pick("  全局截图", "  Global capture");
        }

        internal bool Viewing { get { return viewer != null; } }

        internal void HideForCapture()
        {
            if (viewer != null) viewer.Close();
            Hide();
        }

        private void ViewShot(int index)
        {
            using (var modal = new HistoryViewer(gallery.Shots, index, Screen.FromControl(this).Bounds, pinHistory, FavoriteShots)) {
                viewer = modal;
                modal.ShowDialog(this);
                viewer = null;
            }
        }

        private void UpdateSelection()
        {
            int number = gallery.SelectedShots().Length;
            selectionBar.Visible = gallery.IsSelecting;
            help.Visible = !gallery.IsSelecting;
            selectButton.Text = gallery.IsSelecting ? Words.Pick("取消选择", "Cancel selection") : Words.Pick("多选", "Select");
            selected.Text = string.Format(Words.Pick("已选 {0} 张", "{0} selected"), number);
            shareButton.Enabled = number > 0 && !sharing;
            deleteButton.Enabled = number > 0;
        }

        internal bool FavoriteSelection(){
            if(viewer!=null){viewer.FavoriteCurrent();return true;}
            if(!Native.IsForeground(this)||!gallery.IsSelecting)return false;
            var shots=gallery.SelectedShots();if(shots.Length==0)return false;
            FavoriteShots(shots);return true;
        }
        private void FavoriteShots(SavedShot[] shots){
            try{storage.Favorites.Change(shots.Select(x=>new Favorite(FavoriteKind.File,x.Path)),true);
                RefreshFavoriteBar();favoritesChanged();selected.Text=Words.Pick("已收藏 ","Saved to favorites: ")+shots.Length;}
            catch(Exception e){MessageBox.Show(this,e.Message,"FrameCut");}
        }

        private void DeleteSelection()
        {
            SavedShot[] images = gallery.SelectedShots();
            if (images.Length == 0) return;
            if (MessageBox.Show(this, string.Format(Words.Pick("删除选中的 {0} 张历史截图？", "Delete {0} selected screenshots from history?"), images.Length), "一帧截图",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            int failed = 0;
            foreach (SavedShot shot in images) {
                try { using (UserFiles.Enter()) File.Delete(shot.Path); }
                catch (IOException) { failed++; }
                catch (UnauthorizedAccessException) { failed++; }
            }
            Reload();
            if (failed > 0) MessageBox.Show(this, string.Format(Words.Pick("{0} 张截图删除失败。", "Failed to delete {0} screenshots."), failed), "一帧截图");
        }

        private async void ShareSelection()
        {
            SavedShot[] images = gallery.SelectedShots();
            if (images.Length == 0 || sharing) return;
            sharing = true;
            UpdateSelection();
            try {
                await desktopShare.Show(this, images);
            } catch (Exception error) {
                if (IsDisposed) return;
                try {
                    ShotStorage.CopyFiles(images);
                    MessageBox.Show(this, Words.Pick("Windows 分享面板未能打开。已把选中的图片文件放进剪贴板，可以在目标应用中粘贴。", "Windows sharing is unavailable. The selected files have been copied to the clipboard."), Words.Pick("一帧截图", "FrameCut"));
                } catch (Exception) {
                    MessageBox.Show(this, Words.Pick("无法分享所选截图。", "Could not share the selected screenshots.") + Environment.NewLine + error.Message, Words.Pick("一帧截图", "FrameCut"));
                }
            } finally {
                sharing = false;
                if (!IsDisposed) UpdateSelection();
            }
        }

        internal bool CanRun(Command action)
        {
            if (viewer != null) return Native.IsForeground(viewer) && viewer.CanRun(action);
            return Native.IsForeground(this) && ((action == Command.SelectHistory && gallery.Shots.Length > 0)
                || (action == Command.ClearHistorySelection && gallery.IsSelecting));
        }

        internal void Run(Command action)
        {
            if (viewer != null) viewer.Run(action);
            else if (action == Command.SelectHistory) gallery.SelectAll();
            else if (action == Command.ClearHistorySelection) gallery.SelectMode(false);
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            RefreshFavoriteBar();
            Native.MakeOpaque(Handle);
            Invalidate(true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Paper);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!AllowClose && e.CloseReason == CloseReason.UserClosing) {
                e.Cancel = true;
                Hide();
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) desktopShare.Dispose();
            base.Dispose(disposing);
        }
    }
}

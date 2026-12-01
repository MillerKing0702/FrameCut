using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class HomeWindow : GlassForm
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
        private readonly GlassSwitch pages;
        private readonly Panel historyPage;
        private readonly LibraryFavorites favoritePage;
        private readonly Action<SavedShot> pinHistory;
        private readonly Action favoritesChanged;
        private readonly Button shelfButton;
        internal bool CanFavoriteHere {get{return (viewer!=null && Native.IsForeground(viewer)) || Native.IsForeground(this) && (pages.Index==1||gallery.IsSelecting);}}
        internal void UpdateShelfEntry(){shelfButton.Visible=storage.ShelfEnabled;}
        internal event Action<bool> RecordRequested;
        private readonly ContextMenuStrip recordingMenu=new ContextMenuStrip();
        internal bool AllowClose { private get; set; }

        internal HomeWindow(ShotStorage storage, Icon appIcon, Action capture, Action settings, Action openFavorites, Action<int> selectFavorite, Action<SavedShot> pinHistory, Action favoritesChanged)
        {
            this.storage = storage;
            this.pinHistory=pinHistory; this.favoritesChanged=favoritesChanged;
            Icon = appIcon;
            Text = Words.Pick("一帧截图", "FrameCut");
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(880,640);
            MinimumSize = new Size(600,420);
            Font = Theme.Font(10);DoubleBuffered=true;BackColor=Glass.Canvas;
            var layout = new TableLayoutPanel {Dock=DockStyle.Fill, ColumnCount=1, RowCount=3,
                BackColor=Color.Transparent,Padding=new Padding(20,9,20,16)};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var header=new TableLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,ColumnCount=3,BackColor=Color.Transparent,
                Padding=new Padding(0,6,0,11)};
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            header.Controls.Add(new BrandIcon{Anchor=AnchorStyles.Left,Margin=new Padding(2,2,11,2)},0,0);
            var brand=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoSize=true,BackColor=Color.Transparent};
            brand.Controls.Add(Glass.Label(Words.Pick("一帧截图","FrameCut"),16,true));
            shortcut=Glass.Label("",9);brand.Controls.Add(shortcut);header.Controls.Add(brand,1,0);
            var commands=new FlowLayoutPanel{AutoSize=true,Anchor=AnchorStyles.Right,WrapContents=false,BackColor=Color.Transparent};
            commands.Controls.Add(Glass.Button(Words.Pick("截图","Capture"),capture,true));
            var record=Glass.Button(Words.Pick("录制","Record"),delegate{});
            recordingMenu.Items.Add(Words.Pick("区域录屏","Record video"),null,delegate{if(RecordRequested!=null)RecordRequested(false);});
            recordingMenu.Items.Add(Words.Pick("制作 GIF 动图","Record GIF"),null,delegate{if(RecordRequested!=null)RecordRequested(true);});
            recordingMenu.Items.Add(Words.Pick("从视频导出 GIF…","Export GIF from video…"),null,delegate{try{UserFiles.StartExport(null);}catch(Exception e){MessageBox.Show(this,e.Message,"FrameCut");}});
            record.Click+=delegate{recordingMenu.Show(record,0,record.Height);};commands.Controls.Add(record);
            shelfButton=Glass.Button(Words.Pick("中转站","Shelf"),openFavorites);commands.Controls.Add(shelfButton);UpdateShelfEntry();
            commands.Controls.Add(Glass.Button(Words.Pick("设置","Settings"),settings));
            header.Controls.Add(commands,2,0);layout.Controls.Add(header,0,0);
            var nav=new TableLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,ColumnCount=3,BackColor=Color.Transparent,
                Padding=new Padding(0,2,0,8)};
            nav.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));nav.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            nav.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pages=new GlassSwitch(Words.Pick("历史记录","History"),Words.Pick("收藏夹","Favorites"));
            nav.Controls.Add(pages,0,0);
            count=Glass.Label("",9);count.Anchor=AnchorStyles.Right;count.Margin=new Padding(0,0,12,0);nav.Controls.Add(count,1,0);
            selectButton=Glass.Button(Words.Pick("多选","Select"),()=>gallery.SelectMode(!gallery.IsSelecting));
            nav.Controls.Add(selectButton,2,0);layout.Controls.Add(nav,0,1);

            var card=new GlassCard{Dock=DockStyle.Fill,Margin=Padding.Empty,Padding=new Padding(10)};
            historyPage=new Panel{Dock=DockStyle.Fill,BackColor=Glass.Sheet};
            gallery=new HistoryGallery{Dock=DockStyle.Fill,Margin=Padding.Empty,Font=Theme.Font(9f)};
            gallery.OpenImage+=ViewShot;gallery.SelectionChanged+=UpdateSelection;gallery.DeleteRequested+=DeleteShots;
            help=Glass.Label(Words.Pick("单击预览    ·    Ctrl 加选    ·    拖动连选","Click to preview   ·   Ctrl-click to select   ·   Drag for a range"),9);
            help.Dock=DockStyle.Bottom;help.Padding=new Padding(8,6,4,2);help.Height=32;
            selectionBar=new TableLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,ColumnCount=3,Visible=false,BackColor=Color.White};
            selectionBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));selectionBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            selectionBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            deleteButton=Glass.Button(Words.Pick("删除","Delete"),DeleteSelection);selectionBar.Controls.Add(deleteButton,0,0);
            selected=Glass.Label("",10);selected.Anchor=AnchorStyles.Left;selectionBar.Controls.Add(selected,1,0);
            var outputs=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
            outputs.Controls.Add(Glass.Button(Words.Pick("收藏","Favorite"),()=>FavoriteSelection()));
            shareButton=Glass.Button(Words.Pick("分享","Share"),ShareSelection,true);outputs.Controls.Add(shareButton);
            selectionBar.Controls.Add(outputs,2,0);
            historyPage.Controls.Add(gallery);historyPage.Controls.Add(help);historyPage.Controls.Add(selectionBar);
            favoritePage=new LibraryFavorites(storage,selectFavorite,delegate{UpdateCount();favoritesChanged();}){Dock=DockStyle.Fill,Visible=false};
            card.Controls.Add(historyPage);card.Controls.Add(favoritePage);
            layout.Controls.Add(card,0,2);Controls.Add(layout);
            pages.Changed+=delegate(int page){
                bool history=page==0;
                if(!history)favoritePage.Reload();
                historyPage.Visible=history;favoritePage.Visible=!history;selectButton.Visible=history;
                if(history)historyPage.BringToFront();else favoritePage.BringToFront();
                UpdateCount();
            };
            Reload();
        }

        private void UpdateCount(){
            count.Text=pages.Index==0?gallery.Shots.Length+" / "+storage.Limit:
                favoritePage.Total+Words.Pick(" 项收藏"," favorites");
        }
        internal void Reload(){
            gallery.Replace(storage.List());
            if(pages.Index==1)favoritePage.Reload();
            UpdateCount();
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
            if(!Native.IsForeground(this))return false;
            if(pages.Index==1){favoritePage.AddAction();return true;}
            if(!gallery.IsSelecting)return false;
            var shots=gallery.SelectedShots();if(shots.Length==0)return false;
            FavoriteShots(shots);return true;
        }
        private void FavoriteShots(SavedShot[] shots){
            try{storage.Favorites.Change(shots.Select(x=>new Favorite(FavoriteKind.File,x.Path)),true);
                if(pages.Index==1)favoritePage.Reload();favoritesChanged();selected.Text=Words.Pick("已收藏 ","Saved to favorites: ")+shots.Length;}
            catch(Exception e){MessageBox.Show(this,e.Message,"FrameCut");}
        }

        private void DeleteSelection(){DeleteShots(gallery.SelectedShots());}
        private void DeleteShots(SavedShot[] images)
        {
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
            return pages.Index==0 && Native.IsForeground(this) && ((action == Command.SelectHistory && gallery.Shots.Length > 0)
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
            if(pages!=null && pages.Index==1){favoritePage.Reload();UpdateCount();}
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
            if (disposing) {desktopShare.Dispose();recordingMenu.Dispose();}
            base.Dispose(disposing);
        }
    }
}

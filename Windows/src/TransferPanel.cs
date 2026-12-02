using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class TransferPanel : GlassForm
    {
        private readonly ShotStorage storage;
        private readonly Action<SavedShot> pinHistory;
        private readonly GlassSwitch tabs=new GlassSwitch(Words.Pick("收藏夹","Favorites"),Words.Pick("历史记录","History"),Words.Pick("工具","Tools"));
        private Button write;
        private TextNoteWindow note;
        internal event Action NoteClosed;
        internal bool HasNote{get{return note!=null&&!note.IsDisposed;}}
        private readonly Panel content=new Panel{Dock=DockStyle.Fill,BackColor=Glass.Sheet};
        private readonly Label empty=Glass.Label("",12);
        private readonly ShelfList favorites = NewList(), history = NewList();
        private readonly Button add,remove,pin,makeGif;
        private readonly FlowLayoutPanel targets;
        private readonly Label status;
        private readonly ContextMenuStrip addMenu = new ContextMenuStrip();
        private readonly FavoritePreview preview=new FavoritePreview();
        private Favorite dragging, shownTarget;
        private DropStrip strip;
        private System.Collections.Generic.List<OpenTarget> currentOptions;

        private bool showTargets=true;
        internal bool ShowTargets {set{if(showTargets==value)return;showTargets=value;shownTarget=null;RefreshTargets();}}
        internal TransferPanel(ShotStorage storage,Icon icon,Action<SavedShot> pinHistory)
        {
            this.storage=storage; this.pinHistory=pinHistory;showTargets=storage.ShelfTargets;
            Text=Words.Pick("一帧截图 · 中转站","FrameCut · Shelf");
            Icon=icon; Font=Theme.Font(10); TopMost=true; ShowInTaskbar=false;
            AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(604,536); MinimumSize=new Size(415,340);
            MinimizeBox=false;DoubleBuffered=true;
            StartPosition=FormStartPosition.Manual; BackColor=Glass.Canvas;
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(16,10,16,12),BackColor=Color.Transparent};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var top=new TableLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,ColumnCount=3,BackColor=Color.Transparent,Padding=new Padding(0,0,0,6)};
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.Controls.Add(new BrandIcon{Size=new Size(35,35),Margin=new Padding(0,2,8,2)},0,0);
            var title=Glass.Label(Words.Pick("中转站","Shelf"),16,true);title.Anchor=AnchorStyles.Left;top.Controls.Add(title,1,0);
            add=Glass.Button(Words.Pick("＋ 收藏","＋ Favorite"),AddAction,true);top.Controls.Add(add,2,0);
            var toolbar=new TableLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,ColumnCount=2,BackColor=Color.Transparent,Padding=new Padding(0,2,0,6)};
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            toolbar.Controls.Add(tabs,0,0);
            remove=Glass.Button(Words.Pick("移除收藏","Remove"),RemoveSelected);
            pin=Glass.Button(Words.Pick("贴到屏幕","Pin to screen"),PinSelected);
            makeGif=Glass.Button(Words.Pick("导出 GIF…","Export GIF…"),delegate{
                var item=Selected;if(item==null)return;
                Guard(()=>UserFiles.StartExport(item.SelectionKey));
            });
            var actions=new FlowLayoutPanel{AutoSize=true,Anchor=AnchorStyles.Right,WrapContents=false,BackColor=Color.Transparent};
            actions.Controls.AddRange(new Control[]{makeGif,remove,pin});toolbar.Controls.Add(actions,1,0);
            addMenu.Items.Add(Words.Pick("选择文件…","Choose files…"),null,delegate{
                using(var dlg=new OpenFileDialog{Multiselect=true,Filter=Words.Pick("所有文件|*.*","All files|*.*")})
                    if(dlg.ShowDialog(this)==DialogResult.OK) Guard(()=>AddItems(dlg.FileNames.Select(Favorite.FromPath).ToArray()));
            });
            addMenu.Items.Add(Words.Pick("选择文件夹…","Choose folder…"),null,delegate{
                using(var dlg=new FolderBrowserDialog())if(dlg.ShowDialog(this)==DialogResult.OK)
                    Guard(()=>AddItems(new[]{Favorite.FromPath(dlg.SelectedPath)}));
            });
            addMenu.Items.Add(Words.Pick("收藏剪贴板内容","Add from clipboard"),null,delegate {
                Guard(()=>AddItems(storage.Favorites.ReadDrop(Clipboard.GetDataObject())));
            });
            var card=new GlassCard{Dock=DockStyle.Fill,Padding=new Padding(8),Margin=Padding.Empty};card.Controls.Add(content);
            AddList(favorites);AddList(history);
            empty.Dock=DockStyle.Fill;empty.AutoSize=false;empty.TextAlign=ContentAlignment.MiddleCenter;empty.BackColor=content.BackColor;
            content.Controls.Add(empty);content.Controls.Add(preview);
            tabs.Changed+=delegate{RefreshItems();};
            targets=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=false,Height=60,AutoScroll=true,WrapContents=false,BackColor=Color.Transparent};
            status=Glass.Label("",9);status.Margin=new Padding(3,6,3,2);status.MaximumSize=new Size(505,0);
            layout.Controls.Add(top,0,0);layout.Controls.Add(toolbar,0,1);layout.Controls.Add(card,0,2);
            layout.Controls.Add(status,0,3);layout.Controls.Add(targets,0,4);Controls.Add(layout);
            AcceptFavorites(this);AcceptFavorites(favorites);AcceptFavorites(add);AcceptFavorites(tabs);AcceptFavorites(empty);AcceptFavorites(content);
            FormClosing+=delegate(object o,FormClosingEventArgs e){if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}};
            RefreshItems();
        }

        private static ShelfList NewList()
        {
            var list=new ShelfList{Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,HideSelection=false,
                MultiSelect=false,BorderStyle=BorderStyle.None,HeaderStyle=ColumnHeaderStyle.Nonclickable,ShowItemToolTips=true};
            list.StyleCards();
            return list;
        }

        private void AddList(ListView list)
        {
            content.Controls.Add(list);
            list.SelectedIndexChanged+=delegate{RefreshTargets();};
            list.GiveFeedback+=delegate {if(strip!=null)strip.Place();};
            list.ItemDrag+=delegate(object sender,ItemDragEventArgs e){
                var row=e.Item as ListViewItem; if(row==null)return;
                row.Selected=true;
                Favorite item=Item(row);
                Guard(delegate {
                    var data=item.DragData();dragging=item;
                    try {
                        if(!showTargets){list.DoDragDrop(data,DragDropEffects.Copy);return;}
                        using(strip=new DropStrip(item,currentOptions??ShellTargets.For(item,this),OpenAfterDrop)){
                            strip.Place();strip.Show();strip.Update();
                            list.DoDragDrop(data,DragDropEffects.Copy);
                        }
                    } finally {strip=null;dragging=null;}
                });
            };
            ((ShelfList)list).AttachMenu(list==history?Words.Pick("贴到屏幕","Pin to screen"):Words.Pick("打开所选项","Open selected item"),
                delegate{if(list==history)PinSelected();else OpenSelected();},
                list==history?Words.Pick("删除历史截图…","Delete from history…"):Words.Pick("从收藏夹移除","Remove from favorites"),
                delegate{if(list==history)DeleteHistory();else RemoveSelected();});
            list.DoubleClick+=delegate{
                if(list==history)PinSelected();
                else OpenSelected();
            };
        }

        private static Favorite Item(ListViewItem row)
        {
            var shot=row.Tag as SavedShot;
            return shot==null ? (Favorite)row.Tag : new Favorite(FavoriteKind.File,shot.Path);
        }
        private ShelfList Current {get{return tabs.Index==1?history:favorites;}}
        private Favorite Selected {get{return Current.SelectedItems.Count==0?null:Item(Current.SelectedItems[0]);}}

        internal void ShowFavorites(){tabs.Choose(0);RefreshItems();}
        internal void SelectFavorite(int key){
            foreach(ListViewItem row in favorites.Items)if(Item(row).SelectionKey==key){
                row.Selected=true;row.EnsureVisible();break;
            }
        }
        internal void AddAction()
        {
            if(tabs.Index==1 && Selected!=null)Guard(()=>AddItems(new[]{Selected}));
            else {tabs.Choose(0);addMenu.Show(add,0,add.Height);}
        }

        private void AcceptFavorites(Control target)
        {
            target.AllowDrop=true;
            target.DragEnter+=delegate(object o,DragEventArgs e){
                bool can=FavoriteImages.CanAccept(e.Data);
                e.Effect=can && (e.AllowedEffect & DragDropEffects.Copy)!=0?DragDropEffects.Copy:DragDropEffects.None;
            };
            target.DragDrop+=delegate(object o,DragEventArgs e){Guard(()=>AddItems(storage.Favorites.ReadDrop(e.Data)));};
        }
        private void AddItems(Favorite[] entries)
        {
            if(entries.Length==0){status.Text=Words.Pick("请选择文件、文件夹、图片或文字。","Choose files, a folder, an image or text.");return;}
            storage.Favorites.Change(entries,true);ShowFavorites();
            var target=entries.Last();foreach(ListViewItem i in favorites.Items)if(Item(i).Same(target)){i.Selected=true;i.EnsureVisible();break;}
        }
        private void RemoveSelected()
        {
            var item=Selected;if(item==null||Current!=favorites)return;
            Guard(delegate{storage.Favorites.Change(new[]{item},false);RefreshItems();});
        }
        private void OpenSelected(){
            var item=Selected;if(item==null)return;
            if(item.Kind==FavoriteKind.Text)FavoritePreview.Expand(this,item.Value);
            else Guard(()=>OpenExisting(item,ShellTargets.DefaultTarget(item)));
        }
        private void DeleteHistory(){
            if(Current!=history||history.SelectedItems.Count==0)return;
            var shot=(SavedShot)history.SelectedItems[0].Tag;
            if(MessageBox.Show(this,Words.Pick("删除这张应用内历史截图？","Delete this screenshot from app history?"),"FrameCut",
                MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            Guard(delegate{using(UserFiles.Enter())File.Delete(shot.Path);RefreshItems();});
        }
        private void PinSelected()
        {
            if(Current==history && history.SelectedItems.Count>0)pinHistory((SavedShot)history.SelectedItems[0].Tag);
        }

        internal void RefreshItems()
        {
            if(targets==null)return;
            if(tabs.Index==2){
                if(write==null){
                    write=Glass.Button(Words.Pick("写文字","Write text"),OpenNote,true);
                    write.Location=new Point(8,8);content.Controls.Add(write);
                }
                status.Text="";
                write.Show();write.BringToFront();
                favorites.Hide();history.Hide();preview.Hide();empty.Hide();
                add.Hide();remove.Hide();pin.Hide();makeGif.Hide();targets.Hide();
                shownTarget=null;
                return;
            }
            if(write!=null)write.Hide();
            add.Show();
            var list=Current;
            Favorite before=Selected;
            list.ResetPreviews();list.BeginUpdate();
            try {
                list.Items.Clear();
                if(list==favorites){
                    foreach(var f in storage.Favorites.List()){
                        string type=f.Kind==FavoriteKind.Text?Words.Pick("文本","Text"):f.Kind==FavoriteKind.Folder?
                            Words.Pick("文件夹","Folder"):Path.GetExtension(f.Value).TrimStart('.').ToUpperInvariant();
                        string detail=f.Kind==FavoriteKind.Text && f.Value.Length>180 ? f.Value.Substring(0,180)+"…" : f.Value;
                        var row=new ListViewItem(new[]{f.Name,type,detail.Replace("\r"," ").Replace("\n"," ")}){Tag=f,ToolTipText=detail};
                        row.ImageIndex=list.Badge(type.Length==0?"FILE":type);list.Items.Add(row);if(before!=null&&before.Same(f))row.Selected=true;
                    }
                }else foreach(var shot in storage.List()){
                    var row=new ListViewItem(new[]{shot.Created.ToString("yyyy-MM-dd HH:mm:ss"),"PNG",Path.GetFileName(shot.Path)}){Tag=shot,ToolTipText=shot.Path};
                    row.ImageIndex=list.Badge("PNG");list.Items.Add(row);if(before!=null&&before.Same(Item(row)))row.Selected=true;
                }
            }finally{list.EndUpdate();}
            bool any=list.Items.Count!=0;
            favorites.Visible=list==favorites&&any;history.Visible=list==history&&any;
            empty.Text=list==favorites?Words.Pick("拖入文件或文字，开始收藏","Drop files or text to start your collection"):
                Words.Pick("还没有截图","No screenshots yet");
            empty.Visible=!any;preview.SendToBack();
            remove.Visible=list==favorites;pin.Visible=list==history;RefreshTargets();
        }

        private void RefreshTargets()
        {
            if(targets==null || status==null || tabs.Index==2)return;
            var item=Selected;
            remove.Enabled=item!=null;pin.Enabled=item!=null;
            string ext=item!=null&&item.Kind==FavoriteKind.File?Path.GetExtension(item.Value).ToLowerInvariant():"";
            makeGif.Visible=ext==".mp4"||ext==".mkv"||ext==".mov"||ext==".avi"||ext==".wmv";
            preview.ShowItem(item);
            if(item!=null && shownTarget!=null && shownTarget.Same(item))return;
            shownTarget=item;
            currentOptions=null;
            while(targets.Controls.Count>0)targets.Controls[0].Dispose();
            status.Text=item==null?Words.Pick("拖入文件、文件夹或文字以收藏","Drop files, folders or text to save a favorite"):
                Words.Pick("打开方式 · 拖到下方应用，或直接拖到其他窗口","Open with · Drop on an app below, or drag to another window");
            targets.Visible=item!=null && showTargets;
            if(item==null)return;
            if(!showTargets){status.Text=Words.Pick("可直接拖到其他窗口","Drag to another window");return;}
            Guard(delegate{
                currentOptions=ShellTargets.For(item,this);
                foreach(var option in currentOptions){
                    var action=option;
                    var button=Glass.Button(action.Label,()=>Guard(()=>OpenExisting(item,action)));
                    button.AllowDrop=true;
                    button.DragEnter+=delegate(object s,DragEventArgs e){e.Effect=dragging!=null && dragging.Same(item)?DragDropEffects.Copy:DragDropEffects.None;};
                    button.DragDrop+=delegate(object s,DragEventArgs e){
                        if(dragging!=null && dragging.Same(item))OpenAfterDrop(action);
                    };
                    targets.Controls.Add(button);
                }
            });
        }

        private void OpenNote(){
            if(note==null || note.IsDisposed){
                note=new TextNoteWindow(storage.Favorites,Icon);
                note.FormClosed+=delegate{if(NoteClosed!=null)NoteClosed();};
                var area=Screen.FromControl(this).WorkingArea;
                int x=Right+note.Width<=area.Right?Right+4:Left-note.Width-4;
                note.Location=new Point(Theme.Clamp(x,area.Left,area.Right-note.Width),Theme.Clamp(Top,area.Top,area.Bottom-note.Height));
            }
            Hide();
            note.Show();note.BringToFront();note.Activate();note.Composer.FocusInput();
        }
        internal void CaptureText(bool capture){if(note!=null&&!note.IsDisposed)note.CaptureMode(capture);}
        internal bool InDrag {get{return dragging!=null||note!=null&&!note.IsDisposed&&note.Dragging;}}
        private void OpenAfterDrop(OpenTarget target) {
            Favorite expected=dragging;
            BeginInvoke((Action)(()=>Guard(()=>OpenExisting(expected,target))));
        }
        private static void OpenExisting(Favorite item,OpenTarget target){
            if(item==null)return;
            if(item.Kind!=FavoriteKind.Text && !Directory.Exists(item.Value) && !File.Exists(item.Value))
                throw new FileNotFoundException(Words.Pick("原路径已失效","Original path is unavailable"),item.Value);
            target.Open();
        }
        private void Guard(Action action)
        {
            try{action();}catch(Exception e){status.Text=e.Message;}
        }
        protected override void Dispose(bool disposing){if(disposing){addMenu.Dispose();if(note!=null)note.Dispose();}base.Dispose(disposing);}
    }
}

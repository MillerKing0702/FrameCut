using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class TransferPanel : Form
    {
        private readonly ShotStorage storage;
        private readonly Action<SavedShot> pinHistory;
        private readonly TabControl tabs = new TabControl();
        private readonly ShelfList favorites = NewList(), history = NewList();
        private readonly Button add,remove,pin;
        private readonly FlowLayoutPanel targets;
        private readonly Label status;
        private readonly ContextMenuStrip addMenu = new ContextMenuStrip();
        private Favorite dragging, shownTarget;
        private DropStrip strip;
        private System.Collections.Generic.List<OpenTarget> currentOptions;

        internal TransferPanel(ShotStorage storage,Icon icon,Action<SavedShot> pinHistory)
        {
            this.storage=storage; this.pinHistory=pinHistory;
            Text=Words.Pick("一帧截图 · 中转站","FrameCut · Shelf");
            Icon=icon; Font=Theme.Font(10); TopMost=true; ShowInTaskbar=false;
            AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(556,464); MinimumSize=new Size(390,315);
            StartPosition=FormStartPosition.Manual; BackColor=Theme.Paper;
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Padding=new Padding(10)};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var toolbar=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,WrapContents=true};
            add=Theme.Button(Words.Pick("＋ 收藏","＋ Favorite"),AddAction,true);
            remove=Theme.Button(Words.Pick("移除收藏","Remove"),RemoveSelected);
            pin=Theme.Button(Words.Pick("贴到屏幕","Pin to screen"),PinSelected);
            toolbar.Controls.AddRange(new Control[]{add,remove,pin});
            addMenu.Items.Add(Words.Pick("选择文件…","Choose files…"),null,delegate{
                using(var dlg=new OpenFileDialog{Multiselect=true,Filter=Words.Pick("所有文件|*.*","All files|*.*")})
                    if(dlg.ShowDialog(this)==DialogResult.OK) Guard(()=>AddItems(dlg.FileNames.Select(Favorite.FromPath).ToArray()));
            });
            addMenu.Items.Add(Words.Pick("选择文件夹…","Choose folder…"),null,delegate{
                using(var dlg=new FolderBrowserDialog())if(dlg.ShowDialog(this)==DialogResult.OK)
                    Guard(()=>AddItems(new[]{Favorite.FromPath(dlg.SelectedPath)}));
            });
            addMenu.Items.Add(Words.Pick("收藏剪贴板文件或文字","Save clipboard files or text"),null,delegate {
                Guard(()=>AddItems(Favorite.ReadDrop(Clipboard.GetDataObject())));
            });
            tabs.Dock=DockStyle.Fill;
            AddTab(Words.Pick("收藏夹","Favorites"),favorites);
            AddTab(Words.Pick("截图历史","History"),history);
            tabs.SelectedIndexChanged+=delegate {RefreshItems();};
            targets=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=false,Height=64,AutoScroll=true,
                WrapContents=false,BackColor=Color.White,Padding=new Padding(4)};
            status=new Label{AutoSize=true,MaximumSize=new Size(510,0),ForeColor=Theme.Muted,Margin=new Padding(4,6,4,3)};
            layout.Controls.Add(toolbar,0,0);layout.Controls.Add(tabs,0,1);layout.Controls.Add(status,0,2);layout.Controls.Add(targets,0,3);
            Controls.Add(layout);
            AcceptFavorites(this);AcceptFavorites(favorites);AcceptFavorites(add);AcceptFavorites(tabs);
            FormClosing+=delegate(object o,FormClosingEventArgs e){if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}};
            RefreshItems();
        }

        private static ShelfList NewList()
        {
            var list=new ShelfList{Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,HideSelection=false,
                MultiSelect=false,BorderStyle=BorderStyle.None,HeaderStyle=ColumnHeaderStyle.Nonclickable,ShowItemToolTips=true};
            list.Columns.Add(Words.Pick("名称","Name"),220);list.Columns.Add(Words.Pick("类型","Type"),72);
            list.Columns.Add(Words.Pick("位置 / 内容","Location / content"),230);
            list.Resize+=delegate{int w=list.ClientSize.Width;list.Columns[0].Width=Math.Max(108,w*42/100);
                list.Columns[1].Width=72;list.Columns[2].Width=Math.Max(90,w-list.Columns[0].Width-88);};
            return list;
        }

        private void AddTab(string label,ListView list)
        {
            var page=new TabPage(label){Padding=new Padding(3)};page.Controls.Add(list);tabs.TabPages.Add(page);
            list.SelectedIndexChanged+=delegate{RefreshTargets();};
            list.GiveFeedback+=delegate {if(strip!=null)strip.Place();};
            list.ItemDrag+=delegate(object sender,ItemDragEventArgs e){
                var row=e.Item as ListViewItem; if(row==null)return;
                row.Selected=true;
                Favorite item=Item(row);
                Guard(delegate {
                    var data=item.DragData();dragging=item;
                    try {
                        using(strip=new DropStrip(item,currentOptions??ShellTargets.For(item,this),OpenAfterDrop)){
                            strip.Place();strip.Show();strip.Update();
                            list.DoDragDrop(data,DragDropEffects.Copy);
                        }
                    } finally {strip=null;dragging=null;}
                });
            };
            list.DoubleClick+=delegate{
                if(list==history)PinSelected();
                else if(Selected!=null)Guard(()=>OpenExisting(Selected,ShellTargets.For(Selected,this)[0]));
            };
        }

        private static Favorite Item(ListViewItem row)
        {
            var shot=row.Tag as SavedShot;
            return shot==null ? (Favorite)row.Tag : new Favorite(FavoriteKind.File,shot.Path);
        }
        private ShelfList Current {get{return tabs.SelectedIndex==1?history:favorites;}}
        private Favorite Selected {get{return Current.SelectedItems.Count==0?null:Item(Current.SelectedItems[0]);}}

        internal void ShowFavorites(){tabs.SelectedIndex=0;RefreshItems();}
        internal void SelectFavorite(int key){
            foreach(ListViewItem row in favorites.Items)if(Item(row).SelectionKey==key){
                row.Selected=true;row.EnsureVisible();break;
            }
        }
        internal void AddAction()
        {
            if(tabs.SelectedIndex==1 && Selected!=null)Guard(()=>AddItems(new[]{Selected}));
            else {tabs.SelectedIndex=0;addMenu.Show(add,0,add.Height);}
        }

        private void AcceptFavorites(Control target)
        {
            target.AllowDrop=true;
            target.DragEnter+=delegate(object o,DragEventArgs e){
                bool can=e.Data.GetDataPresent(DataFormats.FileDrop,false)||e.Data.GetDataPresent(DataFormats.UnicodeText,false)||
                    e.Data.GetDataPresent(DataFormats.Text,false);
                e.Effect=can && (e.AllowedEffect & DragDropEffects.Copy)!=0?DragDropEffects.Copy:DragDropEffects.None;
            };
            target.DragDrop+=delegate(object o,DragEventArgs e){Guard(()=>AddItems(Favorite.ReadDrop(e.Data)));};
        }
        private void AddItems(Favorite[] entries)
        {
            if(entries.Length==0){status.Text=Words.Pick("请选择文件、文件夹或文字。","Choose files, a folder or text.");return;}
            storage.Favorites.Change(entries,true);ShowFavorites();
            var target=entries.Last();foreach(ListViewItem i in favorites.Items)if(Item(i).Same(target)){i.Selected=true;i.EnsureVisible();break;}
        }
        private void RemoveSelected()
        {
            var item=Selected;if(item==null||Current!=favorites)return;
            Guard(delegate{storage.Favorites.Change(new[]{item},false);RefreshItems();});
        }
        private void PinSelected()
        {
            if(Current==history && history.SelectedItems.Count>0)pinHistory((SavedShot)history.SelectedItems[0].Tag);
        }

        internal void RefreshItems()
        {
            if(targets==null)return;
            var list=Current;
            Favorite before=Selected;
            list.BeginUpdate();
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
            remove.Visible=list==favorites;pin.Visible=list==history;RefreshTargets();
        }

        private void RefreshTargets()
        {
            if(targets==null || status==null)return;
            var item=Selected;
            remove.Enabled=item!=null;pin.Enabled=item!=null;
            if(item!=null && shownTarget!=null && shownTarget.Same(item))return;
            shownTarget=item;
            currentOptions=null;
            while(targets.Controls.Count>0)targets.Controls[0].Dispose();
            status.Text=item==null?Words.Pick("拖入文件、文件夹或文字以收藏","Drop files, folders or text to save a favorite"):
                Words.Pick("打开方式 · 拖到下方应用，或直接拖到其他窗口","Open with · Drop on an app below, or drag to another window");
            if(item==null)return;
            Guard(delegate{
                currentOptions=ShellTargets.For(item,this);
                foreach(var option in currentOptions){
                    var action=option;
                    var button=Theme.Button(action.Label,()=>Guard(()=>OpenExisting(item,action)));
                    button.AllowDrop=true;
                    button.DragEnter+=delegate(object s,DragEventArgs e){e.Effect=dragging!=null && dragging.Same(item)?DragDropEffects.Copy:DragDropEffects.None;};
                    button.DragDrop+=delegate(object s,DragEventArgs e){
                        if(dragging!=null && dragging.Same(item))OpenAfterDrop(action);
                    };
                    targets.Controls.Add(button);
                }
            });
        }

        internal bool InDrag {get{return dragging!=null;}}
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
        protected override void Dispose(bool disposing){if(disposing)addMenu.Dispose();base.Dispose(disposing);}
    }
}

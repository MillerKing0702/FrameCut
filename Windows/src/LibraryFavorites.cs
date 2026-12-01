using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class LibraryFavorites : UserControl
    {
        private readonly ShotStorage storage;
        private readonly Action<int> transfer;
        private readonly Action changed;
        private readonly ShelfList list;
        private readonly Label empty,detail;
        private readonly FavoritePreview preview=new FavoritePreview();
        private readonly Button add,remove,more,makeGif;
        private readonly ContextMenuStrip addMenu=new ContextMenuStrip();
        internal int Total {get;private set;}
        internal LibraryFavorites(ShotStorage storage,Action<int> transfer,Action changed){
            this.storage=storage;this.transfer=transfer;this.changed=changed;
            BackColor=Glass.Sheet;
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=3,ColumnCount=1,BackColor=BackColor};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var bar=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,WrapContents=true,BackColor=BackColor};
            add=Glass.Button(Words.Pick("＋ 收藏","＋ Add"),delegate{},true);
            add.Click+=delegate{addMenu.Show(add,0,add.Height);};
            addMenu.Items.Add(Words.Pick("选择文件…","Choose files…"),null,delegate{
                using(var dialog=new OpenFileDialog{Multiselect=true})if(dialog.ShowDialog(this)==DialogResult.OK)
                    Edit(()=>Add(dialog.FileNames.Select(Favorite.FromPath).ToArray()));
            });
            addMenu.Items.Add(Words.Pick("选择文件夹…","Choose folder…"),null,delegate{
                using(var dialog=new FolderBrowserDialog())if(dialog.ShowDialog(this)==DialogResult.OK)
                    Edit(()=>Add(new[]{Favorite.FromPath(dialog.SelectedPath)}));
            });
            addMenu.Items.Add(Words.Pick("从剪贴板收藏","Add from clipboard"),null,delegate{Edit(()=>Add(storage.Favorites.ReadDrop(Clipboard.GetDataObject())));});
            remove=Glass.Button(Words.Pick("移除收藏","Remove"),RemoveSelected);
            more=Glass.Button(Words.Pick("打开方式…","Open with…"),Open);
            makeGif=Glass.Button(Words.Pick("导出 GIF…","Export GIF…"),delegate{var item=Selected;if(item!=null)try{UserFiles.StartExport(item.SelectionKey);}catch(Exception e){detail.Text=e.Message;}});
            bar.Controls.AddRange(new Control[]{add,more,makeGif,remove});
            list=new ShelfList{Dock=DockStyle.Fill,ShowItemToolTips=true};list.StyleCards();
            list.SelectedIndexChanged+=delegate{UpdateActions();};list.DoubleClick+=delegate{Open();};
            EnableDrop(list);
            list.ItemDrag+=delegate(object sender,ItemDragEventArgs e){
                var selected=((ListViewItem)e.Item).Tag as Favorite;if(selected==null)return;
                try{DataObject data;using(UserFiles.Enter())data=selected.DragData();list.DoDragDrop(data,DragDropEffects.Copy);}
                catch(Exception ex){detail.Text=ex.Message;}
            };
            list.AttachMenu(Words.Pick("打开所选项","Open selected item"),Open,Words.Pick("从收藏夹移除","Remove from favorites"),RemoveSelected);
            empty=Glass.Label(Words.Pick("还没有收藏","No favorites yet"),13);empty.AutoSize=false;empty.Dock=DockStyle.Fill;
            empty.TextAlign=ContentAlignment.MiddleCenter;empty.BackColor=list.BackColor;EnableDrop(empty);EnableDrop(add);
            var body=new Panel{Dock=DockStyle.Fill,BackColor=list.BackColor};
            body.Controls.Add(list);body.Controls.Add(empty);body.Controls.Add(preview);
            detail=Glass.Label("",9);detail.AutoEllipsis=true;detail.AutoSize=false;detail.Dock=DockStyle.Fill;detail.Height=30;
            layout.Controls.Add(bar,0,0);layout.Controls.Add(body,0,1);layout.Controls.Add(detail,0,2);Controls.Add(layout);
            Reload();
        }
        private Favorite Selected{get{return list.SelectedItems.Count==0?null:list.SelectedItems[0].Tag as Favorite;}}
        private void EnableDrop(Control surface){
            surface.AllowDrop=true;
            surface.DragEnter+=delegate(object sender,DragEventArgs e){
                e.Effect=FavoriteImages.CanAccept(e.Data)&&(e.AllowedEffect&DragDropEffects.Copy)!=0?DragDropEffects.Copy:DragDropEffects.None;
            };
            surface.DragDrop+=delegate(object sender,DragEventArgs e){Edit(()=>Add(storage.Favorites.ReadDrop(e.Data)));};
        }
        internal void AddAction(){addMenu.Show(add,0,add.Height);}
        private void Edit(Action operation){
            try{operation();Reload();changed();}catch(Exception e){detail.Text=e.Message;}
        }
        private void Add(Favorite[] items){
            if(items.Length==0)throw new InvalidOperationException(Words.Pick("剪贴板中没有文件、图片或文本。","No files, images or text on the clipboard."));
            storage.Favorites.Change(items,true);
        }
        private void Open(){var f=Selected;if(f==null)return;if(f.Kind==FavoriteKind.Text)FavoritePreview.Expand(this,f.Value);else transfer(f.SelectionKey);}
        private void RemoveSelected(){var f=Selected;if(f!=null)Edit(()=>storage.Favorites.Change(new[]{f},false));}
        internal void Reload(){
            var before=Selected;list.ResetPreviews();list.BeginUpdate();
            try{
                list.Items.Clear();
                foreach(var f in storage.Favorites.List()){
                    var row=new ListViewItem(new[]{f.Name,"",f.Kind==FavoriteKind.Text?"":f.Value}){Tag=f,ToolTipText=f.Kind==FavoriteKind.Text?f.Name:f.Value};
                    list.Items.Add(row);if(before!=null&&before.Same(f))row.Selected=true;
                }
                Total=list.Items.Count;
            }finally{list.EndUpdate();}
            empty.Visible=Total==0;list.Visible=Total>0;UpdateActions();
        }
        private void UpdateActions(){
            var item=Selected;more.Enabled=remove.Enabled=item!=null;
            makeGif.Visible=GifClipExport.Supported(item);
            preview.ShowItem(item);
            more.Text=item!=null&&item.Kind==FavoriteKind.Text?Words.Pick("查看全文","Full text"):Words.Pick("打开方式…","Open with…");
            if(detail!=null)detail.Text=item==null?Words.Pick("文件与文件夹按原路径收藏","Files and folders keep their original paths"):
                item.Kind==FavoriteKind.Text?Words.Pick("可选中并复制文本","Select text to copy"):item.Value;
        }
        protected override void Dispose(bool disposing){if(disposing)addMenu.Dispose();base.Dispose(disposing);}
    }
}

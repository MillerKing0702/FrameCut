using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    // Decode only FrameCut history previews, only while their rows are on screen, one at a time.
    internal sealed class ShelfList : ListView
    {
        private readonly ImageList icons=new ImageList {ImageSize=new Size(48,36),ColorDepth=ColorDepth.Depth32Bit};
        private readonly Dictionary<string,int> badges=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string,int> previews=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> failed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool loading,posted;
        internal ShelfList(){SmallImageList=icons;DoubleBuffered=true;}

        internal void StyleCards(){
            View=View.Details;BorderStyle=BorderStyle.None;HeaderStyle=ColumnHeaderStyle.None;
            FullRowSelect=true;MultiSelect=false;HideSelection=false;BackColor=Color.FromArgb(250,251,254);
            icons.ImageSize=new Size(48,54);
            Columns.Clear();Columns.Add("",160);
            Resize+=delegate{Columns[0].Width=Math.Max(40,ClientSize.Width-SystemInformation.VerticalScrollBarWidth-2);};
            OwnerDraw=true;
            DrawColumnHeader+=delegate(object sender,DrawListViewColumnHeaderEventArgs e){e.DrawDefault=true;};
            DrawSubItem+=DrawCard;
        }
        internal void AttachMenu(string openLabel,Action open,string removeLabel,Action remove){
            var menu=new ContextMenuStrip();menu.Items.Add(openLabel,null,delegate{open();});
            menu.Items.Add(new ToolStripSeparator());menu.Items.Add(removeLabel,null,delegate{remove();});
            menu.Opening+=delegate(object sender,System.ComponentModel.CancelEventArgs e){e.Cancel=SelectedItems.Count==0;};
            MouseDown+=delegate(object sender,MouseEventArgs e){
                if(e.Button!=MouseButtons.Right)return;
                var row=GetItemAt(e.X,e.Y);
                if(row==null)SelectedItems.Clear();
                else{row.Selected=true;row.Focused=true;}
            };
            ContextMenuStrip=menu;Disposed+=delegate{menu.Dispose();};
        }
        private void DrawCard(object sender,DrawListViewSubItemEventArgs e){
            if(e.ColumnIndex!=0)return;
            Graphics g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            Rectangle r=e.Bounds;using(var bg=new SolidBrush(BackColor))g.FillRectangle(bg,r);
            int gap=Glass.Px(this,7),iconSize=Math.Min(r.Height-2*gap,Glass.Px(this,35));
            if(e.Item.Selected)Glass.Surface(g,new RectangleF(r.X+2,r.Y+2,r.Width-5,r.Height-4),gap+2,
                Color.FromArgb(232,236,255),Color.FromArgb(222,234,251),Color.FromArgb(195,208,243));
            int x=r.Left+gap, y=r.Top+(r.Height-iconSize)/2;
            var f=e.Item.Tag as Favorite;
            if(e.Item.Tag is SavedShot && e.Item.ImageIndex>=0 && e.Item.ImageIndex<icons.Images.Count)
                icons.Draw(g,x,y,iconSize,iconSize,e.Item.ImageIndex);
            else{
                string kind=f==null?"PNG":f.Kind==FavoriteKind.Text?"Aa":f.Kind==FavoriteKind.Folder?"▱":Path.GetExtension(f.Value).TrimStart('.').ToUpperInvariant();
                if(kind.Length>4)kind=kind.Substring(0,4);
                Color tint=f!=null&&f.Kind==FavoriteKind.Folder?Color.FromArgb(204,229,250):kind=="PDF"?Color.FromArgb(255,222,216):
                    f!=null&&f.Kind==FavoriteKind.Text?Color.FromArgb(232,220,253):Color.FromArgb(219,233,242);
                Glass.Surface(g,new RectangleF(x,y,iconSize,iconSize),gap+1,ControlPaint.LightLight(tint),tint,Color.White);
                TextRenderer.DrawText(g,kind,Font,new Rectangle(x,y,iconSize,iconSize),Glass.Accent,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
            }
            int left=x+iconSize+gap*2;
            string detail=e.Item.SubItems.Count>2?e.Item.SubItems[2].Text:"";
            if(f!=null&&f.Kind==FavoriteKind.Text)detail=Words.Pick("文本","Text")+"  ·  "+f.Value.Length+Words.Pick(" 字符"," characters");
            if(e.Item.Tag is SavedShot)detail=Words.Pick("截图","Screenshot")+"  ·  PNG";
            var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine;
            int half=r.Height/2;
            TextRenderer.DrawText(g,e.Item.Text,Font,new Rectangle(left,r.Top+3,Math.Max(1,r.Right-left-gap),half),Glass.Ink,flags);
            using(var small=Theme.Font(8.5f))TextRenderer.DrawText(g,detail,small,new Rectangle(left,r.Top+half-1,
                Math.Max(1,r.Right-left-gap),half-3),Glass.Muted,flags);
            if(!e.Item.Selected)using(var line=new Pen(Color.FromArgb(230,235,243)))g.DrawLine(line,left,r.Bottom-1,r.Right-gap,r.Bottom-1);
        }
        internal int Badge(string type){
            int index;
            if(badges.TryGetValue(type,out index))return index;
            using(var bitmap=new Bitmap(48,36))
            using(var g=Graphics.FromImage(bitmap))
            using(var font=Theme.Font(8,FontStyle.Bold)){
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var bg=new SolidBrush(Theme.Green))g.FillRectangle(bg,3,3,42,30);
                TextRenderer.DrawText(g,type.Length>5?type.Substring(0,5):type,font,new Rectangle(3,3,42,30),
                    Color.White,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.NoPadding);
                index=icons.Images.Count;icons.Images.Add(new Bitmap(bitmap));
            }
            badges[type]=index;return index;
        }

        protected override void WndProc(ref Message m){
            base.WndProc(ref m);
            if(m.Msg==15 && IsHandleCreated && !loading && !posted && Visible && Items.Count>0){
                posted=true;BeginInvoke((Action)LoadVisible);
            }
        }

        private async void LoadVisible(){
            posted=false;
            if(loading||IsDisposed||!Visible||TopItem==null)return;
            int first=TopItem.Index, last=Math.Min(Items.Count,first+ClientSize.Height/Math.Max(1,TopItem.Bounds.Height)+2);
            for(int i=first;i<last;i++){
                var row=Items[i];var shot=row.Tag as SavedShot;
                if(shot==null || failed.Contains(shot.Path))continue;
                int index;
                if(previews.TryGetValue(shot.Path,out index)){
                    if(row.ImageIndex!=index)row.ImageIndex=index;
                    continue;
                }
                loading=true;
                try{
                    using(var thumb=await Task.Run(()=>ShotStorage.Thumbnail(shot.Path,new Size(48,36)))){
                        if(IsDisposed||row.ListView!=this)return;
                        if(previews.Count>=120){
                            // ImageList indices are shared by visible items. Clear rows before reclaiming them.
                            foreach(ListViewItem item in Items)item.ImageIndex=-1;
                            icons.Images.Clear();badges.Clear();previews.Clear();
                        }
                        using(var centered=new Bitmap(48,36)){
                            using(var g=Graphics.FromImage(centered))g.DrawImageUnscaled(thumb,(48-thumb.Width)/2,(36-thumb.Height)/2);
                            index=icons.Images.Count;icons.Images.Add(new Bitmap(centered));
                        }
                        previews[shot.Path]=index;row.ImageIndex=index;
                    }
                }catch(Exception){failed.Add(shot.Path);}
                finally{loading=false;if(!IsDisposed)Invalidate();}
                return;
            }
        }
        protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing)icons.Dispose();}
    }
}

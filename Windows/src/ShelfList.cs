using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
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

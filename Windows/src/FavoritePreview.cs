using System;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace FrameCutDesktop
{
    internal sealed class FavoritePreview : Panel
    {
        private readonly TextBox body;
        private Favorite current;
        internal static string WindowsLines(string text){return text.Replace("\r\n","\n").Replace('\r','\n').Replace("\n","\r\n");}
        private static TextBox Reader(){return new TextBox {Multiline=true,ReadOnly=true,WordWrap=true,
            ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,Font=Theme.Font(10),
            BackColor=Glass.Inspector,ForeColor=Glass.Ink,MaxLength=0,ShortcutsEnabled=true,
            AccessibleName=Words.Pick("收藏文本全文","Full saved text")};}
        private readonly Label title;
        private readonly PictureBox picture;
        private bool loading;

        internal FavoritePreview(){
            Dock=DockStyle.Bottom;Height=114;Padding=new Padding(10,4,8,6);BackColor=Glass.Inspector;
            title=Glass.Label(Words.Pick("全文","Full text"),9,true);title.Dock=DockStyle.Top;title.Height=24;title.AutoSize=false;
            body=Reader();
            picture=new PictureBox {Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=BackColor,Visible=false};
            Controls.Add(body);Controls.Add(picture);Controls.Add(title);Visible=false;
        }
        internal void ShowItem(Favorite f){
            if(current==null ? f==null : f!=null && current.Same(f))return;
            current=f;
            ClearPicture();body.Clear();
            bool isText=f!=null && f.Kind==FavoriteKind.Text;
            bool isImage=f!=null && f.IsImage;
            Visible=isText || isImage;
            body.Visible=isText;picture.Visible=isImage;
            if(isText){
                title.Text=Words.Pick("全文","Full text");
                body.Text=WindowsLines(f.Value);body.Select(0,0);body.ScrollToCaret();
            }else if(isImage) {
                title.Text=Words.Pick("图片预览","Image preview");
                LoadPicture();
            }
        }

        private void ClearPicture() {
            var old=picture.Image;picture.Image=null;if(old!=null)old.Dispose();
        }

        private async void LoadPicture() {
            if(loading)return;
            loading=true;
            try{
                while(!IsDisposed && current!=null && current.IsImage){
                    var item=current;Bitmap bitmap=null;
                    var size=new Size(Math.Max(400,picture.Width),Math.Max(160,picture.Height));
                    try{
                        bitmap=await Task.Run(()=>FavoriteImages.Preview(item.Value,size));
                        if(!IsDisposed && ReferenceEquals(item,current)){
                            picture.Image=bitmap;bitmap=null;
                            return;
                        }
                    }catch(Exception){
                        if(!IsDisposed && ReferenceEquals(item,current)){
                            title.Text=Words.Pick("无法预览此图片","Image preview unavailable");return;
                        }
                    }finally{if(bitmap!=null)bitmap.Dispose();}
                }
            }finally{loading=false;}
        }
        protected override void Dispose(bool disposing){
            if(disposing){current=null;ClearPicture();}
            base.Dispose(disposing);
        }
        internal static void Expand(IWin32Window owner,string text){
            using(var icon=FrameCutIcon.Load(32))
            using(var form=new GlassForm{Icon=icon,Text=Words.Pick("收藏文本","Saved text"),Size=new Size(580,420),MinimumSize=new Size(300,220),
                Padding=new Padding(16),StartPosition=FormStartPosition.CenterParent}){
                var box=Reader();box.Text=WindowsLines(text);box.Select(0,0);form.Controls.Add(box);
                form.Shown+=delegate{box.Focus();box.Select(0,0);box.ScrollToCaret();};form.ShowDialog(owner);
            }
        }
    }
}

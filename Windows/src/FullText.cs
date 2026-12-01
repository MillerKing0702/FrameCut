using System;
using System.Drawing;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class FullText : Panel
    {
        private readonly TextBox body;
        private Favorite current;
        internal static string WindowsLines(string text){return text.Replace("\r\n","\n").Replace('\r','\n').Replace("\n","\r\n");}
        private static TextBox Reader(){return new TextBox {Multiline=true,ReadOnly=true,WordWrap=true,
            ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,Font=Theme.Font(10),
            BackColor=Glass.Inspector,ForeColor=Glass.Ink,MaxLength=0,ShortcutsEnabled=true,
            AccessibleName=Words.Pick("收藏文本全文","Full saved text")};}
        internal FullText(){
            Dock=DockStyle.Bottom;Height=114;Padding=new Padding(10,4,8,6);BackColor=Glass.Inspector;
            var title=Glass.Label(Words.Pick("全文","Full text"),9,true);title.Dock=DockStyle.Top;title.Height=24;title.AutoSize=false;
            body=Reader();Controls.Add(body);Controls.Add(title);Visible=false;
        }
        internal void ShowItem(Favorite f){
            bool isText=f!=null&&f.Kind==FavoriteKind.Text;Visible=isText;
            if(!isText){current=null;body.Clear();return;}
            if(current==null||!current.Same(f)){
                current=f;body.Text=WindowsLines(f.Value);body.Select(0,0);body.ScrollToCaret();
            }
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

using System;
using System.Drawing;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class TextComposer : UserControl
    {
        private readonly TextBox input;
        private readonly Button save;

        internal TextComposer(Action<string> favorite,Action<string> copy,Action<string> share,
            Action<Control,string> drag)
        {
            Dock=DockStyle.Fill;BackColor=Glass.Sheet;
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(8)};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            input=new TextBox{Multiline=true,AcceptsReturn=true,WordWrap=true,ScrollBars=ScrollBars.Vertical,
                ForeColor=Color.Black,BackColor=Color.White,BorderStyle=BorderStyle.None,HideSelection=true,
                Dock=DockStyle.Fill,MaxLength=0,Font=Theme.Font(12),AccessibleName=Words.Pick("写文字","Write text")};
            var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,WrapContents=true};
            save=Glass.Button(Words.Pick("收藏","Favorite"),()=>favorite(input.Text),true);
            var duplicate=Glass.Button(Words.Pick("复制","Copy"),()=>copy(input.Text));
            var send=Glass.Button(Words.Pick("发送","Send"),()=>share(input.Text));
            var grip=Glass.Button(Words.Pick("拖出文字","Drag text"),delegate{});
            grip.Cursor=Cursors.SizeAll;
            Rectangle threshold=Rectangle.Empty;
            grip.MouseDown+=delegate(object sender,MouseEventArgs e){
                if(e.Button!=MouseButtons.Left)return;
                var size=SystemInformation.DragSize;
                threshold=new Rectangle(e.X-size.Width/2,e.Y-size.Height/2,size.Width,size.Height);
            };
            grip.MouseMove+=delegate(object sender,MouseEventArgs e){
                if(e.Button!=MouseButtons.Left||threshold.IsEmpty||threshold.Contains(e.Location))return;
                threshold=Rectangle.Empty;drag(grip,input.Text);
            };
            grip.MouseCaptureChanged+=delegate{threshold=Rectangle.Empty;};
            actions.Controls.AddRange(new Control[]{save,duplicate,send,grip});
            actions.Enabled=false;
            input.TextChanged+=delegate{actions.Enabled=!string.IsNullOrWhiteSpace(input.Text);};
            layout.Controls.Add(input,0,0);layout.Controls.Add(actions,0,1);Controls.Add(layout);
        }

        internal void FocusInput(){input.Focus();}
        internal Rectangle TextBounds {get{return input.RectangleToScreen(input.ClientRectangle);}}
        internal Bitmap TextMask(){
            if(input.Focused&&save.Enabled)save.Focus();
            var mask=new Bitmap(input.Width,input.Height,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            if(save.Enabled)input.DrawToBitmap(mask,new Rectangle(Point.Empty,input.Size));
            else using(var g=Graphics.FromImage(mask))g.Clear(Color.White);
            return mask;
        }
    }

    internal sealed class TextNoteWindow : Form
    {
        internal static string Caption {get{return Words.Pick("文字贴屏","Text note");}}
        private sealed class InkWindow : Form {
            internal readonly PinSurface Surface=new PinSurface();
            internal InkWindow(){FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;}
            protected override bool ShowWithoutActivation{get{return true;}}
            protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x80000|0x20|0x08000000|0x80;return p;}}
            protected override void Dispose(bool disposing){if(disposing)Surface.Dispose();base.Dispose(disposing);}
        }
        private InkWindow ink;
        internal readonly TextComposer Composer;
        private readonly DesktopShare share=new DesktopShare();
        internal bool Dragging{get;private set;}
        internal TextNoteWindow(Favorites favorites,Icon icon){
            Icon=icon;Text=Caption;TopMost=true;ShowInTaskbar=false;
            FormBorderStyle=FormBorderStyle.SizableToolWindow;StartPosition=FormStartPosition.Manual;MaximizeBox=false;MinimizeBox=false;
            AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new Size(410,208);MinimumSize=new Size(280,170);
            var status=Glass.Label("",9);status.Dock=DockStyle.Bottom;
            Action<Action> guard=action=>{try{action();}catch(Exception e){status.Text=e.Message;}};
            Composer=new TextComposer(
                value=>guard(delegate{favorites.Change(new[]{new Favorite(FavoriteKind.Text,value)},true);status.Text=Words.Pick("已收藏全文","Text saved to Favorites");}),
                value=>guard(delegate{Clipboard.SetText(value,TextDataFormat.UnicodeText);status.Text=Words.Pick("已复制全文","Text copied");}),
                value=>guard(()=>share.ShowText(this,value)),
                (source,value)=>guard(delegate{
                    Dragging=true;
                    try{source.DoDragDrop(new Favorite(FavoriteKind.Text,value).DragData(),DragDropEffects.Copy);}
                    finally{Dragging=false;}
                }));
            Controls.Add(Composer);Controls.Add(status);
        }
        protected override bool ShowWithoutActivation{get{return true;}}
        internal void CaptureMode(bool capture){
            if(capture){
                if(!Visible||ink!=null)return;
                Rectangle area=Composer.TextBounds;
                using(var mask=Composer.TextMask()){
                    ink=new InkWindow{Bounds=area};
                    try{ink.Surface.PresentText(ink.Handle,area,mask);ink.Show();Hide();}
                    catch{ink.Dispose();ink=null;throw;}
                }
            }else if(ink!=null){ink.Dispose();ink=null;Show();}
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key){
            if(key==Keys.Escape){Close();return true;}return base.ProcessCmdKey(ref msg,key);
        }
        protected override void Dispose(bool disposing){if(disposing){if(ink!=null)ink.Dispose();share.Dispose();}base.Dispose(disposing);}
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class DropStrip : GlassForm
    {
        private Rectangle area;
        internal DropStrip(Favorite item,List<OpenTarget> targets,Action<OpenTarget> open){
            StartPosition=FormStartPosition.Manual;FormBorderStyle=FormBorderStyle.None;TopMost=true;ShowInTaskbar=false;
            AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);Font=Theme.Font(10);
            BackColor=Glass.Canvas;Padding=new Padding(9);Text=Words.Pick("打开方式","Open with");
            var title=new Label{Dock=DockStyle.Top,Height=26,ForeColor=Glass.Ink,BackColor=Color.Transparent,AutoEllipsis=true,
                Text=Words.Pick("打开方式  ·  ","Open with  ·  ")+item.Name};
            var row=new FlowLayoutPanel{BackColor=Color.Transparent,Dock=DockStyle.Fill,AutoScroll=true,WrapContents=true};
            foreach(var target in targets){
                var action=target;var button=Glass.Button(action.Label,delegate{});
                button.AllowDrop=true;
                button.DragEnter+=delegate(object s,DragEventArgs e){
                    if((e.AllowedEffect&DragDropEffects.Copy)!=0){
                        e.Effect=DragDropEffects.Copy;((GlassButton)button).Primary=true;button.Invalidate();
                    }
                };
                button.DragLeave+=delegate{((GlassButton)button).Primary=false;button.Invalidate();};
                button.DragDrop+=delegate{open(action);};
                row.Controls.Add(button);
            }
            Controls.Add(row);Controls.Add(title);
            ClientSize=new Size(740,targets.Count>5?148:99);
        }
        protected override bool ShowWithoutActivation{get{return true;}}
        protected override CreateParams CreateParams{get{var cp=base.CreateParams;cp.ExStyle|=0x08000080;return cp;}}
        internal void Place(){
            var monitor=Screen.FromPoint(Cursor.Position).WorkingArea;
            if(monitor==area)return;area=monitor;
            Width=Math.Min(Width,area.Width);
            Location=new Point(area.Left+(area.Width-Width)/2,area.Bottom-Height-8);
        }
    }
}

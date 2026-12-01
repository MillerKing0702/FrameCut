using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    // Keep Windows' mixer and numeric fields. The destination of Add is explicitly selectable.
    internal sealed class CaptureColorDialog : ColorDialog
    {
        private const int gridId = 721, addId = 712, initializeGrid = 0x8000 + 185;
        private readonly Panel grid = new Panel();
        private readonly Button[] cells = new Button[16];
        internal readonly int[] Slots;
        internal bool HasSlotGrid { get { return cells[0] != null; } }
        internal int Occupied { get; private set; }
        private int selected;
        private bool explicitTarget;

        [StructLayout(LayoutKind.Sequential)] private struct Rect { internal int L,T,R,B; }
        [DllImport("user32.dll")] private static extern IntPtr GetDlgItem(IntPtr h,int id);
        [DllImport("user32.dll")] private static extern uint GetDlgItemInt(IntPtr h,int id,out bool valid,bool signed);
        [DllImport("user32.dll")] private static extern bool SetDlgItemInt(IntPtr h,int id,uint value,bool signed);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h,out Rect r);
        [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr h,ref Point p);
        [DllImport("user32.dll")] private static extern IntPtr SetParent(IntPtr child,IntPtr parent);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h,int command);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);

        internal CaptureColorDialog(Color current,int[] slots,int occupied)
        {
            FullOpen = true;
            AllowFullOpen = true;
            AnyColor = true;
            Color = current;
            Slots = (int[])slots.Clone();
            CustomColors = slots;
            Occupied = occupied;
            selected = NextFree(0);
        }

        private int NextFree(int start)
        {
            for (int n=0; n<16; n++) {
                int index=(start+n)%16;
                if ((Occupied & (1<<index))==0) return index;
            }
            return start;
        }

        protected override IntPtr HookProc(IntPtr dialog,int message,IntPtr wParam,IntPtr lParam)
        {
            const int wmInitDialog=0x110, wmCommand=0x111;
            if (message==wmInitDialog) Native.PostMessage(dialog,initializeGrid,IntPtr.Zero,IntPtr.Zero);
            if (message==initializeGrid) {
                AttachGrid(dialog);
                return new IntPtr(1);
            }
            if (message==wmCommand && (wParam.ToInt64() & 0xffff)==addId && cells[0]!=null) {
                bool rOk,gOk,bOk;
                uint r=GetDlgItemInt(dialog,706,out rOk,false);
                uint g=GetDlgItemInt(dialog,707,out gOk,false);
                uint b=GetDlgItemInt(dialog,708,out bOk,false);
                if (rOk && gOk && bOk && r<=255 && g<=255 && b<=255) {
                    Slots[selected]=(int)(r | g<<8 | b<<16);
                    Occupied |= 1<<selected;
                    int saved=selected;
                    if (!explicitTarget) selected=NextFree((selected+1)%16);
                    PaintCell(saved);
                    PaintCell(selected);
                }
                return new IntPtr(1);
            }
            return base.HookProc(dialog,message,wParam,lParam);
        }

        private void AttachGrid(IntPtr dialog)
        {
            IntPtr original=GetDlgItem(dialog,gridId);
            Rect area;
            if (original==IntPtr.Zero || !GetWindowRect(original,out area)) return;
            Point start=new Point(area.L,area.T);
            ScreenToClient(dialog,ref start);
            int width=area.R-area.L, height=area.B-area.T;
            grid.Size=new Size(width,height);
            grid.BackColor=SystemColors.Control;
            grid.Visible=true;
            SetParent(grid.Handle,dialog);
            SetWindowPos(grid.Handle,IntPtr.Zero,start.X,start.Y,width,height,0x50);
            ShowWindow(original,0);
            int gap=Math.Max(2,width/80);
            for (int i=0;i<cells.Length;i++) {
                int slot=i, col=i%8, row=i/8;
                int x=col*width/8, y=row*height/2;
                var cell=new Button { FlatStyle=FlatStyle.Flat, UseVisualStyleBackColor=false, Text="",
                    TabStop=true, TabIndex=i, AccessibleName=Words.Pick("自定义颜色 ", "Custom color ")+(i+1) };
                cell.SetBounds(x+1,y+1,(col+1)*width/8-x-gap,(row+1)*height/2-y-gap);
                cell.Click+=delegate { SelectCell(dialog,slot); };
                grid.Controls.Add(cell);
                cells[i]=cell;
                PaintCell(i);
            }
        }

        private void SelectCell(IntPtr dialog,int slot)
        {
            int previous=selected;
            selected=slot;
            explicitTarget=true;
            PaintCell(previous);
            PaintCell(slot);
            // An unused destination keeps the color already mixed on the right.
            if ((Occupied & (1<<slot))==0) return;
            int rgb=Slots[slot];
            SetDlgItemInt(dialog,706,(uint)(rgb & 255),false);
            SetDlgItemInt(dialog,707,(uint)((rgb>>8) & 255),false);
            SetDlgItemInt(dialog,708,(uint)((rgb>>16) & 255),false);
        }

        private void PaintCell(int index)
        {
            Button cell=cells[index];
            if (cell==null) return;
            cell.BackColor=ColorTranslator.FromWin32(Slots[index]);
            cell.FlatAppearance.BorderColor=index==selected ? SystemColors.Highlight : SystemColors.ControlDark;
            cell.FlatAppearance.BorderSize=index==selected ? 2 : 1;
            cell.FlatAppearance.MouseOverBackColor=cell.BackColor;
            cell.FlatAppearance.MouseDownBackColor=cell.BackColor;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) grid.Dispose();
            base.Dispose(disposing);
        }
    }
}

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class PaletteWindow : Form
    {
        private readonly ShotStorage storage;
        private readonly Button[] slots = new Button[16];
        private readonly TextBox hex = new TextBox();
        private readonly Panel sample = new Panel();
        private readonly Panel field = new Panel();
        private readonly TrackBar hue = new TrackBar();
        private readonly Label feedback = new Label();
        private int selected;
        private bool syncing;
        private double saturation, brightness;
        internal Color Chosen { get; private set; }

        internal PaletteWindow(ShotStorage storage, Color initial)
        {
            this.storage = storage;
            Text = Words.Pick("自定义颜色", "Custom color");
            Font = Theme.Font(10);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96,96);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            ClientSize = new Size(390, 420);
            field.SetBounds(16,14,358,124);
            field.Paint += PaintField;
            field.MouseDown += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) { field.Capture = true; Pick(e.Location); } };
            field.MouseMove += delegate(object sender, MouseEventArgs e) { if (field.Capture && e.Button == MouseButtons.Left) Pick(e.Location); };
            field.MouseUp += delegate { field.Capture = false; };
            hue.SetBounds(12,142,366,30);
            hue.Maximum = 359; hue.TickStyle = TickStyle.None;
            hue.AccessibleName = Words.Pick("色相", "Hue");
            hue.ValueChanged += delegate { if (!syncing) Choose(FromHsv(), false); };
            sample.SetBounds(18,185,64,26);
            hex.SetBounds(94,183,125,30);
            hex.AccessibleName = Words.Pick("十六进制颜色", "Hex color");
            hex.TextChanged += delegate {
                if (syncing) return;
                string code = hex.Text.Trim().TrimStart('#');
                int rgb = 0;
                bool valid = code.Length == 6 && int.TryParse(code, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb);
                if (valid) Choose(Color.FromArgb(unchecked((int)0xff000000) | rgb), true);
                hex.BackColor = valid ? SystemColors.Window : Color.MistyRose;
            };
            Controls.AddRange(new Control[] { field,hue,sample,hex });
            for (int i=0; i<slots.Length; i++) {
                int slot = i;
                var button = new Button { FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
                    AccessibleName = Words.Pick("色格 ", "Color slot ") + (i+1) };
                slots[i] = button;
                button.SetBounds(16 + i%8*45, 226 + i/8*32, 40,28);
                button.Click += delegate { selected = slot; Choose(ColorTranslator.FromWin32(storage.Palette[slot]),true); DrawSlots(); };
                Controls.Add(button);
            }
            var add = Theme.Button(Words.Pick("保存到所选色格", "Save to selected slot"), delegate {
                if (!Valid()) return;
                var colors = (int[])storage.Palette.Clone();
                colors[selected] = ColorTranslator.ToWin32(Chosen);
                try { storage.SavePalette(colors); DrawSlots(); feedback.Text = Words.Pick("已保存到色格 ", "Saved to slot ") + (selected+1); }
                catch (Exception e) { feedback.Text = e.Message; }
            });
            add.Location = new Point(15,294);
            var ok = Theme.Button(Words.Pick("使用此颜色", "Use color"), delegate { if (Valid()) DialogResult = DialogResult.OK; },true);
            ok.Location = new Point(222,294);
            feedback.SetBounds(17,354,356,57);
            feedback.Text = Words.Pick("选色格，调色后保存；也可直接使用当前颜色。", "Select a slot, adjust the color and save it, or use the current color directly.");
            Controls.AddRange(new Control[] { add,ok,feedback });
            AcceptButton = ok;
            DrawSlots();
            Choose(initial,true);
        }

        private bool Valid()
        {
            if (hex.BackColor != Color.MistyRose) return true;
            feedback.Text = Words.Pick("请输入六位十六进制颜色。", "Enter a six-digit hex color.");
            return false;
        }

        private void DrawSlots()
        {
            for (int i=0; i<slots.Length; i++) {
                slots[i].BackColor = ColorTranslator.FromWin32(storage.Palette[i]);
                slots[i].FlatAppearance.BorderSize = i == selected ? 3 : 1;
                slots[i].FlatAppearance.BorderColor = i == selected ? Color.DodgerBlue : Color.DimGray;
            }
        }

        private void Choose(Color color, bool updateHsv)
        {
            syncing = true;
            try {
                Chosen = color;
                if (updateHsv) {
                    int high = Math.Max(color.R, Math.Max(color.G,color.B));
                    int low = Math.Min(color.R, Math.Min(color.G,color.B));
                    if (high != low) hue.Value = Math.Min(359, (int)Math.Round(color.GetHue()));
                    brightness = high/255.0; saturation = high == 0 ? 0 : 1.0-low/(double)high;
                }
                string value = (color.ToArgb() & 0xffffff).ToString("X6");
                if (!string.Equals(hex.Text.TrimStart('#'),value,StringComparison.OrdinalIgnoreCase)) hex.Text = "#" + value;
                hex.BackColor = SystemColors.Window;
                sample.BackColor = color;
                field.Invalidate();
            } finally { syncing = false; }
        }

        private Color FromHsv()
        {
            Color pure = HueColor();
            Func<int,int> channel = c => (int)Math.Round(brightness * (255*(1-saturation) + saturation*c));
            return Color.FromArgb(channel(pure.R),channel(pure.G),channel(pure.B));
        }

        private Color HueColor()
        {
            double h = hue.Value/60.0;
            int ramp = (int)Math.Round(255 * (1-Math.Abs(h%2-1)));
            switch ((int)h) {
                case 0: return Color.FromArgb(255,ramp,0);
                case 1: return Color.FromArgb(ramp,255,0);
                case 2: return Color.FromArgb(0,255,ramp);
                case 3: return Color.FromArgb(0,ramp,255);
                case 4: return Color.FromArgb(ramp,0,255);
                default: return Color.FromArgb(255,0,ramp);
            }
        }

        private void Pick(Point p)
        {
            saturation = Theme.Clamp(p.X,0,field.Width-1)/(double)Math.Max(1,field.Width-1);
            brightness = 1-Theme.Clamp(p.Y,0,field.Height-1)/(double)Math.Max(1,field.Height-1);
            Choose(FromHsv(),false);
        }

        private void PaintField(object sender, PaintEventArgs e)
        {
            Rectangle area = field.ClientRectangle;
            if (area.IsEmpty) return;
            using (var x = new LinearGradientBrush(area,Color.White,HueColor(),0f))
            using (var y = new LinearGradientBrush(area,Color.FromArgb(0,Color.Black),Color.Black,90f)) {
                e.Graphics.FillRectangle(x,area); e.Graphics.FillRectangle(y,area);
            }
            int cx = (int)Math.Round(saturation*(area.Width-1)), cy = (int)Math.Round((1-brightness)*(area.Height-1));
            e.Graphics.DrawEllipse(Pens.White,cx-5,cy-5,10,10);
            e.Graphics.DrawEllipse(Pens.Black,cx-6,cy-6,12,12);
        }
    }
}

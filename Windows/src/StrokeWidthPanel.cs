using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class StrokeWidthPanel : UserControl
    {
        private readonly TrackBar slider;
        private readonly Label caption;
        private readonly Panel sample;
        private readonly Color color;
        private readonly bool mosaic;
        private readonly TextureBrush mosaicSample;
        internal int WidthInPixels { get { return slider.Value; } }

        internal StrokeWidthPanel(bool mosaic, Color color, int value, int dpi)
        {
            this.color = color;
            this.mosaic = mosaic;
            Func<int,int> dp = n => (int)Math.Round(n*dpi/96.0);
            Font = Theme.Font(10);
            AutoScaleMode = AutoScaleMode.None;
            Size = new Size(dp(332), Math.Max(dp(88), 112));
            BackColor = Theme.Paper;
            caption = new Label { Bounds = new Rectangle(dp(12), dp(12), dp(150), dp(24)), ForeColor = Theme.Ink };
            slider = new TrackBar { Minimum = mosaic ? 4 : 1, Maximum = mosaic ? 96 : 64, Value = value,
                TickStyle = TickStyle.None, SmallChange = 1, LargeChange = 4,
                AccessibleName = Words.Pick("笔迹宽度（像素）","Stroke width in pixels"),
                Bounds = new Rectangle(dp(7),dp(41),dp(150),dp(32)) };
            sample = new Panel { Bounds = new Rectangle(dp(162), 4, Width-dp(170), Height-8),
                BackColor = Color.FromArgb(226,232,228) };
            if (mosaic) {
                using (var pattern = new Bitmap(3,3)) {
                    for (int y=0;y<3;y++) for (int x=0;x<3;x++)
                        pattern.SetPixel(x,y,Color.FromArgb(85+((x+2*y)%3)*52,104+((x+y)%3)*38,115+(y%2)*62));
                    mosaicSample = new TextureBrush(pattern);
                }
            }
            sample.Paint += DrawSample;
            slider.ValueChanged += delegate { RefreshSample(); };
            Controls.AddRange(new Control[] {caption,slider,sample});
            RefreshSample();
        }

        private void RefreshSample()
        {
            caption.Text = (mosaic ? Words.Pick("马赛克","Mosaic") : Words.Pick("画笔","Brush")) +
                "  " + slider.Value + " px";
            if (mosaicSample != null) {
                int block = CaptureOverlay.MosaicBlockSize(slider.Value);
                mosaicSample.ResetTransform();
                mosaicSample.ScaleTransform(block,block);
            }
            sample.Invalidate();
        }

        private void DrawSample(object sender,PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            int radius = (slider.Value+1)/2;
            int y = sample.ClientSize.Height/2;
            using (var pen = mosaic ? new Pen(mosaicSample,slider.Value) : new Pen(color,slider.Value)) {
                pen.StartCap = pen.EndCap = LineCap.Round;
                e.Graphics.DrawLine(pen, radius+5, y, sample.ClientSize.Width-radius-5, y);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && mosaicSample != null) mosaicSample.Dispose();
            base.Dispose(disposing);
        }
    }
}

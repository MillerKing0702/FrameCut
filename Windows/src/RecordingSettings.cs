using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class RecordingSettings
    {
        internal const int MaximumMinutes = 10080;
        internal string VideoFolder, GifFolder;
        internal int VideoMinutes = 30, GifMinutes = 5;
        internal bool AutoFavorite=true;
        internal RecordingSettings(string pictures) {
            string videos=Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            if(string.IsNullOrEmpty(videos))videos=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Videos");
            VideoFolder=Path.Combine(videos,"FrameCut");
            GifFolder = Path.Combine(pictures, "GIF");
        }
        internal RecordingSettings Copy() { return (RecordingSettings)MemberwiseClone(); }
    }

    internal static class ShelfSizing
    {
        // Client-area dimensions in 96-DPI units, independent of the monitor used to edit settings.
        internal static readonly Size Min = new Size(420,360), Max = new Size(1200,1000), Default = new Size(604,536);
        internal static Size Clamp(Size size) {
            return new Size(Theme.Clamp(size.Width,Min.Width,Max.Width),Theme.Clamp(size.Height,Min.Height,Max.Height));
        }
        internal static void Apply(Form panel,Size logical,Rectangle work) {
            logical=Clamp(logical);
            int dpi=Native.DpiForWindow(panel.Handle);
            int frameW=panel.Width-panel.ClientSize.Width, frameH=panel.Height-panel.ClientSize.Height;
            var lower=new Size(Math.Min(work.Width,Min.Width*dpi/96+frameW),Math.Min(work.Height,Min.Height*dpi/96+frameH));
            var upper=new Size(Math.Min(work.Width,Max.Width*dpi/96+frameW),Math.Min(work.Height,Max.Height*dpi/96+frameH));
            panel.MinimumSize=Size.Empty;panel.MaximumSize=upper;panel.MinimumSize=lower;
            int w=Theme.Clamp(logical.Width*dpi/96+frameW,lower.Width,upper.Width);
            int h=Theme.Clamp(logical.Height*dpi/96+frameH,lower.Height,upper.Height);
            panel.Bounds=new Rectangle(Theme.Clamp(panel.Left,work.Left,work.Right-w),
                Theme.Clamp(panel.Top,work.Top,work.Bottom-h),w,h);
        }
    }
}

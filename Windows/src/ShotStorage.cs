using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class SavedShot
    {
        internal readonly string Path;
        internal readonly DateTime Created;
        internal SavedShot(string path, DateTime created) { Path = path; Created = created; }
    }

    internal sealed class ShotStorage
    {
        private static readonly Regex Name = new Regex(@"^FrameCut_(\d{17})_[a-f0-9]{32}\.png$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        private readonly string root;
        private readonly string pictures;
        private readonly string settingsFile;
        internal readonly string HistoryFolder;
        internal int Limit { get; private set; }
        internal ShortcutMap Shortcuts { get; private set; }

        internal ShotStorage(string root, string pictures)
        {
            this.root = root;
            this.pictures = pictures;
            HistoryFolder = Path.Combine(root, "History");
            settingsFile = Path.Combine(root, "settings.txt");
            Limit = 100;
            Shortcuts = new ShortcutMap();
            LoadSettings();
        }

        private void LoadSettings()
        {
            if (!File.Exists(settingsFile)) return;
            int oldKey = 0;
            int oldModifiers = 0;
            bool hasNewCapture = false;
            foreach (string line in File.ReadAllLines(settingsFile)) {
                string[] fields = line.Split(new[] { '=' }, 2);
                if (fields.Length != 2) continue;
                if (fields[0].StartsWith("shortcut.", StringComparison.Ordinal)) {
                    Command action;
                    if (Enum.TryParse(fields[0].Substring("shortcut.".Length), out action) && Enum.IsDefined(typeof(Command), action)) {
                        Shortcut shortcut = Shortcut.Parse(fields[1]);
                        if (shortcut != null) {
                            Shortcuts[action] = shortcut;
                            if (action == Command.Capture) hasNewCapture = true;
                        }
                    }
                    continue;
                }
                int value;
                if (!Int32.TryParse(fields[1], out value)) continue;
                if (fields[0] == "limit") Limit = Theme.Clamp(value, 1, 1000);
                if (fields[0] == "key") oldKey = value;
                if (fields[0] == "modifiers") oldModifiers = value;
            }
            if (!hasNewCapture && oldKey > 0 && oldKey < 256) {
                var keys = new List<Keys> { (Keys)oldKey };
                if ((oldModifiers & 1) != 0) keys.Add(Keys.Menu);
                if ((oldModifiers & 2) != 0) keys.Add(Keys.ControlKey);
                if ((oldModifiers & 4) != 0) keys.Add(Keys.ShiftKey);
                Shortcuts[Command.Capture] = new Shortcut(keys.ToArray());
            }
        }

        internal void SaveSettings(ShortcutMap shortcuts, int limit)
        {
            Directory.CreateDirectory(root);
            string temp = settingsFile + ".tmp";
            var settings = new List<string> { "limit=" + limit };
            settings.AddRange(ShortcutMap.Entries.Select(entry => "shortcut." + entry.Action + "=" + shortcuts[entry.Action].Code));
            File.WriteAllLines(temp, settings, Encoding.UTF8);
            if (File.Exists(settingsFile)) File.Replace(temp, settingsFile, null);
            else File.Move(temp, settingsFile);
            Shortcuts = shortcuts.Copy();
            Limit = limit;
            Trim();
        }

        internal SavedShot[] List()
        {
            if (!Directory.Exists(HistoryFolder)) return new SavedShot[0];
            return Directory.EnumerateFiles(HistoryFolder, "FrameCut_*.png")
                .Select(path => {
                    Match match = Name.Match(Path.GetFileName(path));
                    DateTime time;
                    if (!match.Success || !DateTime.TryParseExact(match.Groups[1].Value, "yyyyMMddHHmmssfff",
                            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time))
                        return null;
                    return new SavedShot(path, time.ToLocalTime());
                })
                .Where(shot => shot != null).OrderByDescending(shot => shot.Path, StringComparer.Ordinal).ToArray();
        }

        internal SavedShot Save(Bitmap image)
        {
            Directory.CreateDirectory(HistoryFolder);
            DateTime now = DateTime.UtcNow;
            string name = "FrameCut_" + now.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture)
                + "_" + Guid.NewGuid().ToString("N") + ".png";
            string path = Path.Combine(HistoryFolder, name);
            string temp = path + ".tmp";
            try {
                image.Save(temp, ImageFormat.Png);
                File.Move(temp, path);
            } finally {
                if (File.Exists(temp)) File.Delete(temp);
            }
            Trim(path);
            return new SavedShot(path, now.ToLocalTime());
        }

        private void Trim(string retain = null)
        {
            int kept = retain == null ? 0 : 1;
            foreach (SavedShot shot in List()) {
                if (StringComparer.Ordinal.Equals(shot.Path, retain)) continue;
                if (++kept <= Limit) continue;
                try { File.Delete(shot.Path); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        internal string Export(SavedShot shot)
        {
            Directory.CreateDirectory(pictures);
            string original = Path.GetFileName(shot.Path);
            string target = Path.Combine(pictures, original);
            if (File.Exists(target)) target = Path.Combine(pictures, Path.GetFileNameWithoutExtension(original)
                + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".png");
            File.Copy(shot.Path, target);
            return target;
        }

        internal static Bitmap Read(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (Image image = Image.FromStream(stream)) {
                var copy = new Bitmap(image.Width, image.Height, PixelFormat.Format24bppRgb);
                using (var graphics = Graphics.FromImage(copy)) {
                    graphics.Clear(Color.Black);
                    graphics.DrawImage(image, new Rectangle(Point.Empty, copy.Size));
                }
                return copy;
            }
        }

        internal static Bitmap Thumbnail(string path, Size size)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (Image image = Image.FromStream(stream)) {
                Rectangle target = Theme.Fit(image.Size, new Rectangle(Point.Empty, size));
                var thumb = new Bitmap(target.Width, target.Height, PixelFormat.Format24bppRgb);
                using (var graphics = Graphics.FromImage(thumb)) {
                    graphics.Clear(Color.Gainsboro);
                    graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    graphics.DrawImage(image, new Rectangle(Point.Empty, thumb.Size));
                }
                return thumb;
            }
        }

        internal static void CopyBitmap(Bitmap image)
        {
            using (var png = new MemoryStream()) {
                image.Save(png, ImageFormat.Png);
                png.Position = 0;
                var data = new DataObject();
                data.SetData(DataFormats.Bitmap, true, image);
                data.SetData("PNG", false, png);
                Clipboard.SetDataObject(data, true, 6, 40);
            }
        }

        internal static void CopyFiles(IEnumerable<SavedShot> shots)
        {
            var paths = new StringCollection();
            paths.AddRange(shots.Select(shot => shot.Path).Where(File.Exists).ToArray());
            if (paths.Count == 0) throw new IOException("所选截图已被清理。");
            Clipboard.SetFileDropList(paths);
        }
    }
}

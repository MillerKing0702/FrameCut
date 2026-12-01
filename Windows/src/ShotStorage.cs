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
        internal string Pictures { get; private set; }
        internal string DefaultPictures { get; private set; }
        internal string Language { get; private set; }
        internal bool DetectWindows { get; private set; }
        internal bool SmoothCircles { get; private set; }
        internal int PaletteMask { get; private set; }
        internal int BrushWidth { get; private set; }
        internal int MosaicWidth { get; private set; }
        internal int[] Palette { get; private set; }
        private readonly string settingsFile;
        internal readonly string HistoryFolder;
        internal readonly Favorites Favorites;
        internal RecordingSettings Recording {get;private set;}
        internal Size ShelfSize {get;private set;}
        internal bool ShelfEnabled {get;private set;}
        internal bool ShelfTuck {get;private set;}
        internal bool ShelfTargets {get;private set;}
        internal bool ShowBubble { get; private set; }
        internal string DataFolder { get { return root; } }
        internal int Limit { get; private set; }
        internal ShortcutMap Shortcuts { get; private set; }

        internal ShotStorage(string root, string pictures)
        {
            this.root = root;
            Favorites = new Favorites(root);
            Recording=new RecordingSettings(pictures);ShelfSize=ShelfSizing.Default;
            ShelfEnabled=ShelfTuck=ShelfTargets=ShowBubble=true;
            DefaultPictures = Pictures = pictures;
            Language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? "zh" : "en";
            DetectWindows = true;
            BrushWidth = 3;
            MosaicWidth = 36;
            Palette = Enumerable.Repeat(0xffffff, 16).ToArray();
            HistoryFolder = Path.Combine(root, "History");
            settingsFile = Path.Combine(root, "settings.txt");
            Limit = 100;
            Shortcuts = new ShortcutMap();
            LoadSettings();
        }

        private void LoadSettings()
        {
            using (UserFiles.Enter()) {
                if (!File.Exists(settingsFile)) return;
                int oldKey = 0;
                int savedMask = -1;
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
                    switch (fields[0]) {
                        case "videoFolder": if(Path.IsPathRooted(fields[1]))Recording.VideoFolder=fields[1];continue;
                        case "gifFolder": if(Path.IsPathRooted(fields[1]))Recording.GifFolder=fields[1];continue;
                        case "pictures":
                            if (Path.IsPathRooted(fields[1])) Pictures = fields[1];
                            continue;
                        case "language":
                            if (fields[1] == "en" || fields[1] == "zh") Language = fields[1];
                            continue;
                        case "shelfEnabled": ShelfEnabled=fields[1]=="1";continue;
                        case "shelfTuck": ShelfTuck=fields[1]=="1";continue;
                        case "shelfTargets": ShelfTargets=fields[1]=="1";continue;
                        case "mediaFavorite": Recording.AutoFavorite=fields[1]=="1";continue;
                        case "bubble": ShowBubble = fields[1]=="1"; continue;
                        case "smart": DetectWindows = fields[1] == "1"; continue;
                        case "circles": SmoothCircles = fields[1] == "1"; continue;
                        case "palette":
                            string[] colors = fields[1].Split(',');
                            if (colors.Length == 16) for (int i = 0; i < 16; ++i) {
                                int rgb;
                                if (colors[i].Length == 6 && int.TryParse(colors[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb))
                                    Palette[i] = rgb;
                            }
                            continue;
                    }
                    int value;
                    if (!Int32.TryParse(fields[1], out value)) continue;
                    if(fields[0]=="videoMinutes")Recording.VideoMinutes=Theme.Clamp(value,0,RecordingSettings.MaximumMinutes);
                    if(fields[0]=="gifMinutes")Recording.GifMinutes=Theme.Clamp(value,0,RecordingSettings.MaximumMinutes);
                    if(fields[0]=="shelfWidth")ShelfSize=ShelfSizing.Clamp(new Size(value,ShelfSize.Height));
                    if(fields[0]=="shelfHeight")ShelfSize=ShelfSizing.Clamp(new Size(ShelfSize.Width,value));
                    if (fields[0] == "paletteMask" && value >= 0 && value <= 65535) savedMask = value;
                    if (fields[0] == "brushWidth") BrushWidth = Theme.Clamp(value,1,64);
                    if (fields[0] == "mosaicWidth") MosaicWidth = Theme.Clamp(value,4,96);
                    if (fields[0] == "limit") Limit = Theme.Clamp(value, 1, 1000);
                    if (fields[0] == "key") oldKey = value;
                    if (fields[0] == "modifiers") oldModifiers = value;
                }
                for (int i = 0; i < Palette.Length; i++)
                    if (Palette[i] != 0xffffff) PaletteMask |= 1 << i;
                if (savedMask >= 0) PaletteMask = savedMask;
                if (!hasNewCapture && oldKey > 0 && oldKey < 256) {
                    var keys = new List<Keys> { (Keys)oldKey };
                    if ((oldModifiers & 1) != 0) keys.Add(Keys.Menu);
                    if ((oldModifiers & 2) != 0) keys.Add(Keys.ControlKey);
                    if ((oldModifiers & 4) != 0) keys.Add(Keys.ShiftKey);
                    Shortcuts[Command.Capture] = new Shortcut(keys.ToArray());
                }
            }
        }

        internal void SavePalette(int[] palette, int? occupied = null)
        {
            SaveSettings(Shortcuts, Limit, Pictures, Language, DetectWindows, SmoothCircles, palette, occupied ?? PaletteMask);
        }

        internal void SaveWidths(int brush, int mosaic)
        {
            SaveSettings(Shortcuts, Limit, Pictures, Language, DetectWindows, SmoothCircles, Palette, PaletteMask, brush, mosaic);
        }

        internal void SaveSettings(ShortcutMap shortcuts, int limit, string folder, string language, bool smart, bool circles, int[] palette, int? occupied = null, int? brush = null, int? mosaic = null, bool? bubble = null, RecordingSettings recording = null, Size? shelfSize = null,bool? shelfEnabled=null,bool? shelfTuck=null,bool? shelfTargets=null)
        {
            using (UserFiles.Enter()) {
                Directory.CreateDirectory(root);
                string temp = settingsFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
                var media=recording??Recording;
                Size shelf=ShelfSizing.Clamp(shelfSize??ShelfSize);
                var settings = new List<string> { "limit=" + limit, "pictures=" + folder, "language=" + language,
                    "shelfEnabled="+((shelfEnabled??ShelfEnabled)?"1":"0"),"shelfTuck="+((shelfTuck??ShelfTuck)?"1":"0"),
                    "shelfTargets="+((shelfTargets??ShelfTargets)?"1":"0"),"mediaFavorite="+(media.AutoFavorite?"1":"0"),
                    "videoFolder="+media.VideoFolder,"gifFolder="+media.GifFolder,"videoMinutes="+media.VideoMinutes,
                    "gifMinutes="+media.GifMinutes,"shelfWidth="+shelf.Width,"shelfHeight="+shelf.Height,
                    "bubble=" + ((bubble ?? ShowBubble) ? "1" : "0"), "smart=" + (smart ? "1" : "0"), "circles=" + (circles ? "1" : "0"),
                    "paletteMask=" + (occupied ?? PaletteMask), "brushWidth=" + (brush ?? BrushWidth),
                    "mosaicWidth=" + (mosaic ?? MosaicWidth), "palette=" + string.Join(",", palette.Select(c => (c & 0xffffff).ToString("X6"))) };
                settings.AddRange(ShortcutMap.Entries.Select(entry => "shortcut." + entry.Action + "=" + shortcuts[entry.Action].Code));
                try {
                    File.WriteAllLines(temp, settings, Encoding.UTF8);
                    if (File.Exists(settingsFile)) File.Replace(temp, settingsFile, null);
                    else File.Move(temp, settingsFile);
                } finally { if (File.Exists(temp)) File.Delete(temp); }
                ShelfEnabled=shelfEnabled??ShelfEnabled;ShelfTuck=shelfTuck??ShelfTuck;ShelfTargets=shelfTargets??ShelfTargets;
                Recording=media.Copy();ShelfSize=shelf;
                Shortcuts = shortcuts.Copy();
                ShowBubble = bubble ?? ShowBubble;
                Pictures = folder;
                Language = language;
                DetectWindows = smart;
                SmoothCircles = circles;
                Palette = (int[])palette.Clone();
                PaletteMask = occupied ?? PaletteMask;
                BrushWidth = brush ?? BrushWidth;
                MosaicWidth = mosaic ?? MosaicWidth;
                bool changedLimit = Limit != limit;
                Limit = limit;
                if (changedLimit) Trim();
            }
        }

        internal SavedShot[] List()
        {
            using (UserFiles.Enter()) {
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
        }

        internal SavedShot Save(Bitmap image)
        {
            using (UserFiles.Enter()) {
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
        }

        private void Trim(string retain = null)
        {
            using (Favorites.Lock()) {
                var protectedPaths = new HashSet<string>(Favorites.List().Where(f=>f.Kind==FavoriteKind.File)
                    .Select(f=>f.Value),StringComparer.OrdinalIgnoreCase);
                int kept = retain == null ? 0 : 1;
                foreach (SavedShot shot in List()) {
                    if (StringComparer.OrdinalIgnoreCase.Equals(shot.Path,retain) || protectedPaths.Contains(shot.Path)) continue;
                    if (++kept <= Limit) continue;
                    try { File.Delete(shot.Path); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        internal string Export(SavedShot shot)
        {
            using (UserFiles.Enter()) {
                Directory.CreateDirectory(Pictures);
                string original = Path.GetFileName(shot.Path);
                string target = Path.Combine(Pictures, original);
                if (File.Exists(target)) target = Path.Combine(Pictures, Path.GetFileNameWithoutExtension(original)
                    + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".png");
                File.Copy(shot.Path, target);
                return target;
            }
        }

        internal static Bitmap Read(string path)
        {
            using (UserFiles.Enter()) {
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
        }

        internal static Bitmap Thumbnail(string path, Size size)
        {
            using (UserFiles.Enter()) {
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
            if (paths.Count == 0) throw new IOException(Words.Pick("所选截图已被清理。", "The selected screenshots are no longer available."));
            Clipboard.SetFileDropList(paths);
        }
    }
}

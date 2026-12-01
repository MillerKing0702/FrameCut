using System;
using System.Drawing;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal sealed class SettingsWindow : Form
    {
        private readonly ShortcutWindow keyboard;
        private readonly ListView rows;
        private readonly Label status;
        private readonly Button recordButton;
        private ShortcutMap bindings;
        private bool recording;

        internal delegate string ApplyPreferences(ShortcutMap map,int limit,string folder,string language,bool smart,bool circles,bool bubble,
            RecordingSettings recording,Size shelf,bool shelfEnabled,bool shelfTuck,bool shelfTargets);
        internal SettingsWindow(ShotStorage storage, ApplyPreferences apply, Icon icon, ShortcutWindow keyboard)
        {
            this.keyboard = keyboard;
            bindings = storage.Shortcuts.Copy();
            Text = Words.Pick("一帧截图 · 设置", "FrameCut · Settings");
            Icon = icon;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = Theme.Font(10);
            ClientSize = new Size(640, 555);
            MinimumSize = new Size(580, 490);
            Padding = new Padding(16);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Paper;
            MinimizeBox = false;
            ShowInTaskbar = false;

            var tabs = new TabControl { Dock = DockStyle.Fill };
            var general = new TabPage(Words.Pick("常规", "General")) { AutoScroll = true, Padding = new Padding(12) };
            var shortcuts = new TabPage(Words.Pick("快捷键", "Shortcuts")) { Padding = new Padding(4) };
            tabs.TabPages.Add(general);
            tabs.TabPages.Add(shortcuts);
            var options = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown,
                WrapContents = false, AutoSize = true, Padding = new Padding(4) };
            general.Controls.Add(options);
            var mediaTab = new TabPage(Words.Pick("录制","Recording")) {AutoScroll=true,Padding=new Padding(12)};
            tabs.TabPages.Insert(1,mediaTab);
            var mediaOptions=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false};
            mediaTab.Controls.Add(mediaOptions);
            var media=storage.Recording.Copy();
            var autoFavorite=new CheckBox{AutoSize=true,Checked=media.AutoFavorite,Text=Words.Pick("完成后自动加入收藏夹","Add completed recordings to Favorites")};mediaOptions.Controls.Add(autoFavorite);
            var videoPath=FolderRow(mediaOptions,Words.Pick("视频保存目录","Video folder"),media.VideoFolder);
            var gifPath=FolderRow(mediaOptions,Words.Pick("GIF 保存目录","GIF folder"),media.GifFolder);
            var videoLimit=NumberRow(mediaOptions,Words.Pick("录屏上限（分钟）","Video limit (minutes)"),0,RecordingSettings.MaximumMinutes,media.VideoMinutes);
            var gifLimit=NumberRow(mediaOptions,Words.Pick("GIF 上限（分钟）","GIF limit (minutes)"),0,RecordingSettings.MaximumMinutes,media.GifMinutes);
            AddLabel(mediaOptions,Words.Pick("0 表示不限时。录制文件按选区原始像素保存。","0 means no time limit. Files keep the selection size."));

            var folder = new TextBox { ReadOnly = true, Width = 330, Text = storage.Pictures };
            AddLabel(options, Words.Pick("截图保存位置", "Save screenshots to"));
            var pathRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true };
            pathRow.Controls.Add(folder);
            pathRow.Controls.Add(Theme.Button(Words.Pick("浏览…", "Browse…"), delegate {
                using (var choose = new FolderBrowserDialog { SelectedPath = folder.Text }) {
                    if (choose.ShowDialog(this) == DialogResult.OK) folder.Text = choose.SelectedPath;
                }
            }));
            pathRow.Controls.Add(Theme.Button(Words.Pick("默认目录", "Default folder"), () => folder.Text = storage.DefaultPictures));
            options.Controls.Add(pathRow);
            var language = List(options, Words.Pick("界面语言（重启生效）", "Language (after restart)"), new[] { "简体中文", "English" }, storage.Language == "en" ? 1 : 0);
            StartupMode initialMode = StartupMode.Off;
            string startupError = null;
            try { initialMode = Startup.Current(); }
            catch (Exception e) { startupError = e.Message; }
            var startup = List(options, Words.Pick("登录 Windows 后启动", "Start at Windows sign-in"), new[] { Words.Pick("关闭", "Off"), Words.Pick("启动到托盘", "Start in the notification area"), Words.Pick("以管理员身份启动到托盘", "Start in the notification area as administrator") }, (int)initialMode);
            startup.Enabled = startupError == null;
            AddLabel(options, startupError ?? Words.Pick("管理员模式首次启用时授权一次，自动安装到 Program Files，以后登录直接进托盘。", "Approve once to install in Program Files and start in the tray at sign-in."));
            var shelfTab=new TabPage(Words.Pick("中转站","Shelf")){AutoScroll=true,Padding=new Padding(12)};
            tabs.TabPages.Insert(2,shelfTab);
            var shelfOptions=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false};
            shelfTab.Controls.Add(shelfOptions);
            var master=new CheckBox{AutoSize=true,Checked=storage.ShelfEnabled,Text=Words.Pick("启用中转站","Enable transfer shelf")};shelfOptions.Controls.Add(master);
            var features=new FlowLayoutPanel{AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false};shelfOptions.Controls.Add(features);
            features.Enabled=master.Checked;master.CheckedChanged+=delegate{features.Enabled=master.Checked;};
            var tuck=new CheckBox{AutoSize=true,Checked=storage.ShelfTuck,Text=Words.Pick("空闲时收起侧边按钮","Tuck edge button when idle")};
            var targets=new CheckBox{AutoSize=true,Checked=storage.ShelfTargets,Text=Words.Pick("显示打开方式栏（含拖出时的屏幕底栏）","Show Open with targets, including the drag strip")};
            var bubble = new CheckBox {AutoSize=true,Checked=storage.ShowBubble,Text=Words.Pick("显示中转站悬浮按钮","Show floating shelf button")};
            features.Controls.Add(bubble);features.Controls.Add(tuck);features.Controls.Add(targets);
            tuck.Enabled=bubble.Checked;bubble.CheckedChanged+=delegate{tuck.Enabled=bubble.Checked;};
            var shelfWidth=NumberRow(features,Words.Pick("中转站宽度（420–1200）","Shelf width (420–1200)"),ShelfSizing.Min.Width,ShelfSizing.Max.Width,storage.ShelfSize.Width);
            var shelfHeight=NumberRow(features,Words.Pick("中转站高度（360–1000）","Shelf height (360–1000)"),ShelfSizing.Min.Height,ShelfSizing.Max.Height,storage.ShelfSize.Height);
            AddLabel(features,Words.Pick("宽高使用逻辑像素，实际窗口会适应显示缩放和屏幕工作区。","Dimensions use logical pixels and fit the monitor's scaling and work area."));
            features.Controls.Add(Theme.Button(Words.Pick("恢复默认大小","Reset shelf size"),delegate{
                shelfWidth.Value=ShelfSizing.Default.Width;shelfHeight.Value=ShelfSizing.Default.Height;
            }));
            AddLabel(features,Words.Pick("空闲时收在屏幕侧边，点开可收藏或拖出文件。","Docks at the edge when idle. Click to save or drag items."));
            var smart = new CheckBox { AutoSize = true, Text = Words.Pick("悬停识别窗口和内容区", "Highlight windows and content areas on hover"), Checked = storage.DetectWindows };
            options.Controls.Add(smart);
            AddLabel(options, Words.Pick("按截图键后，单击高亮区域或拖动自由框选。", "After starting a capture, click a highlighted area or drag a custom rectangle."));
            var circles = new CheckBox { AutoSize = true, Text = Words.Pick("画圈停顿后规整为椭圆", "Smooth hand-drawn loops into ellipses"), Checked = storage.SmoothCircles };
            options.Controls.Add(circles);
            AddLabel(options, Words.Pick("画笔收尾时按住约三分之一秒，松开后可撤销。", "Pause for a third of a second before releasing the brush. Undo restores the previous canvas."));

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int i = 0; i < 4; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label { Text = Words.Pick("快捷键", "Shortcuts"), Font = Theme.Font(15, FontStyle.Bold), ForeColor = Theme.Ink,
                AutoSize = true, Margin = new Padding(4, 1, 4, 9) }, 0, 0);

            rows = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false,
                HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, Margin = new Padding(4) };
            rows.Columns.Add(Words.Pick("操作", "Action"));
            rows.Columns.Add(Words.Pick("作用范围", "Context"));
            rows.Columns.Add(Words.Pick("组合键", "Key combination"));
            rows.Resize += delegate { ResizeColumns(); };
            foreach (ShortcutMap.Entry entry in ShortcutMap.Entries) {
                rows.Items.Add(new ListViewItem(new[] { entry.Label, Words.Shortcut(entry.Group), bindings[entry.Action].ToString() }) { Tag = entry });
            }
            rows.SelectedIndexChanged += delegate { if (recording) EndRecording(); };
            layout.Controls.Add(rows, 0, 1);

            var controls = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoSize = true };
            recordButton = Theme.Button(Words.Pick("录制快捷键", "Record shortcut"), ToggleRecording);
            controls.Controls.Add(recordButton);
            controls.Controls.Add(Theme.Button(Words.Pick("清空这项", "Clear"), () => EditSelection(new Shortcut())));
            controls.Controls.Add(Theme.Button(Words.Pick("恢复默认", "Restore defaults"), () => {
                EndRecording();
                bindings = new ShortcutMap();
                foreach (ListViewItem item in rows.Items) RefreshRow(item);
                WriteStatus(Words.Pick("已恢复默认快捷键。点击「应用」保存。", "Default shortcuts restored. Click Apply to save."));
            }));
            layout.Controls.Add(controls, 0, 2);

            status = new Label { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(4, 8, 4, 8) };
            layout.Controls.Add(status, 0, 3);
            WriteStatus(Words.Pick("选一项再录制。按住一个键或多个键，全部松开后完成。", "Select an action and click Record. Hold your keys, then release them together."));
            var cap = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
            cap.Controls.Add(new Label { Text = Words.Pick("历史保存上限", "History limit"), AutoSize = true, Margin = new Padding(6, 10, 13, 6) });
            var maximum = new NumericUpDown { Minimum = 1, Maximum = 1000, Value = storage.Limit, Width = 92, Margin = new Padding(4, 7, 4, 7) };
            cap.Controls.Add(maximum);
            options.Controls.Add(cap);

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false,
                FlowDirection = FlowDirection.RightToLeft };
            var save = Theme.Button(Words.Pick("应用", "Apply"), () => {
                EndRecording();
                string problem = bindings.FindConflict();
                if (problem == null && String.Equals(folder.Text.TrimEnd('\\'), storage.HistoryFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    problem = Words.Pick("请选择应用历史以外的目录。", "Choose a folder outside the app history.");
                if (problem == null) try {
                    if (startup.Enabled && startup.SelectedIndex != (int)initialMode) Startup.Set((StartupMode)startup.SelectedIndex);
                    media.AutoFavorite=autoFavorite.Checked;
                    media.VideoFolder=videoPath.Text;media.GifFolder=gifPath.Text;
                    media.VideoMinutes=(int)videoLimit.Value;media.GifMinutes=(int)gifLimit.Value;
                    problem = apply(bindings, (int)maximum.Value, folder.Text, language.SelectedIndex == 1 ? "en" : "zh",
                        smart.Checked, circles.Checked, bubble.Checked, media, new Size((int)shelfWidth.Value,(int)shelfHeight.Value),master.Checked,tuck.Checked,targets.Checked);
                } catch (Exception e) { problem = e.Message; }
                if (problem != null) { MessageBox.Show(this, problem, "FrameCut"); return; }
                DialogResult = DialogResult.OK;
                Close();
            }, true);
            var cancel = Theme.Button(Words.Pick("取消", "Cancel"), Close);
            cancel.DialogResult = DialogResult.Cancel;
            actions.Controls.Add(save);
            actions.Controls.Add(cancel);
            actions.Dock = DockStyle.Bottom;
            CancelButton = cancel;
            shortcuts.Controls.Add(layout);
            Controls.Add(tabs);
            Controls.Add(actions);
            Shown += delegate { if (rows.Items.Count > 0) rows.Items[0].Selected = true; ResizeColumns(); };
        }

        private TextBox FolderRow(FlowLayoutPanel host,string label,string value){
            AddLabel(host,label);var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
            var box=new TextBox{ReadOnly=true,Text=value,Width=320};
            row.Controls.Add(box);row.Controls.Add(Theme.Button(Words.Pick("浏览…","Browse…"),delegate{
                using(var chooser=new FolderBrowserDialog{SelectedPath=box.Text})if(chooser.ShowDialog(this)==DialogResult.OK)box.Text=chooser.SelectedPath;
            }));host.Controls.Add(row);return box;
        }
        private static NumericUpDown NumberRow(FlowLayoutPanel host,string label,int min,int max,int value){
            var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false};AddLabel(row,label);
            var n=new NumericUpDown{Minimum=min,Maximum=max,Value=value,Width=90};row.Controls.Add(n);host.Controls.Add(row);return n;
        }
        private static void AddLabel(FlowLayoutPanel panel, string text)
        {
            panel.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size(470, 0),
                Margin = new Padding(4, 6, 4, 4), ForeColor = Theme.Muted });
        }

        private static ComboBox List(FlowLayoutPanel panel, string label, string[] values, int selected)
        {
            AddLabel(panel, label);
            var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
            combo.Items.AddRange(values);
            combo.SelectedIndex = selected;
            panel.Controls.Add(combo);
            return combo;
        }

        private void ResizeColumns()
        {
            if (rows.Columns.Count != 3) return;
            int width = Math.Max(220, rows.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4);
            rows.Columns[0].Width = width * 35 / 100;
            rows.Columns[1].Width = width * 24 / 100;
            rows.Columns[2].Width = width - rows.Columns[0].Width - rows.Columns[1].Width;
        }

        private void WriteStatus(string message, bool error = false)
        {
            status.ForeColor = error ? Color.FromArgb(163, 43, 56) : Theme.Muted;
            status.Text = message;
        }

        private void RefreshRow(ListViewItem row)
        {
            row.SubItems[2].Text = bindings[((ShortcutMap.Entry)row.Tag).Action].ToString();
        }

        private void EditSelection(Shortcut value)
        {
            EndRecording();
            if (rows.SelectedItems.Count == 0) return;
            ListViewItem row = rows.SelectedItems[0];
            bindings[((ShortcutMap.Entry)row.Tag).Action] = value;
            RefreshRow(row);
            WriteStatus(Words.Pick("点击「应用」保存快捷键。", "Click Apply to save shortcuts."));
        }

        private void ToggleRecording()
        {
            if (recording) {
                EndRecording();
                WriteStatus(Words.Pick("已停止录制。", "Recording stopped."));
                return;
            }
            if (!keyboard.Registered) {
                WriteStatus(Words.Pick("Windows 未能启用一帧截图的快捷键监听。", "Windows could not enable FrameCut shortcuts."), true);
                return;
            }
            if (rows.SelectedItems.Count == 0) return;
            ListViewItem row = rows.SelectedItems[0];
            ShortcutMap.Entry entry = (ShortcutMap.Entry)row.Tag;
            recording = true;
            recordButton.Text = Words.Pick("停止录制", "Stop recording");
            WriteStatus(Words.Pick("正在录制「", "Recording “") + entry.Label + Words.Pick("」。按住你要的组合键，然后松手。", "”. Press the keys together, then release."));
            keyboard.Record(this, (value, complete) => {
                if (!complete) { WriteStatus(Words.Pick("正在录制  ", "Recording  ") + value); return; }
                bindings[entry.Action] = value;
                RefreshRow(row);
                EndRecording();
                WriteStatus(Words.Pick("已录制 ", "Recorded ") + value + Words.Pick("。点击「应用」保存。", ". Click Apply to save."));
            });
        }

        private void EndRecording()
        {
            if (!recording) return;
            keyboard.StopRecording();
            recording = false;
            recordButton.Text = Words.Pick("录制快捷键", "Record shortcut");
        }

        protected override void OnDeactivate(EventArgs e)
        {
            if (recording) {
                EndRecording();
                WriteStatus(Words.Pick("窗口切换后录制已停止。", "Recording stopped when focus changed."));
            }
            base.OnDeactivate(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            EndRecording();
            base.OnFormClosed(e);
        }
    }
}

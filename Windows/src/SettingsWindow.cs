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

        internal SettingsWindow(ShortcutMap current, int limit, Func<ShortcutMap, int, string> apply, Icon icon, ShortcutWindow keyboard)
        {
            this.keyboard = keyboard;
            bindings = current.Copy();
            Text = "一帧截图 · 设置";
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

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            for (int i = 0; i < 4; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label { Text = "快捷键", Font = Theme.Font(15, FontStyle.Bold), ForeColor = Theme.Ink,
                AutoSize = true, Margin = new Padding(4, 1, 4, 9) }, 0, 0);

            rows = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false,
                HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, Margin = new Padding(4) };
            rows.Columns.Add("操作");
            rows.Columns.Add("作用范围");
            rows.Columns.Add("组合键");
            rows.Resize += delegate { ResizeColumns(); };
            foreach (ShortcutMap.Entry entry in ShortcutMap.Entries) {
                rows.Items.Add(new ListViewItem(new[] { entry.Label, entry.Group, bindings[entry.Action].ToString() }) { Tag = entry });
            }
            rows.SelectedIndexChanged += delegate { if (recording) EndRecording(); };
            layout.Controls.Add(rows, 0, 1);

            var controls = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoSize = true };
            recordButton = Theme.Button("录制快捷键", ToggleRecording);
            controls.Controls.Add(recordButton);
            controls.Controls.Add(Theme.Button("清空这项", () => EditSelection(new Shortcut())));
            controls.Controls.Add(Theme.Button("恢复默认", () => {
                EndRecording();
                bindings = new ShortcutMap();
                foreach (ListViewItem item in rows.Items) RefreshRow(item);
                WriteStatus("已恢复默认快捷键。点击「应用」保存。");
            }));
            layout.Controls.Add(controls, 0, 2);

            status = new Label { AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(4, 8, 4, 8) };
            layout.Controls.Add(status, 0, 3);
            WriteStatus("选一项再录制。按住一个键或多个键，全部松开后完成。");
            var cap = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
            cap.Controls.Add(new Label { Text = "历史保存上限", AutoSize = true, Margin = new Padding(6, 10, 13, 6) });
            var maximum = new NumericUpDown { Minimum = 1, Maximum = 1000, Value = limit, Width = 92, Margin = new Padding(4, 7, 4, 7) };
            cap.Controls.Add(maximum);
            layout.Controls.Add(cap, 0, 4);

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false,
                FlowDirection = FlowDirection.RightToLeft };
            var save = Theme.Button("应用", () => {
                EndRecording();
                string problem = bindings.FindConflict() ?? apply(bindings, (int)maximum.Value);
                if (problem != null) { WriteStatus(problem, true); return; }
                DialogResult = DialogResult.OK;
                Close();
            }, true);
            var cancel = Theme.Button("取消", Close);
            cancel.DialogResult = DialogResult.Cancel;
            actions.Controls.Add(save);
            actions.Controls.Add(cancel);
            layout.Controls.Add(actions, 0, 5);
            CancelButton = cancel;
            Controls.Add(layout);
            Shown += delegate { if (rows.Items.Count > 0) rows.Items[0].Selected = true; ResizeColumns(); };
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
            WriteStatus("点击「应用」保存快捷键。");
        }

        private void ToggleRecording()
        {
            if (recording) {
                EndRecording();
                WriteStatus("已停止录制。");
                return;
            }
            if (!keyboard.Registered) {
                WriteStatus("Windows 未能启用一帧截图的快捷键监听。", true);
                return;
            }
            if (rows.SelectedItems.Count == 0) return;
            ListViewItem row = rows.SelectedItems[0];
            ShortcutMap.Entry entry = (ShortcutMap.Entry)row.Tag;
            recording = true;
            recordButton.Text = "停止录制";
            WriteStatus("正在录制「" + entry.Label + "」。按住你要的组合键，然后松手。");
            keyboard.Record(this, (value, complete) => {
                if (!complete) { WriteStatus("正在录制  " + value); return; }
                bindings[entry.Action] = value;
                RefreshRow(row);
                EndRecording();
                WriteStatus("已录制 " + value + "。点击「应用」保存。");
            });
        }

        private void EndRecording()
        {
            if (!recording) return;
            keyboard.StopRecording();
            recording = false;
            recordButton.Text = "录制快捷键";
        }

        protected override void OnDeactivate(EventArgs e)
        {
            if (recording) {
                EndRecording();
                WriteStatus("窗口切换后录制已停止。");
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

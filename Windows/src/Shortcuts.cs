using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal enum Command
    {
        Capture, CloseSelectedPins, CloseAllPins,
        SaveCapture, CopyCapture, PinCapture, ToggleBrush, UndoInk, CancelCapture,
        PreviousImage, NextImage, CloseViewer, SelectHistory, ClearHistorySelection, RepeatCapture, Collect, PinClipboard, TogglePins, RecordVideo, RecordGif, StopRecording
    }

    internal sealed class Shortcut
    {
        private readonly Keys[] keys;

        internal Shortcut(params Keys[] keys)
        {
            this.keys = keys.Select(Normalize).Where(k => (int)k > 0 && (int)k < 256).Distinct()
                .OrderBy(k => k == Keys.ControlKey ? 0 : k == Keys.Menu ? 1 : k == Keys.ShiftKey ? 2 : k == Keys.LWin ? 3 : 4)
                .ThenBy(k => (int)k).ToArray();
        }

        internal int Count { get { return keys.Length; } }
        internal string Code { get { return string.Join("+", keys.Select(key => ((int)key).ToString(CultureInfo.InvariantCulture))); } }

        internal bool TryGetHotKey(out uint modifiers, out uint key)
        {
            modifiers = 0;
            key = 0;
            foreach (Keys value in keys) {
                switch (value) {
                    case Keys.Menu: modifiers |= 1; break;
                    case Keys.ControlKey: modifiers |= 2; break;
                    case Keys.ShiftKey: modifiers |= 4; break;
                    case Keys.LWin: modifiers |= 8; break;
                    default:
                        if (key != 0 || value == Keys.F12) return false;
                        key = (uint)value;
                        break;
                }
            }
            return key != 0;
        }

        internal bool MatchesKeyMessage(Keys keyData)
        {
            uint modifiers, key;
            if (!TryGetHotKey(out modifiers, out key)) return false;
            uint actual = 0;
            if ((keyData & Keys.Alt) != 0) actual |= 1;
            if ((keyData & Keys.Control) != 0) actual |= 2;
            if ((keyData & Keys.Shift) != 0) actual |= 4;
            return modifiers == actual && key == (uint)(keyData & Keys.KeyCode);
        }

        internal static Keys Normalize(Keys key)
        {
            switch (key) {
                case Keys.LControlKey:
                case Keys.RControlKey:
                case Keys.Control: return Keys.ControlKey;
                case Keys.LShiftKey:
                case Keys.RShiftKey:
                case Keys.Shift: return Keys.ShiftKey;
                case Keys.LMenu:
                case Keys.RMenu:
                case Keys.Menu:
                case Keys.Alt: return Keys.Menu;
                case Keys.RWin: return Keys.LWin;
                default: return key;
            }
        }

        internal static Shortcut Parse(string text)
        {
            if (text.Length == 0) return new Shortcut();
            var parsed = new List<Keys>();
            foreach (string part in text.Split('+')) {
                int key;
                if (!Int32.TryParse(part, out key) || key < 1 || key > 255) return null;
                parsed.Add((Keys)key);
            }
            return new Shortcut(parsed.ToArray());
        }

        private static string KeyName(Keys key)
        {
            switch (key) {
                case Keys.ControlKey: return "Ctrl";
                case Keys.ShiftKey: return "Shift";
                case Keys.Menu: return "Alt";
                case Keys.LWin: return "Win";
                case Keys.Escape: return "Esc";
                case Keys.Return: return "Enter";
                case Keys.Space: return Words.Pick("空格", "Space");
                case Keys.Left: return "←";
                case Keys.Right: return "→";
            }
            return key >= Keys.D0 && key <= Keys.D9 ? (key - Keys.D0).ToString() : key.ToString();
        }

        public override string ToString()
        {
            return Count == 0 ? Words.Pick("未设置", "Unassigned") : string.Join(" + ", keys.Select(KeyName));
        }
    }

    internal sealed class ShortcutMap
    {
        internal sealed class Entry
        {
            internal readonly Command Action;
            private readonly string label;
            internal string Label { get { return Words.Shortcut(label); } }
            internal readonly string Group;
            internal readonly Shortcut Default;

            internal Entry(Command action, string label, string group, params Keys[] keys)
            {
                Action = action; this.label = label; Group = group; Default = new Shortcut(keys);
            }
        }

        internal static readonly Entry[] Entries = {
            new Entry(Command.RecordVideo,"区域录屏","桌面",Keys.ControlKey,Keys.Menu,Keys.R),
            new Entry(Command.RecordGif,"录制动图","桌面",Keys.ControlKey,Keys.Menu,Keys.G),
            new Entry(Command.StopRecording,"停止录制","桌面",Keys.ControlKey,Keys.Menu,Keys.F12),
            new Entry(Command.RepeatCapture,"原区域重截","桌面",Keys.ControlKey,Keys.Menu,Keys.F1),
            new Entry(Command.Collect,"收藏","桌面",Keys.ControlKey,Keys.Menu,Keys.B),
            new Entry(Command.PinClipboard,"剪贴板贴图","桌面",Keys.ControlKey,Keys.Menu,Keys.V),
            new Entry(Command.TogglePins,"隐藏或恢复贴图","桌面",Keys.ControlKey,Keys.Menu,Keys.H),
            new Entry(Command.Capture, "开始截图", "桌面", Keys.F1),
            new Entry(Command.CloseSelectedPins, "关闭选中贴图", "桌面", Keys.Escape),
            new Entry(Command.CloseAllPins, "关闭全部贴图", "桌面", Keys.ControlKey, Keys.Escape),
            new Entry(Command.SaveCapture, "保存截图", "截图编辑", Keys.Enter),
            new Entry(Command.CopyCapture, "复制截图", "截图编辑", Keys.ControlKey, Keys.C),
            new Entry(Command.PinCapture, "创建贴图", "截图编辑", Keys.P),
            new Entry(Command.ToggleBrush, "切换画笔", "截图编辑", Keys.B),
            new Entry(Command.UndoInk, "撤销一笔", "截图编辑", Keys.ControlKey, Keys.Z),
            new Entry(Command.CancelCapture, "取消截图", "截图编辑", Keys.Escape),
            new Entry(Command.PreviousImage, "上一张", "大图查看", Keys.Left),
            new Entry(Command.NextImage, "下一张", "大图查看", Keys.Right),
            new Entry(Command.CloseViewer, "关闭大图查看", "大图查看", Keys.Escape),
            new Entry(Command.SelectHistory, "全选历史", "截图历史", Keys.ControlKey, Keys.A),
            new Entry(Command.ClearHistorySelection, "清除历史选择", "截图历史", Keys.Escape)
        };

        private readonly Dictionary<Command, Shortcut> bindings;

        internal ShortcutMap() { bindings = Entries.ToDictionary(e => e.Action, e => e.Default); }
        private ShortcutMap(Dictionary<Command, Shortcut> bindings) { this.bindings = bindings; }
        internal ShortcutMap Copy() { return new ShortcutMap(new Dictionary<Command, Shortcut>(bindings)); }
        internal Shortcut this[Command action] { get { return bindings[action]; } set { bindings[action] = value; } }

        internal string FindConflict()
        {
            foreach (Entry item in Entries) {
                if (this[item.Action].Count == 0) continue;
                Entry duplicate = Entries.FirstOrDefault(other => other.Action != item.Action
                    && (other.Group == item.Group
                        || (item.Group == "桌面" && other.Group == "截图历史")
                        || (other.Group == "桌面" && item.Group == "截图历史"))
                    && this[other.Action].Code == this[item.Action].Code);
                if (duplicate != null) return string.Format(Words.Pick("「{0}」和「{1}」使用了相同快捷键。", "{0} and {1} use the same shortcut."), item.Label, duplicate.Label);
            }
            return null;
        }
    }

    internal sealed class ShortcutWindow : NativeWindow, IDisposable
    {
        private const int KeyboardLowLevel = 13;
        private const int InvokeCommand = 0x8021;
        private const int HotKeyMessage = 0x0312;
        private const int CaptureHotKey = 1, CancelHotKey = 2;
        internal static readonly int OpenMessage = Native.RegisterWindowMessage("FrameCut.Windows.Open");
        private delegate IntPtr HookProc(int code, IntPtr message, IntPtr keyboard);
        [DllImport("user32.dll", SetLastError = true, EntryPoint = "SetWindowsHookExW")]
        private static extern IntPtr SetWindowsHookEx(int kind, HookProc callback, IntPtr module, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr msg, IntPtr data);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

        private readonly HookProc callback;
        private readonly Func<Command, bool> enabled;
        private readonly Action<Command> execute;
        private readonly Action open;
        internal event Action<int,int> HistoryPin;
        private readonly HashSet<Keys> down = new HashSet<Keys>();
        private readonly HashSet<Keys> swallowed = new HashSet<Keys>();
        private readonly HashSet<Keys> recordingDown = new HashSet<Keys>();
        private readonly IntPtr hook;
        private ShortcutMap map;
        private Dictionary<string, Command[]> matches;
        private Form recorder;
        private Action<Shortcut, bool> recorded;
        private Shortcut longest;
        private int recordingId;
        private bool selecting, modal, captureRegistered, cancelRegistered;
        internal bool CaptureAvailable { get { return captureRegistered || cancelRegistered || Registered; } }

        internal ShortcutWindow(ShortcutMap map, Func<Command, bool> enabled, Action<Command> execute, Action open)
        {
            this.enabled = enabled;
            this.execute = execute;
            this.open = open;
            Apply(map);
            CreateHandle(new CreateParams { Caption = "FrameCut commands" });
            Native.ChangeWindowMessageFilterEx(Handle, (uint)OpenMessage, 1, IntPtr.Zero);
            Native.ChangeWindowMessageFilterEx(Handle,(uint)ShelfClient.PinMessage,1,IntPtr.Zero);
            callback = HandleKeyboard;
            hook = SetWindowsHookEx(KeyboardLowLevel, callback, GetModuleHandle(null), 0);
            UpdateNativeHotKeys();
        }

        internal bool Registered { get { return hook != IntPtr.Zero; } }
        internal ShortcutMap Bindings { get { return map; } }

        internal void Apply(ShortcutMap map)
        {
            RemoveNativeHotKeys();
            this.map = map.Copy();
            matches = ShortcutMap.Entries.Where(e => map[e.Action].Count > 0)
                .GroupBy(e => map[e.Action].Code)
                .ToDictionary(g => g.Key, g => g.OrderBy(e => e.Group == "桌面" ? 1 : 0)
                    .Select(e => e.Action).ToArray(), StringComparer.Ordinal);
            UpdateNativeHotKeys();
        }

        internal void SetCaptureContext(bool selecting, bool modal = false)
        {
            if (this.selecting == selecting && this.modal == modal) return;
            this.selecting = selecting;
            this.modal = modal;
            UpdateNativeHotKeys();
        }

        private bool Register(int id, Command command)
        {
            uint modifiers, key;
            return map[command].TryGetHotKey(out modifiers, out key)
                && RegisterHotKey(Handle, id, modifiers | 0x4000, key); // MOD_NOREPEAT
        }

        private void RemoveNativeHotKeys()
        {
            if (captureRegistered) UnregisterHotKey(Handle, CaptureHotKey);
            if (cancelRegistered) UnregisterHotKey(Handle, CancelHotKey);
            captureRegistered = cancelRegistered = false;
        }

        private void UpdateNativeHotKeys()
        {
            if (Handle == IntPtr.Zero) return;
            RemoveNativeHotKeys();
            if (recorder != null || modal) return;
            if (selecting) cancelRegistered = Register(CancelHotKey, Command.CancelCapture);
            else captureRegistered = Register(CaptureHotKey, Command.Capture);
        }

        internal void Record(Form owner, Action<Shortcut, bool> update)
        {
            StopRecording(false);
            recorder = owner;
            recorded = update;
            UpdateNativeHotKeys();
        }

        internal void StopRecording(bool updateHotKeys = true)
        {
            recordingId++;
            recorder = null;
            recorded = null;
            longest = null;
            recordingDown.Clear();
            if (updateHotKeys) UpdateNativeHotKeys();
        }

        private IntPtr HandleKeyboard(int code, IntPtr msg, IntPtr data)
        {
            if (code >= 0) {
                int message = msg.ToInt32();
                bool keyDown = message == 0x0100 || message == 0x0104;
                if (keyDown || message == 0x0101 || message == 0x0105) {
                    Keys key = (Keys)Marshal.ReadInt32(data);
                    if (ProcessKey(key, keyDown)) return new IntPtr(1);
                }
            }
            return CallNextHookEx(hook, code, msg, data);
        }

        private bool ProcessKey(Keys key, bool keyDown)
        {
            // Key-up can arrive on another desktop during a lock or a UAC prompt.
            // The event key is still in its previous state here, so only reconcile other keys.
            if (keyDown && down.Count != 0)
                down.RemoveWhere(other => other != key && (GetAsyncKeyState((int)other) & 0x8000) == 0);
            bool fresh = keyDown ? down.Add(key) : down.Remove(key);
            if (Native.IsForeground(recorder)) {
                if (keyDown) {
                    if (recordingDown.Add(key)) {
                        var current = new Shortcut(recordingDown.ToArray());
                        if (longest == null || current.Count >= longest.Count) longest = current;
                        PublishRecording(current, false);
                    }
                    swallowed.Add(key);
                } else if (recordingDown.Remove(key) && recordingDown.Count == 0 && longest != null) {
                    PublishRecording(longest, true);
                    longest = null;
                }
            } else if (keyDown && fresh) {
                Command[] commands;
                if (matches.TryGetValue(new Shortcut(down.ToArray()).Code, out commands)) {
                    foreach (Command command in commands) {
                        if (!enabled(command)) continue;
                        if (command == Command.Capture && captureRegistered ||
                            command == Command.CancelCapture && cancelRegistered) break;
                        // The hook returns immediately. Window actions run on the regular UI queue.
                        if (Native.PostMessage(Handle, InvokeCommand, new IntPtr((int)command), IntPtr.Zero)) swallowed.Add(key);
                        break;
                    }
                }
            }
            return keyDown ? swallowed.Contains(key) : swallowed.Remove(key);
        }

        private void PublishRecording(Shortcut value, bool complete)
        {
            int id = recordingId;
            Form window = recorder;
            window.BeginInvoke((MethodInvoker)delegate {
                if (id == recordingId && recorded != null) recorded(value, complete);
            });
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == HotKeyMessage) {
                int id = message.WParam.ToInt32();
                if (id == CaptureHotKey && captureRegistered && enabled(Command.Capture)) execute(Command.Capture);
                if (id == CancelHotKey && cancelRegistered && enabled(Command.CancelCapture)) execute(Command.CancelCapture);
                return;
            } else if (message.Msg==ShelfClient.PinMessage) {
                if(HistoryPin!=null)HistoryPin(unchecked((int)message.WParam.ToInt64()),unchecked((int)message.LParam.ToInt64()));
            } else if (message.Msg == InvokeCommand) {
                Command command = (Command)message.WParam.ToInt32();
                if (enabled(command)) execute(command);
            } else if (message.Msg == OpenMessage) {
                open();
            }
            base.WndProc(ref message);
        }

        public void Dispose()
        {
            RemoveNativeHotKeys();
            StopRecording(false);
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
            DestroyHandle();
        }
    }
}

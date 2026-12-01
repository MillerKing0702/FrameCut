using System.Globalization;

namespace FrameCutDesktop
{
    internal static class Words
    {
        private static bool english = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "zh";
        internal static void Use(string language) { english = language == "en"; }
        internal static string Pick(string chinese, string en) { return english ? en : chinese; }
        internal static string Shortcut(string value)
        {
            if (!english) return value;
            switch (value) {
                case "区域录屏": return "Record video";
                case "录制动图": return "Record GIF";
                case "停止录制": return "Stop recording";
                case "原区域重截": return "Recapture last area";
                case "收藏": return "Favorite / add";
                case "剪贴板贴图": return "Pin clipboard image";
                case "隐藏或恢复贴图": return "Hide / restore pins";
                case "上一张": return "Previous image";
                case "下一张": return "Next image";
                case "保存截图": return "Save capture";
                case "全选历史": return "Select all in history";
                case "关闭全部贴图": return "Close all pins";
                case "关闭大图查看": return "Close viewer";
                case "关闭选中贴图": return "Close selected pins";
                case "切换画笔": return "Toggle brush";
                case "创建贴图": return "Pin capture";
                case "取消截图": return "Cancel capture";
                case "复制截图": return "Copy capture";
                case "大图查看": return "Image viewer";
                case "开始截图": return "Start capture";
                case "截图历史": return "History";
                case "截图编辑": return "Capture editor";
                case "撤销一笔": return "Undo last stroke";
                case "桌面": return "Desktop";
                case "清除历史选择": return "Clear history selection";
                default: return value;
            }
        }
    }
}

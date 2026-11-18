using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;

namespace SsmsQuickTools.Ssms
{
    /// <summary>
    /// 针对某个具体 <see cref="IVsTextView"/> 的底层辅助方法，供 Auto Replacement 的命令过滤器使用
    /// （它作用于"自己的"视图，而非像 <see cref="SsmsHost"/> 那样作用于"活动视图"）。
    /// 使用与 SsmsHost 相同的旧式 COM 层 (IVsTextView/IVsTextLines)。
    /// </summary>
    internal static class TextViewEditor
    {
        public static bool TryGetLineTextToCaret(IVsTextView view, out int caretLine, out int caretColumn, out string linePrefix)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            caretLine = 0;
            caretColumn = 0;
            linePrefix = null;

            if (ErrorHandler.Failed(view.GetCaretPos(out caretLine, out caretColumn)))
            {
                return false;
            }

            if (ErrorHandler.Failed(view.GetBuffer(out var buffer)) || buffer == null)
            {
                return false;
            }

            if (ErrorHandler.Failed(buffer.GetLineText(caretLine, 0, caretLine, caretColumn, out linePrefix)))
            {
                return false;
            }

            return true;
        }

        public static string GetTextFromStartToCaret(IVsTextView view, int caretLine, int caretColumn)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (ErrorHandler.Failed(view.GetBuffer(out var buffer)) || buffer == null)
            {
                return string.Empty;
            }

            if (ErrorHandler.Failed(buffer.GetLineText(0, 0, caretLine, caretColumn, out var text)))
            {
                return string.Empty;
            }

            return text ?? string.Empty;
        }

        public static void ReplaceSpan(IVsTextView view, int startLine, int startCol, int endLine, int endCol, string text)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (ErrorHandler.Failed(view.GetBuffer(out var buffer)) || buffer == null)
            {
                return;
            }

            var textPtr = Marshal.StringToCoTaskMemUni(text);
            try
            {
                buffer.ReplaceLines(startLine, startCol, endLine, endCol, textPtr, text.Length, new TextSpan[1]);
            }
            finally
            {
                Marshal.FreeCoTaskMem(textPtr);
            }
        }

        /// <summary>
        /// 在将 <paramref name="text"/> 插入到 <paramref name="anchorLine"/>/<paramref name="anchorColumn"/>
        /// 之后，定位光标（或选中全部内容）。
        /// </summary>
        public static void PlaceCaret(IVsTextView view, int anchorLine, int anchorColumn, string text, int caretOffset, bool selectAll)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var (endLine, endCol) = OffsetToPosition(anchorLine, anchorColumn, text, text.Length);

            if (selectAll)
            {
                view.SetSelection(anchorLine, anchorColumn, endLine, endCol);
                return;
            }

            var (caretLine, caretCol) = OffsetToPosition(anchorLine, anchorColumn, text, caretOffset);
            view.SetCaretPos(caretLine, caretCol);
        }

        private static (int line, int column) OffsetToPosition(int anchorLine, int anchorColumn, string text, int offset)
        {
            var upToOffset = text.Substring(0, offset);
            var lines = Regex.Split(upToOffset, "\r\n|\r|\n");

            if (lines.Length == 1)
            {
                return (anchorLine, anchorColumn + lines[0].Length);
            }

            return (anchorLine + lines.Length - 1, lines[lines.Length - 1].Length);
        }
    }
}

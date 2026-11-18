using System;
using System.Windows.Forms;

namespace SsmsQuickTools.Ssms
{
    /// <summary>
    /// <see cref="IResultSetReader"/> 的回退实现：用户用 Ctrl+C 复制了网格
    /// （SSMS 中已启用 "Include column headers when copying or saving results"，
    /// 位于 Tools &gt; Options &gt; Query Results &gt; SQL Server &gt; Results to Grid），
    /// 本读取器从剪贴板解析该 TSV。仅在 <see cref="GridReader"/> 失败时使用。
    /// </summary>
    public sealed class ClipboardTsvReader : IResultSetReader
    {
        public ResultSetData TryRead(out string failureReason)
        {
            string text;
            try
            {
                text = Clipboard.GetText(TextDataFormat.UnicodeText);
            }
            catch (Exception ex)
            {
                failureReason = "无法读取剪贴板: " + ex.Message;
                return null;
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                failureReason = "剪贴板为空。请复制网格结果（Ctrl+C，含表头）后重试。";
                return null;
            }

            var data = TsvParser.Parse(text);
            if (data.Columns.Count == 0)
            {
                failureReason = "剪贴板内容似乎不是网格结果（含表头的 TSV）。";
                return null;
            }

            failureReason = null;
            return data;
        }
    }
}

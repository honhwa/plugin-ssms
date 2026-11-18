namespace SsmsQuickTools.Features.AutoReplacement
{
    /// <summary>
    /// 展开后要插入的最终文本，以及光标/选中内容应停留的位置。
    /// </summary>
    public sealed class ExpansionResult
    {
        public string Text { get; set; }
        public int CaretOffset { get; set; }
        public bool SelectAll { get; set; }
    }

    /// <summary>
    /// 将 CursorPositionMarker/SelectReplacement 应用到 Replacement 文本。纯逻辑。
    /// </summary>
    public static class AutoReplacementExpander
    {
        public static ExpansionResult Build(AutoReplacementEntry entry)
        {
            var replacement = entry.Replacement ?? string.Empty;
            var marker = entry.CursorPositionMarker;

            var text = replacement;
            var caretOffset = replacement.Length;

            if (!string.IsNullOrEmpty(marker))
            {
                var markerChar = marker[0];
                var index = replacement.IndexOf(markerChar);
                if (index >= 0)
                {
                    text = replacement.Substring(0, index) + replacement.Substring(index + 1);
                    caretOffset = index;
                }
            }

            return new ExpansionResult
            {
                Text = text,
                CaretOffset = caretOffset,
                SelectAll = entry.SelectReplacement,
            };
        }
    }
}

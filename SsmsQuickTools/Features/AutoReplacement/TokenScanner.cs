namespace SsmsQuickTools.Features.AutoReplacement
{
    /// <summary>
    /// 从一行文本中提取紧邻光标的 token。纯逻辑。
    /// </summary>
    public static class TokenScanner
    {
        private static bool IsTokenChar(char c) => char.IsLetterOrDigit(c) || c == '_';

        /// <summary>
        /// 返回 <paramref name="linePrefix"/>（光标列之前的文本）中紧邻光标左侧的 token
        /// （字母/数字/'_'），以及该 token 起始的列。若光标旁没有 token 则返回 Null。
        /// </summary>
        public static AutoReplacementToken ExtractTokenBeforeCaret(string linePrefix)
        {
            if (string.IsNullOrEmpty(linePrefix))
            {
                return null;
            }

            var end = linePrefix.Length;
            var start = end;

            while (start > 0 && IsTokenChar(linePrefix[start - 1]))
            {
                start--;
            }

            if (start == end)
            {
                return null;
            }

            return new AutoReplacementToken
            {
                Text = linePrefix.Substring(start, end - start),
                StartColumn = start,
                EndColumn = end,
            };
        }
    }

    /// <summary>
    /// 由 <see cref="TokenScanner"/> 找到的 token，及其在源行中的 span。
    /// </summary>
    public sealed class AutoReplacementToken
    {
        public string Text { get; set; }
        public int StartColumn { get; set; }
        public int EndColumn { get; set; }
    }
}

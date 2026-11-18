using System;
using System.Collections.Generic;

namespace SsmsQuickTools.Ssms
{
    /// <summary>
    /// 解析以制表符分隔的文本，例如 SSMS 结果网格生成的文本
    /// （通过 <see cref="Grid.IGridControl.GetDataObject"/> 或手动 Ctrl+C 获得）。
    /// 由 <see cref="GridReader"/> 和 <see cref="ClipboardTsvReader"/> 使用。
    /// </summary>
    public static class TsvParser
    {
        /// <summary>
        /// 解析 TSV，将第一行作为表头。接受 \r\n、\r 或 \n 作为行分隔符。
        /// 忽略末尾的空行。
        /// </summary>
        public static ResultSetData Parse(string tsv)
        {
            if (string.IsNullOrEmpty(tsv))
            {
                return new ResultSetData(Array.Empty<string>(), Array.Empty<string[]>());
            }

            var lines = tsv.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');

            var nonEmptyLines = new List<string>();
            foreach (var line in lines)
            {
                if (nonEmptyLines.Count == 0 && line.Length == 0)
                {
                    continue; // 忽略开头的空行
                }
                nonEmptyLines.Add(line);
            }

            // 裁掉末尾的空行（SSMS 通常会留下一个结尾的 \r\n）
            while (nonEmptyLines.Count > 0 && nonEmptyLines[nonEmptyLines.Count - 1].Length == 0)
            {
                nonEmptyLines.RemoveAt(nonEmptyLines.Count - 1);
            }

            if (nonEmptyLines.Count == 0)
            {
                return new ResultSetData(Array.Empty<string>(), Array.Empty<string[]>());
            }

            var columns = nonEmptyLines[0].Split('\t');
            var rows = new List<string[]>(nonEmptyLines.Count - 1);
            for (var i = 1; i < nonEmptyLines.Count; i++)
            {
                rows.Add(nonEmptyLines[i].Split('\t'));
            }

            return new ResultSetData(columns, rows);
        }
    }
}

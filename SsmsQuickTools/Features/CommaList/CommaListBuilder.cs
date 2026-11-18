using System;
using System.Collections.Generic;
using System.Text;
using SsmsQuickTools.Features.ScriptData;

namespace SsmsQuickTools.Features.CommaList
{
    /// <summary>
    /// 为结果的每一列生成一行，其各值以逗号分隔（<c>a, b, c</c>），可直接粘贴到 <c>IN (...)</c> 中。
    /// 纯逻辑，不依赖 SSMS：复用 <see cref="ValuesScriptBuilder"/> 的类型推断和字面量格式化。
    /// 忽略 NULL 并去重，保留首次出现的顺序。
    /// </summary>
    public static class CommaListBuilder
    {
        public static string Build(IReadOnlyList<string> columns, IReadOnlyList<string[]> rows)
        {
            if (columns == null || columns.Count == 0)
            {
                throw new ArgumentException("至少需要提供一列。", nameof(columns));
            }
            if (rows == null)
            {
                throw new ArgumentException("行数据为 null。", nameof(rows));
            }

            var types = ValuesScriptBuilder.InferColumnTypes(columns.Count, rows);
            var sb = new StringBuilder();

            for (var c = 0; c < columns.Count; c++)
            {
                if (c > 0)
                {
                    sb.AppendLine();
                }

                var seen = new HashSet<string>(StringComparer.Ordinal);
                var first = true;
                foreach (var row in rows)
                {
                    var raw = c < row.Length ? row[c] : null;
                    if (ValuesScriptBuilder.IsNullText(raw) || !seen.Add(raw))
                    {
                        continue;
                    }

                    if (!first)
                    {
                        sb.Append(", ");
                    }
                    sb.Append(ValuesScriptBuilder.FormatLiteral(raw, types[c]));
                    first = false;
                }
            }

            return sb.ToString();
        }
    }
}

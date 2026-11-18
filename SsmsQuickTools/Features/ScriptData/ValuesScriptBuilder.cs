using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SsmsQuickTools.Features.ScriptData
{
    /// <summary>
    /// 可从网格单元格文本推断出的 SQL 类型，按特异性递增排列
    /// （某列的结果为其所有非空单元格类型中的最大值）。
    /// </summary>
    public enum InferredSqlType
    {
        Bit = 0,
        Int = 1,
        BigInt = 2,
        Decimal = 3,
        UniqueIdentifier = 4,
        DateTime2 = 5,
        NVarChar = 6,
    }

    /// <summary>
    /// 生成一条或多条 SQL 语句 <c>INSERT INTO ... SELECT * FROM (VALUES ...) v (...)</c>，
    /// 用于重现网格结果，可粘贴到实际目标表（替换标记 <see cref="DefaultTargetTable"/>）后执行。
    /// 纯逻辑，不依赖 SSMS：根据单元格文本按列推断类型、转义并分块
    /// （每个 VALUES 构造函数最多支持 1000 行；超过则每块生成一条 INSERT）。
    /// </summary>
    public static class ValuesScriptBuilder
    {
        private const int MaxRowsPerValuesBlock = 1000;

        public static readonly string NullLiteral = "NULL";

        /// <summary>
        /// 目标表标记，用户粘贴脚本时手动替换。
        /// </summary>
        public const string DefaultTargetTable = "XXXXXXXX";

        /// <summary>
        /// 构造完整脚本。<paramref name="targetTable"/> 在 <c>INSERT INTO</c> 之后原样输出
        /// （不调用 QuoteIdentifier）：默认为标记 <see cref="DefaultTargetTable"/>。
        /// </summary>
        public static string Build(IReadOnlyList<string> columns, IReadOnlyList<string[]> rows, string targetTable = DefaultTargetTable)
        {
            if (columns == null || columns.Count == 0)
            {
                throw new ArgumentException("至少需要提供一列。", nameof(columns));
            }
            if (rows == null)
            {
                throw new ArgumentException("行数据为 null。", nameof(rows));
            }

            var quotedColumns = columns.Select(QuoteIdentifier).ToArray();
            var columnList = string.Join(", ", quotedColumns);

            if (rows.Count == 0)
            {
                // 无行：生成一个类型化为 NVARCHAR 的空 SELECT，使其至少能无错执行，
                // 并明确表明没有数据。
                var emptySelect = string.Join(", ", quotedColumns.Select(c => $"CAST(NULL AS nvarchar(1)) AS {c}"));
                return $"INSERT INTO {targetTable}{Environment.NewLine}    SELECT {emptySelect} WHERE 1 = 0;";
            }

            var columnTypes = InferColumnTypes(columns.Count, rows);
            var blocks = Partition(rows, MaxRowsPerValuesBlock);

            var sb = new StringBuilder();
            for (var b = 0; b < blocks.Count; b++)
            {
                if (b > 0)
                {
                    sb.AppendLine();
                }
                sb.Append("INSERT INTO ").Append(targetTable).AppendLine();
                sb.AppendLine("    SELECT * FROM (VALUES");
                AppendValuesBlock(sb, blocks[b], columnTypes);
                sb.Append("    ) v (").Append(columnList).Append(");");
                sb.AppendLine();
            }

            return sb.ToString();
        }

        private static void AppendValuesBlock(StringBuilder sb, IReadOnlyList<string[]> rows, InferredSqlType[] columnTypes)
        {
            for (var r = 0; r < rows.Count; r++)
            {
                var row = rows[r];
                sb.Append("        (");
                for (var c = 0; c < columnTypes.Length; c++)
                {
                    if (c > 0)
                    {
                        sb.Append(", ");
                    }

                    var raw = c < row.Length ? row[c] : null;
                    var literal = FormatLiteral(raw, columnTypes[c]);
                    sb.Append(literal);
                }
                sb.Append(")");
                if (r < rows.Count - 1)
                {
                    sb.Append(",");
                }
                sb.AppendLine();
            }
        }

        public static InferredSqlType[] InferColumnTypes(int columnCount, IReadOnlyList<string[]> rows)
        {
            var types = new InferredSqlType[columnCount];
            for (var c = 0; c < columnCount; c++)
            {
                var best = InferredSqlType.Bit;
                var sawAnyValue = false;

                foreach (var row in rows)
                {
                    var value = c < row.Length ? row[c] : null;
                    if (IsNullText(value))
                    {
                        continue;
                    }

                    sawAnyValue = true;
                    var t = InferCellType(value);
                    if (t > best)
                    {
                        best = t;
                    }
                }

                types[c] = sawAnyValue ? best : InferredSqlType.NVarChar; // 整列均为 NULL：默认按文本处理
            }

            return types;
        }

        private static InferredSqlType InferCellType(string value)
        {
            if (value == "0" || value == "1")
            {
                return InferredSqlType.Bit;
            }
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            {
                return InferredSqlType.Int;
            }
            if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            {
                return InferredSqlType.BigInt;
            }
            if (decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
            {
                return InferredSqlType.Decimal;
            }
            if (Guid.TryParse(value, out _))
            {
                return InferredSqlType.UniqueIdentifier;
            }
            if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                return InferredSqlType.DateTime2;
            }
            return InferredSqlType.NVarChar;
        }

        public static string FormatLiteral(string value, InferredSqlType type)
        {
            if (IsNullText(value))
            {
                return NullLiteral;
            }

            switch (type)
            {
                case InferredSqlType.Bit:
                case InferredSqlType.Int:
                case InferredSqlType.BigInt:
                case InferredSqlType.Decimal:
                    return value;
                case InferredSqlType.UniqueIdentifier:
                    return "'" + EscapeQuotes(value) + "'";
                case InferredSqlType.DateTime2:
                    return "'" + EscapeQuotes(value) + "'";
                default:
                    return "N'" + EscapeQuotes(value) + "'";
            }
        }

        public static bool IsNullText(string value)
        {
            return value == null || value == NullLiteral;
        }

        private static string EscapeQuotes(string value) => value.Replace("'", "''");

        public static string QuoteIdentifier(string identifier) => "[" + identifier.Replace("]", "]]") + "]";

        private static List<IReadOnlyList<string[]>> Partition(IReadOnlyList<string[]> rows, int blockSize)
        {
            var blocks = new List<IReadOnlyList<string[]>>();
            for (var i = 0; i < rows.Count; i += blockSize)
            {
                var count = Math.Min(blockSize, rows.Count - i);
                blocks.Add(rows.Skip(i).Take(count).ToArray());
            }
            return blocks;
        }
    }
}

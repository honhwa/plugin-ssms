using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SsmsQuickTools.Features.ScriptData;

namespace SsmsQuickTools.Features.CopyXmlSpreadsheet
{
    /// <summary>
    /// 从网格结果生成 XML Spreadsheet 2003 (SpreadsheetML) 文档，保留类型与精度：
    /// 表头加粗，数字/货币值仅在 double 中可精确往返时写为 <c>Number</c>（否则写为文本），
    /// 日期写为 <c>DateTime</c>（精确到毫秒），其余写为 <c>String</c>。纯逻辑，不依赖 SSMS：
    /// 复用 <see cref="ValuesScriptBuilder.InferColumnTypes"/>，根据单元格文本决定每列的类别。
    /// </summary>
    public static class XmlSpreadsheetBuilder
    {
        private const string DefaultWorksheetName = "Resultados";

        private enum CellXmlType
        {
            Empty,
            Number,
            DateTime,
            String,
        }

        public static string Build(IReadOnlyList<string> columns, IReadOnlyList<string[]> rows, string worksheetName = DefaultWorksheetName)
        {
            if (columns == null || columns.Count == 0)
            {
                throw new ArgumentException("至少需要提供一列。", nameof(columns));
            }
            if (rows == null)
            {
                throw new ArgumentException("行数据为 null。", nameof(rows));
            }

            var columnCount = columns.Count;
            var rowCount = rows.Count;
            var columnTypes = ValuesScriptBuilder.InferColumnTypes(columnCount, rows);

            var cellTypes = new CellXmlType[rowCount, columnCount];
            var cellValues = new string[rowCount, columnCount];
            var columnScale = new int[columnCount]; // 每个数字列中观测到的最大小数位数
            var columnDateOnly = new bool?[columnCount]; // null：无 DateTime 单元格；true：全部无时间部分；false：存在含时间的

            for (var c = 0; c < columnCount; c++)
            {
                for (var r = 0; r < rowCount; r++)
                {
                    var row = rows[r];
                    var raw = c < row.Length ? row[c] : null;

                    if (IsNullText(raw))
                    {
                        cellTypes[r, c] = CellXmlType.Empty;
                        continue;
                    }

                    switch (columnTypes[c])
                    {
                        case InferredSqlType.Bit:
                        case InferredSqlType.Int:
                        case InferredSqlType.BigInt:
                        case InferredSqlType.Decimal:
                            if (TryFormatNumericCell(raw, out var formattedNumber, out var decimalPlaces))
                            {
                                cellTypes[r, c] = CellXmlType.Number;
                                cellValues[r, c] = formattedNumber;
                                if (decimalPlaces > columnScale[c])
                                {
                                    columnScale[c] = decimalPlaces;
                                }
                            }
                            else
                            {
                                cellTypes[r, c] = CellXmlType.String;
                                cellValues[r, c] = raw;
                            }
                            break;

                        case InferredSqlType.DateTime2:
                            if (TryFormatDateTimeCell(raw, out var formattedDate, out var isDateOnly))
                            {
                                cellTypes[r, c] = CellXmlType.DateTime;
                                cellValues[r, c] = formattedDate;
                                columnDateOnly[c] = (columnDateOnly[c] ?? true) && isDateOnly;
                            }
                            else
                            {
                                cellTypes[r, c] = CellXmlType.String;
                                cellValues[r, c] = raw;
                            }
                            break;

                        default: // UniqueIdentifier、NVarChar
                            cellTypes[r, c] = CellXmlType.String;
                            cellValues[r, c] = raw;
                            break;
                    }
                }
            }

            var columnStyleIds = new string[columnCount];
            var distinctScales = new SortedSet<int>();
            var usesDateOnly = false;
            var usesDateTime = false;

            for (var c = 0; c < columnCount; c++)
            {
                if (columnDateOnly[c].HasValue)
                {
                    columnStyleIds[c] = columnDateOnly[c].Value ? "sDateOnly" : "sDateTime";
                    if (columnDateOnly[c].Value)
                    {
                        usesDateOnly = true;
                    }
                    else
                    {
                        usesDateTime = true;
                    }
                }
                else if (columnScale[c] > 0)
                {
                    columnStyleIds[c] = "sDecimal" + columnScale[c].ToString(CultureInfo.InvariantCulture);
                    distinctScales.Add(columnScale[c]);
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\"?>");
            sb.AppendLine("<?mso-application progid=\"Excel.Sheet\"?>");
            sb.AppendLine("<Workbook xmlns=\"urn:schemas-microsoft-com:office:spreadsheet\" xmlns:ss=\"urn:schemas-microsoft-com:office:spreadsheet\">");
            sb.AppendLine("  <Styles>");
            sb.AppendLine("    <Style ss:ID=\"sHeader\"><Font ss:Bold=\"1\"/></Style>");
            if (usesDateOnly)
            {
                sb.AppendLine("    <Style ss:ID=\"sDateOnly\"><NumberFormat ss:Format=\"yyyy\\-mm\\-dd\"/></Style>");
            }
            if (usesDateTime)
            {
                sb.AppendLine("    <Style ss:ID=\"sDateTime\"><NumberFormat ss:Format=\"yyyy\\-mm\\-dd hh:mm:ss\"/></Style>");
            }
            foreach (var scale in distinctScales)
            {
                var format = "0." + new string('0', scale);
                sb.Append("    <Style ss:ID=\"sDecimal").Append(scale.ToString(CultureInfo.InvariantCulture))
                  .Append("\"><NumberFormat ss:Format=\"").Append(format).AppendLine("\"/></Style>");
            }
            sb.AppendLine("  </Styles>");

            sb.Append("  <Worksheet ss:Name=\"").Append(XmlEscape(SanitizeWorksheetName(worksheetName))).AppendLine("\">");
            sb.AppendLine("    <Table>");

            for (var c = 0; c < columnCount; c++)
            {
                if (columnStyleIds[c] != null)
                {
                    sb.Append("      <Column ss:Index=\"").Append((c + 1).ToString(CultureInfo.InvariantCulture))
                      .Append("\" ss:StyleID=\"").Append(columnStyleIds[c]).AppendLine("\"/>");
                }
            }

            sb.AppendLine("      <Row ss:StyleID=\"sHeader\">");
            foreach (var column in columns)
            {
                sb.Append("        <Cell><Data ss:Type=\"String\">").Append(XmlEscape(column)).AppendLine("</Data></Cell>");
            }
            sb.AppendLine("      </Row>");

            for (var r = 0; r < rowCount; r++)
            {
                sb.AppendLine("      <Row>");
                for (var c = 0; c < columnCount; c++)
                {
                    var type = cellTypes[r, c];
                    if (type == CellXmlType.Empty)
                    {
                        sb.AppendLine("        <Cell/>");
                        continue;
                    }

                    var typeAttr = type == CellXmlType.Number ? "Number" : type == CellXmlType.DateTime ? "DateTime" : "String";
                    sb.Append("        <Cell><Data ss:Type=\"").Append(typeAttr).Append("\">")
                      .Append(XmlEscape(cellValues[r, c])).AppendLine("</Data></Cell>");
                }
                sb.AppendLine("      </Row>");
            }

            sb.AppendLine("    </Table>");
            sb.AppendLine("  </Worksheet>");
            sb.Append("</Workbook>");

            return sb.ToString();
        }

        /// <summary>
        /// 尝试将数字单元格（Bit/Int/BigInt/Decimal 列）归类为精确的 <c>Number</c>：
        /// 无千位分隔符、无多余的前导零，并且处于 IEEE-754 double 可无损表示的约 15 位有效数字之内。
        /// 若其中任一条件不满足，该单元格应退化为 <c>String</c>（见 docs/PLAN.md 的 M4
        /// "精确性规则"）。
        /// </summary>
        private static bool TryFormatNumericCell(string raw, out string formatted, out int decimalPlaces)
        {
            formatted = null;
            decimalPlaces = 0;

            var trimmed = raw.Trim();
            if (trimmed.Length == 0 || trimmed.IndexOf(',') >= 0)
            {
                return false; // 千位分隔符：ValuesScriptBuilder 接受，但我们不接受
            }

            var body = trimmed;
            if (body.Length > 0 && (body[0] == '-' || body[0] == '+'))
            {
                body = body.Substring(1);
            }

            var dotIndex = body.IndexOf('.');
            var intPart = dotIndex >= 0 ? body.Substring(0, dotIndex) : body;
            var fracPart = dotIndex >= 0 ? body.Substring(dotIndex + 1) : "";

            if (intPart.Length == 0 || !intPart.All(char.IsDigit) || (fracPart.Length > 0 && !fracPart.All(char.IsDigit)))
            {
                return false;
            }

            if (intPart.Length > 1 && intPart[0] == '0')
            {
                return false; // 前导零："00123" 不是数字，而是代码
            }

            if (dotIndex < 0)
            {
                if (!long.TryParse(trimmed, NumberStyles.Integer | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var asLong))
                {
                    return false; // 超出 long 范围：比这更大的 bigint 更放不进 double
                }
                if (asLong < -9007199254740991L || asLong > 9007199254740991L) // -(2^53-1) .. 2^53-1
                {
                    return false;
                }

                formatted = trimmed;
                decimalPlaces = 0;
                return true;
            }

            if (!decimal.TryParse(trimmed, NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
            {
                return false;
            }

            var significantIntDigits = intPart.TrimStart('0');
            if (significantIntDigits.Length == 0)
            {
                significantIntDigits = "0";
            }
            var significantDigitCount = significantIntDigits.Length + fracPart.Length;
            if (significantDigitCount > 15)
            {
                return false;
            }

            formatted = trimmed;
            decimalPlaces = fracPart.Length;
            return true;
        }

        private static readonly Regex FractionSecondsPattern = new Regex(@"\.(\d+)", RegexOptions.Compiled);

        /// <summary>
        /// 尝试将 DateTime2 列的单元格归类为 SpreadsheetML 的 <c>DateTime</c>：
        /// 秒的小数部分最多 3 位，日期自 1900-01-01 起，且不能是纯时间值
        /// （SpreadsheetML 没有专门的 "time" 类型）。若其中任一条件不满足，该单元格退化为
        /// <c>String</c>，保留原始文本。
        /// </summary>
        private static bool TryFormatDateTimeCell(string raw, out string formatted, out bool isDateOnly)
        {
            formatted = null;
            isDateOnly = false;

            // 纯时间值（"10:20:30"、"10:20:30.1234567"）：没有日期分隔符，
            // 予以舍弃 -> String，以免凭空为其编造一个日期。
            if (raw.IndexOf(':') >= 0 && raw.IndexOfAny(new[] { '-', '/' }) < 0)
            {
                return false;
            }

            if (!System.DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                return false;
            }

            if (parsed.Year < 1900)
            {
                return false; // 超出 Excel 日期序列系统的范围
            }

            var fractionDigits = 0;
            var match = FractionSecondsPattern.Match(raw);
            if (match.Success)
            {
                fractionDigits = match.Groups[1].Value.Length;
                if (fractionDigits > 3)
                {
                    return false; // datetime2(4..7)：静默截断是不可接受的
                }
            }

            isDateOnly = raw.IndexOf(':') < 0;

            var baseText = parsed.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            formatted = fractionDigits > 0
                ? baseText + "." + parsed.ToString("fff", CultureInfo.InvariantCulture).Substring(0, fractionDigits)
                : baseText;
            return true;
        }

        private static bool IsNullText(string value) => value == null || value == ValuesScriptBuilder.NullLiteral;

        private static string SanitizeWorksheetName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return DefaultWorksheetName;
            }

            var invalid = new[] { ':', '\\', '/', '?', '*', '[', ']' };
            var cleaned = new string(name.Where(ch => Array.IndexOf(invalid, ch) < 0).ToArray());
            if (cleaned.Length == 0)
            {
                cleaned = DefaultWorksheetName;
            }
            return cleaned.Length > 31 ? cleaned.Substring(0, 31) : cleaned;
        }

        /// <summary>
        /// 转义 XML 实体，并移除 XML 1.0 中非法的控制字符
        /// （保留 tab/CR/LF）。
        /// </summary>
        private static string XmlEscape(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "";
            }

            var sb = new StringBuilder(value.Length);
            foreach (var ch in value)
            {
                if (char.IsControl(ch) && ch != '\t' && ch != '\n' && ch != '\r')
                {
                    continue;
                }
                switch (ch)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    default: sb.Append(ch); break;
                }
            }
            return sb.ToString();
        }
    }
}

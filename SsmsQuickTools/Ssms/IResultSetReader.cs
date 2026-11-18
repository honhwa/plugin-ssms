using System.Collections.Generic;

namespace SsmsQuickTools.Ssms
{
    /// <summary>
    /// 从 SSMS 网格读取的结果：列名和以文本表示的行，与网格显示的内容一致
    /// （不含 SQL 类型——类型稍后由 ValuesScriptBuilder 推断）。
    /// </summary>
    public sealed class ResultSetData
    {
        public IReadOnlyList<string> Columns { get; }
        public IReadOnlyList<string[]> Rows { get; }

        /// <summary>
        /// 若这些数据来自网格中显式选择的单元格（而非整个网格）则为 true。
        /// <see cref="ClipboardTsvReader"/> 无法确定这一点，始终报告 false。
        /// 供要求显式选择的命令使用，例如"将所选内容复制为 XML Spreadsheet"。
        /// </summary>
        public bool HasSelection { get; }

        public ResultSetData(IReadOnlyList<string> columns, IReadOnlyList<string[]> rows, bool hasSelection = false)
        {
            Columns = columns;
            Rows = rows;
            HasSelection = hasSelection;
        }
    }

    /// <summary>
    /// "将结果复制为 SELECT 脚本"的数据源。有两种实现：
    /// <see cref="GridReader"/>（主要实现，直接读取活动网格）和
    /// <see cref="ClipboardTsvReader"/>（手动回退，当用户用 Ctrl+C 复制了网格时）。
    /// </summary>
    public interface IResultSetReader
    {
        /// <summary>
        /// 尝试读取结果。若此数据源无法获取数据则返回 null
        /// （对于可预期的错误不会抛出异常，以便串联回退方案）。
        /// </summary>
        ResultSetData TryRead(out string failureReason);
    }
}

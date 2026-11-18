using System;
using System.ComponentModel.Design;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Microsoft.VisualStudio.Shell;
using SsmsQuickTools.Ssms;

namespace SsmsQuickTools.Features.CopyXmlSpreadsheet
{
    /// <summary>
    /// "将所选内容复制为 XML Spreadsheet"命令：读取活动网格中的选中内容
    /// （不使用剪贴板回退：需要显式选择，见 docs/PLAN.md M4），用 <see cref="XmlSpreadsheetBuilder"/>
    /// 生成文档，并以 Excel 原生格式 "XML Spreadsheet" 放入剪贴板，
    /// 同时为其他目标提供 TSV 回退。
    /// </summary>
    public sealed class CopyXmlSpreadsheetCommand
    {
        private const int RowLimitWithoutConfirmation = 1000;

        private readonly AsyncPackage _package;
        private readonly OleMenuCommandService _commandService;

        public CopyXmlSpreadsheetCommand(AsyncPackage package, OleMenuCommandService commandService)
        {
            _package = package;
            _commandService = commandService;
        }

        public void Register()
        {
            var commandId = new CommandID(PackageGuids.QuickToolsCmdSet, (int)PkgCmdId.CopyXmlSpreadsheetCommand);
            var command = new OleMenuCommand(Execute, commandId);
            _commandService.AddCommand(command);
        }

        private void Execute(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var data = new GridReader().TryRead(out var reason);
            if (data == null)
            {
                MessageBox.Show(reason, "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!data.HasSelection)
            {
                MessageBox.Show(
                    "使用此命令前，请先在结果网格中选择单元格。",
                    "SSMS Quick Tools",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            if (data.Rows.Count > RowLimitWithoutConfirmation)
            {
                var confirm = MessageBox.Show(
                    $"所选内容共 {data.Rows.Count} 行。生成 XML Spreadsheet 可能较慢并产生较大的文本。是否继续？",
                    "SSMS Quick Tools",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (confirm != DialogResult.Yes)
                {
                    return;
                }
            }

            string xml;
            try
            {
                xml = XmlSpreadsheetBuilder.Build(data.Columns, data.Rows);
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法生成 XML Spreadsheet: " + ex.Message, "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            try
            {
                ClipboardDataObject.SetXmlSpreadsheetAndText(xml, BuildTsvFallback(data));
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法复制到剪贴板: " + ex.Message, "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// 简单的 TSV（表头 + 以制表符分隔的行），供无法识别 "XML Spreadsheet" 的目标
        /// （记事本、文本编辑器）使用。
        /// </summary>
        private static string BuildTsvFallback(ResultSetData data)
        {
            var sb = new StringBuilder();
            sb.AppendLine(string.Join("\t", data.Columns));
            foreach (var row in data.Rows)
            {
                sb.AppendLine(string.Join("\t", row.Select(v => v ?? "")));
            }
            return sb.ToString();
        }
    }
}

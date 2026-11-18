using System;
using System.ComponentModel.Design;
using System.Windows.Forms;
using Microsoft.VisualStudio.Shell;
using SsmsQuickTools.Ssms;

namespace SsmsQuickTools.Features.ScriptData
{
    /// <summary>
    /// "将结果复制为 SELECT 脚本"命令：读取活动网格（或作为回退的剪贴板），
    /// 用 <see cref="ValuesScriptBuilder"/> 生成脚本，并放入剪贴板，可直接粘贴执行。
    /// </summary>
    public sealed class ScriptDataCommand
    {
        private const int RowLimitWithoutConfirmation = 1000;

        private readonly AsyncPackage _package;
        private readonly OleMenuCommandService _commandService;

        public ScriptDataCommand(AsyncPackage package, OleMenuCommandService commandService)
        {
            _package = package;
            _commandService = commandService;
        }

        public void Register()
        {
            var commandId = new CommandID(PackageGuids.QuickToolsCmdSet, (int)PkgCmdId.ScriptDataCommand);
            var command = new OleMenuCommand(Execute, commandId);
            _commandService.AddCommand(command);
        }

        private void Execute(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var data = TryReadResultSet(out var reason);
            if (data == null)
            {
                MessageBox.Show(reason, "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (data.Rows.Count > RowLimitWithoutConfirmation)
            {
                var confirm = MessageBox.Show(
                    $"结果共有 {data.Rows.Count} 行。生成脚本可能较慢并产生较大的文本。是否继续？",
                    "SSMS Quick Tools",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (confirm != DialogResult.Yes)
                {
                    return;
                }
            }

            string script;
            try
            {
                script = ValuesScriptBuilder.Build(data.Columns, data.Rows);
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法生成脚本: " + ex.Message, "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            try
            {
                Clipboard.SetText(script, TextDataFormat.UnicodeText);
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法复制到剪贴板: " + ex.Message, "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
        }

        private static ResultSetData TryReadResultSet(out string reason)
        {
            var gridResult = new GridReader().TryRead(out var gridFailure);
            if (gridResult != null)
            {
                reason = null;
                return gridResult;
            }

            var clipboardResult = new ClipboardTsvReader().TryRead(out var clipboardFailure);
            if (clipboardResult != null)
            {
                reason = null;
                return clipboardResult;
            }

            reason = gridFailure + Environment.NewLine + clipboardFailure;
            return null;
        }
    }
}

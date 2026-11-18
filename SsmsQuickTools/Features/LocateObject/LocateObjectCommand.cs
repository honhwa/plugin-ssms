using System;
using System.ComponentModel.Design;
using System.Windows.Forms;
using Microsoft.VisualStudio.Shell;
using SsmsQuickTools.Features.ScriptObject;
using SsmsQuickTools.Ssms;

namespace SsmsQuickTools.Features.LocateObject
{
    /// <summary>
    /// Quick Tools &gt; Query 菜单："在对象资源管理器中定位"，针对所选对象名称
    /// （或光标下的单词）。文本来源与解析方式与 ScriptObjectCommands 相同（spec 01）。
    /// </summary>
    public sealed class LocateObjectCommand
    {
        private readonly AsyncPackage _package;
        private readonly OleMenuCommandService _commandService;

        public LocateObjectCommand(AsyncPackage package, OleMenuCommandService commandService)
        {
            _package = package;
            _commandService = commandService;
        }

        public void Register()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var commandId = new CommandID(PackageGuids.QuickToolsCmdSet, (int)PkgCmdId.LocateObjectCommand);
            var command = new OleMenuCommand(Execute, commandId);
            command.BeforeQueryStatus += OnBeforeQueryStatus;
            _commandService.AddCommand(command);
        }

        private void OnBeforeQueryStatus(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (!(sender is OleMenuCommand command))
            {
                return;
            }

            // 与 Script CREATE/ALTER 的判断标准相同：仅当存在已连接的查询窗口，
            // 且能从活动文本中读取到候选对象名称时可见。不在每次打开菜单时
            // 检查对象是否存在于树中，以免每次打开都访问 Object Explorer（可能触发节点展开）。
            var connectionInfo = SsmsHost.GetActiveConnectionInfo();
            var candidateText = GetCandidateText();
            var parsed = ObjectNameParser.Parse(candidateText);

            command.Visible = connectionInfo != null && parsed != null;
            command.Enabled = command.Visible;
        }

        private void Execute(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var connectionInfo = SsmsHost.GetActiveConnectionInfo();
            if (connectionInfo == null)
            {
                MessageBox.Show("没有已连接的查询窗口。", "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var candidateText = GetCandidateText();
            var parsed = ObjectNameParser.Parse(candidateText);
            if (parsed == null)
            {
                MessageBox.Show("请选择对象名称（或将光标置于对象名称上）。", "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // 不搜索活动连接以外的服务器/数据库：若对象以某个在 Object Explorer 中未展开节点的
            // 数据库名限定，则按同样的"未找到"流程处理（spec 01，自动连接不在范围内）。
            var database = parsed.Database ?? connectionInfo.AdvancedOptions["DATABASE"];

            SsmsHost.LocateObjectInObjectExplorer(connectionInfo, database, parsed.Schema, parsed.Name, reason =>
            {
                MessageBox.Show(
                    "在 Object Explorer 树中未找到 \"" + parsed.QuotedSchemaQualifiedName + "\"。\n\n" + reason,
                    "SSMS Quick Tools",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            });
        }

        /// <summary>
        /// 编辑器中选中的文本，或（无选中内容时）光标下的单词。
        /// </summary>
        private static string GetCandidateText()
        {
            var selected = SsmsHost.GetActiveSelectedText();
            return string.IsNullOrWhiteSpace(selected) ? SsmsHost.GetWordUnderCursor() : selected;
        }
    }
}

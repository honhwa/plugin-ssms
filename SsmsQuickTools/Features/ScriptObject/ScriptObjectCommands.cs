using System;
using System.ComponentModel.Design;
using System.Windows.Forms;
using Microsoft.VisualStudio.Shell;
using SsmsQuickTools.Ssms;

namespace SsmsQuickTools.Features.ScriptObject
{
    /// <summary>
    /// 编辑器上下文菜单：针对所选对象名称（或光标下的单词）的"生成 CREATE" / "生成 ALTER"。
    /// </summary>
    public sealed class ScriptObjectCommands
    {
        private readonly AsyncPackage _package;
        private readonly OleMenuCommandService _commandService;

        public ScriptObjectCommands(AsyncPackage package, OleMenuCommandService commandService)
        {
            _package = package;
            _commandService = commandService;
        }

        public void Register()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            AddCommand(PkgCmdId.GenerateCreateCommand, (s, e) => Execute(wantAlter: false));
            AddCommand(PkgCmdId.GenerateAlterCommand, (s, e) => Execute(wantAlter: true));
        }

        private void AddCommand(uint id, EventHandler handler)
        {
            var commandId = new CommandID(PackageGuids.EditorContextCmdSet, (int)id);
            var command = new OleMenuCommand(handler, commandId);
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

            // 仅当存在已连接的查询窗口，且能从活动文本中读取到对象名称时可见。
            // 对象是否存在（以及是否支持 ALTER，例如表不支持）的检查在真正执行时才做，
            // 以免每次打开上下文菜单都访问数据库。
            // 仅当存在已连接的查询窗口，且能从活动文本中读取到对象名称时可见。
            // 对象是否存在（以及是否支持 ALTER，例如表不支持）的检查在真正执行时才做，
            // 以免每次打开上下文菜单都访问数据库。
            var connectionInfo = SsmsHost.GetActiveConnectionInfo();
            var candidateText = GetCandidateText();
            var parsed = ObjectNameParser.Parse(candidateText);

            command.Visible = connectionInfo != null && parsed != null;
            command.Enabled = command.Visible;
        }

        private void Execute(bool wantAlter)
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

            var database = parsed.Database ?? connectionInfo.AdvancedOptions["DATABASE"];
            string connectionString;
            try
            {
                connectionString = SsmsHost.BuildConnectionString(connectionInfo, database);
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法准备连接: " + ex.Message, "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var result = wantAlter
                ? ObjectScripter.GenerateAlter(parsed, connectionString, out var error)
                : ObjectScripter.GenerateCreate(parsed, connectionString, out error);

            if (result == null)
            {
                MessageBox.Show(error, "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                Clipboard.SetText(result.Sql, TextDataFormat.UnicodeText);
            }
            catch (Exception)
            {
                // 若剪贴板被其他进程占用，不阻断流程
            }

            SsmsHost.OpenNewScriptWindow(result.Sql, connectionInfo, null);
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

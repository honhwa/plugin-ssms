using System;
using System.ComponentModel.Design;
using System.Windows.Forms;
using Microsoft.VisualStudio.Shell;
using SsmsQuickTools.Ssms;

namespace SsmsQuickTools.Features.AutoReplacement
{
    /// <summary>
    /// Quick Tools 菜单中的手动"展开 token"命令，带键盘快捷键。计划 C
    /// (docs/PLAN.md:309-313)：即使 Enter 命令过滤器在某个未来版本的 SSMS 中无法挂钩，也提供此功能。
    /// 执行与 AutoReplacementCommandFilter 相同的逻辑，但作用于活动视图而非"其自身"视图。
    /// </summary>
    public sealed class ExpandTokenCommand
    {
        private readonly AsyncPackage _package;
        private readonly OleMenuCommandService _commandService;
        private readonly AutoReplacementCatalog _catalog;

        public ExpandTokenCommand(AsyncPackage package, OleMenuCommandService commandService, AutoReplacementCatalog catalog)
        {
            _package = package;
            _commandService = commandService;
            _catalog = catalog;
        }

        public void Register()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var commandId = new CommandID(PackageGuids.QuickToolsCmdSet, (int)PkgCmdId.ExpandTokenCommand);
            var command = new OleMenuCommand(OnExpandToken, commandId);
            _commandService.AddCommand(command);
        }

        private void OnExpandToken(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var view = SsmsHost.GetActiveTextView();
            if (view == null)
            {
                return;
            }

            if (!TextViewEditor.TryGetLineTextToCaret(view, out var caretLine, out var caretColumn, out var linePrefix))
            {
                return;
            }

            var token = TokenScanner.ExtractTokenBeforeCaret(linePrefix);
            if (token == null)
            {
                MessageBox.Show("光标前没有 token。", "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var entry = _catalog.FindByToken(token.Text);
            if (entry == null)
            {
                MessageBox.Show($"'{token.Text}' 不是 autoreplacement.xml 中配置的 token。", "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var textUpToCaret = TextViewEditor.GetTextFromStartToCaret(view, caretLine, caretColumn);
            if (SqlContextScanner.IsInsideLiteralOrComment(textUpToCaret))
            {
                MessageBox.Show("光标位于字符串或注释内。", "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var expansion = AutoReplacementExpander.Build(entry);

            TextViewEditor.ReplaceSpan(view, caretLine, token.StartColumn, caretLine, token.EndColumn, expansion.Text);
            TextViewEditor.PlaceCaret(view, caretLine, token.StartColumn, expansion.Text, expansion.CaretOffset, expansion.SelectAll);
        }
    }
}

using System;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.TextManager.Interop;
using SsmsQuickTools.Ssms;

namespace SsmsQuickTools.Features.AutoReplacement
{
    /// <summary>
    /// 按查询窗口过滤命令：拦截 Enter (VSStd2K.RETURN)，若光标紧邻的单词是字符串/注释之外的
    /// 已配置 token，则将其展开，而不插入换行符。其他任何情况或任何错误，
    /// 都始终委托给命令链中的下一个 target。
    /// </summary>
    internal sealed class AutoReplacementCommandFilter : IOleCommandTarget
    {
        private readonly IVsTextView _view;
        private readonly AutoReplacementCatalog _catalog;
        private IOleCommandTarget _next;

        private AutoReplacementCommandFilter(IVsTextView view, AutoReplacementCatalog catalog)
        {
            _view = view;
            _catalog = catalog;
        }

        public static AutoReplacementCommandFilter Attach(IVsTextView view, AutoReplacementCatalog catalog)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var filter = new AutoReplacementCommandFilter(view, catalog);
            if (ErrorHandler.Failed(view.AddCommandFilter(filter, out var next)))
            {
                return null;
            }

            filter._next = next;
            return filter;
        }

        public void Detach()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _view.RemoveCommandFilter(this);
        }

        public int QueryStatus(ref Guid pguidCmdGroup, uint cCmds, OLECMD[] prgCmds, IntPtr pCmdText)
        {
            return _next?.QueryStatus(ref pguidCmdGroup, cCmds, prgCmds, pCmdText)
                ?? (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
        }

        public int Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (pguidCmdGroup == VSConstants.VSStd2K && nCmdID == (uint)VSConstants.VSStd2KCmdID.RETURN)
            {
                try
                {
                    if (TryExpand())
                    {
                        return VSConstants.S_OK;
                    }
                }
                catch
                {
                    // 此处的任何失败都不应破坏编辑器的 Enter 行为：仍然照常委托。
                }
            }

            return _next?.Exec(ref pguidCmdGroup, nCmdID, nCmdexecopt, pvaIn, pvaOut)
                ?? (int)Microsoft.VisualStudio.OLE.Interop.Constants.OLECMDERR_E_NOTSUPPORTED;
        }

        private bool TryExpand()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (!TextViewEditor.TryGetLineTextToCaret(_view, out var caretLine, out var caretColumn, out var linePrefix))
            {
                return false;
            }

            var token = TokenScanner.ExtractTokenBeforeCaret(linePrefix);
            if (token == null)
            {
                return false;
            }

            var entry = _catalog.FindByToken(token.Text);
            if (entry == null)
            {
                return false;
            }

            var textUpToCaret = TextViewEditor.GetTextFromStartToCaret(_view, caretLine, caretColumn);
            if (SqlContextScanner.IsInsideLiteralOrComment(textUpToCaret))
            {
                return false;
            }

            var expansion = AutoReplacementExpander.Build(entry);

            TextViewEditor.ReplaceSpan(_view, caretLine, token.StartColumn, caretLine, token.EndColumn, expansion.Text);
            TextViewEditor.PlaceCaret(_view, caretLine, token.StartColumn, expansion.Text, expansion.CaretOffset, expansion.SelectAll);

            return true;
        }
    }
}

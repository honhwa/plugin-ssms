using System;
using System.Windows.Forms;
using Microsoft.SqlServer.Management.UI.Grid;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace SsmsQuickTools.Ssms
{
    /// <summary>
    /// 使用公共接口 <see cref="IGridControl"/> (Microsoft.SqlServer.GridControl.dll) 读取
    /// SSMS 中活动的结果网格，该接口也是 SSMS 自身"复制"/"带标题复制"所使用的接口。
    /// 仅在*查找*网格实例时借助 WinForms 控件搜索（在不同版本间较脆弱）；
    /// 找到之后，所有数据访问都通过公共接口进行，而非通过反射访问内部字段。
    /// </summary>
    public sealed class GridReader : IResultSetReader
    {
        public ResultSetData TryRead(out string failureReason)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            IVsWindowFrame frame;
            try
            {
                frame = GetActiveWindowFrame();
            }
            catch (Exception ex)
            {
                failureReason = "无法获取活动窗口: " + ex.Message;
                return null;
            }

            if (frame == null)
            {
                failureReason = "没有活动的结果窗口。";
                return null;
            }

            Control root;
            try
            {
                root = GetFrameControl(frame);
            }
            catch (Exception ex)
            {
                failureReason = "无法访问活动窗口的控件: " + ex.Message;
                return null;
            }

            if (root == null)
            {
                failureReason = "活动窗口未提供可访问的 UI 控件。";
                return null;
            }

            var grid = FindGridControl(root);
            if (grid == null)
            {
                failureReason = "在活动窗口中未找到结果网格。使用此命令前，请先执行查询并单击结果网格。";
                return null;
            }

            try
            {
                var hasSelection = grid.SelectedCells != null && grid.SelectedCells.Count > 0;
                var dataObject = grid.GetDataObject(hasSelection, true);
                var text = dataObject?.GetData(DataFormats.UnicodeText) as string
                           ?? dataObject?.GetData(DataFormats.Text) as string;

                if (string.IsNullOrWhiteSpace(text))
                {
                    failureReason = "网格未返回数据（是否为空？）。";
                    return null;
                }

                var parsed = TsvParser.Parse(text);
                if (parsed.Columns.Count == 0 || parsed.Rows.Count == 0)
                {
                    failureReason = "网格中没有可导出的行。";
                    return null;
                }

                failureReason = null;
                return new ResultSetData(parsed.Columns, parsed.Rows, hasSelection);
            }
            catch (Exception ex)
            {
                failureReason = "读取网格时出错: " + ex.Message;
                return null;
            }
        }

        private static IVsWindowFrame GetActiveWindowFrame()
        {
            var monitorSelection = ServiceProvider.GlobalProvider.GetService(typeof(SVsShellMonitorSelection)) as IVsMonitorSelection;
            if (monitorSelection == null)
            {
                return null;
            }

            monitorSelection.GetCurrentElementValue((uint)VSConstants.VSSELELEMID.SEID_WindowFrame, out var frameObj);
            return frameObj as IVsWindowFrame;
        }

        private static Control GetFrameControl(IVsWindowFrame frame)
        {
            // VSFPROPID_DocView 是文档视图对象。SSMS 的查询窗口（编辑器 + 结果网格）是经典 WinForms，
            // 因此该对象直接就是一个 Control（不同于 VS 的现代文本编辑器，后者公开的是 COM 对象）。
            if (ErrorHandler.Succeeded(frame.GetProperty((int)__VSFPROPID.VSFPROPID_DocView, out var docView)) && docView is Control docViewControl)
            {
                return docViewControl;
            }

            return null;
        }

        /// <summary>
        /// 遍历 WinForms 控件树，查找实现了 IGridControl 的控件。
        /// 若存在多个（多个结果集位于不同选项卡中），优先选择获得焦点的那个。
        /// </summary>
        private static IGridControl FindGridControl(Control root)
        {
            IGridControl found = null;
            IGridControl focused = null;
            var stack = new System.Collections.Generic.Stack<Control>();
            stack.Push(root);

            while (stack.Count > 0)
            {
                var current = stack.Pop();

                if (current is IGridControl gridControl)
                {
                    if (found == null)
                    {
                        found = gridControl;
                    }
                    if (current.ContainsFocus)
                    {
                        focused = gridControl;
                    }
                }

                foreach (Control child in current.Controls)
                {
                    stack.Push(child);
                }
            }

            return focused ?? found;
        }
    }
}

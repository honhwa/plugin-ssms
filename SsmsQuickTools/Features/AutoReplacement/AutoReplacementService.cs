using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;
using SsmsQuickTools.Ssms;

namespace SsmsQuickTools.Features.AutoReplacement
{
    /// <summary>
    /// Auto Replacement 挂钩的生命周期：启动时挂钩当前活动的文本视图，
    /// 以及之后 SSMS 注册的每个新视图 (IVsTextManagerEvents)，以幂等方式为每个视图分配一个
    /// <see cref="AutoReplacementCommandFilter"/>。
    /// </summary>
    public sealed class AutoReplacementService : IVsTextManagerEvents, IDisposable
    {
        private readonly AutoReplacementCatalog _catalog;
        private readonly ConditionalWeakTable<IVsTextView, AutoReplacementCommandFilter> _filters
            = new ConditionalWeakTable<IVsTextView, AutoReplacementCommandFilter>();

        private IConnectionPoint _connectionPoint;
        private int _cookie;

        // 第一个出现的文本视图（启动时，或第一个 OnRegisterView）的 language service GUID。
        // 在 SSMS 安装中，实际上这始终是 T-SQL 查询窗口：这是 SSMS 自行打开的唯一一种文本编辑器。
        // 不硬编码 T-SQL language service 的 GUID（它既不是文档化的值，在 SSMS 各版本之间也不稳定）；
        // 只学习一次，之后用于避免挂钩到其他扩展/工具窗口的文本编辑器。
        private Guid? _sqlLanguageServiceId;

        public AutoReplacementService(AutoReplacementCatalog catalog)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            _catalog = catalog;

            AttachActiveView();
            Subscribe();
        }

        private void AttachActiveView()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var view = SsmsHost.GetActiveTextView();
            if (view != null)
            {
                EnsureAttached(view);
            }
        }

        private void Subscribe()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var textManager = ServiceProvider.GlobalProvider.GetService(typeof(SVsTextManager)) as IVsTextManager;
            if (!(textManager is IConnectionPointContainer container))
            {
                return;
            }

            var eventsGuid = typeof(IVsTextManagerEvents).GUID;
            container.FindConnectionPoint(ref eventsGuid, out _connectionPoint);
            _connectionPoint?.Advise(this, out _cookie);
        }

        private void EnsureAttached(IVsTextView view)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (_filters.TryGetValue(view, out _))
            {
                return;
            }

            if (!IsSqlEditorBuffer(view))
            {
                return;
            }

            var filter = AutoReplacementCommandFilter.Attach(view, _catalog);
            if (filter != null)
            {
                _filters.Add(view, filter);
            }
        }

        /// <summary>
        /// 若 <paramref name="view"/> 是 T-SQL 查询窗口则返回 True，以避免挂钩到
        /// 其他扩展的文本编辑器或带有缓冲区的其他工具窗口。
        /// 参见 <see cref="_sqlLanguageServiceId"/> 的注释：第一个出现的视图设定参考 GUID；
        /// 若尚无参考值，则假定为是（SSMS 启动时已打开一个查询窗口），并由该视图确定参考 GUID。
        /// </summary>
        private bool IsSqlEditorBuffer(IVsTextView view)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (!TryGetLanguageServiceId(view, out var languageServiceId))
            {
                // 无法读取 language service：仅在尚无参考值时（启动阶段）挂钩，
                // 以免该功能永远无法挂钩。
                return _sqlLanguageServiceId == null;
            }

            if (_sqlLanguageServiceId == null)
            {
                _sqlLanguageServiceId = languageServiceId;
                return true;
            }

            return languageServiceId == _sqlLanguageServiceId.Value;
        }

        private static bool TryGetLanguageServiceId(IVsTextView view, out Guid languageServiceId)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            languageServiceId = Guid.Empty;

            if (ErrorHandler.Failed(view.GetBuffer(out var buffer)) || !(buffer is IVsTextLines textLines))
            {
                return false;
            }

            return ErrorHandler.Succeeded(textLines.GetLanguageServiceID(out languageServiceId));
        }

        public void OnRegisterView(IVsTextView pView)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (pView != null)
            {
                EnsureAttached(pView);
            }
        }

        public void OnUnregisterView(IVsTextView pView)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (pView != null && _filters.TryGetValue(pView, out var filter))
            {
                filter.Detach();
                _filters.Remove(pView);
            }
        }

        public void OnUserPreferencesChanged(VIEWPREFERENCES[] pViewPrefs, FRAMEPREFERENCES[] pFramePrefs,
            LANGPREFERENCES[] pLangPrefs, FONTCOLORPREFERENCES[] pColorPrefs)
        {
            // 不适用：Auto Replacement 不依赖视图首选项。
        }

        public void OnRegisterMarkerType(int iMarkerType)
        {
            // 不适用：Auto Replacement 不注册文本标记类型。
        }

        public void Dispose()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (_connectionPoint != null)
            {
                try
                {
                    _connectionPoint.Unadvise(_cookie);
                }
                catch (COMException)
                {
                }
            }
        }
    }
}

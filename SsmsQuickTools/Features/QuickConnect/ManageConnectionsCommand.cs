using System;
using System.ComponentModel.Design;
using System.Diagnostics;
using System.Windows.Forms;
using Microsoft.VisualStudio.Shell;

namespace SsmsQuickTools.Features.QuickConnect
{
    /// <summary>
    /// Quick Tools 菜单中的"管理快速连接..."命令：打开连接管理器
    /// （对 connections.json 进行添加/编辑/删除）。
    /// </summary>
    public sealed class ManageConnectionsCommand
    {
        private readonly AsyncPackage _package;
        private readonly OleMenuCommandService _commandService;
        private readonly ConnectionCatalog _catalog;

        public ManageConnectionsCommand(AsyncPackage package, OleMenuCommandService commandService, ConnectionCatalog catalog)
        {
            _package = package;
            _commandService = commandService;
            _catalog = catalog;
        }

        public void Register()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var commandId = new CommandID(PackageGuids.QuickToolsCmdSet, (int)PkgCmdId.ManageConnectionsCommand);
            _commandService.AddCommand(new OleMenuCommand(OnExecute, commandId));
        }

        private void OnExecute(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            // 若没有所有者窗口，ShowDialog 相对 SSMS 窗口将不是模态的，可能显示在后面；
            // 因此使用进程 (Ssms.exe) 的 HWND 作为所有者窗口。
            var owner = MainWindowHandleWrapper.TryCreate();
            using (var dialog = new ManageConnectionsDialog(_catalog))
            {
                if (owner != null)
                {
                    dialog.ShowDialog(owner);
                }
                else
                {
                    dialog.ShowDialog();
                }
            }
        }

        private sealed class MainWindowHandleWrapper : IWin32Window
        {
            private MainWindowHandleWrapper(IntPtr handle)
            {
                Handle = handle;
            }

            public IntPtr Handle { get; }

            public static IWin32Window TryCreate()
            {
                var handle = Process.GetCurrentProcess().MainWindowHandle;
                return handle == IntPtr.Zero ? null : new MainWindowHandleWrapper(handle);
            }
        }
    }
}

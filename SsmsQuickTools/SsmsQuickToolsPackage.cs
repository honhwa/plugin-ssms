using System;
using System.ComponentModel.Design;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using SsmsQuickTools.Features.About;
using SsmsQuickTools.Features.AutoReplacement;
using SsmsQuickTools.Features.CommaList;
using SsmsQuickTools.Features.CopyXmlSpreadsheet;
using SsmsQuickTools.Features.LocateObject;
using SsmsQuickTools.Features.QuickConnect;
using SsmsQuickTools.Features.ScriptData;
using SsmsQuickTools.Features.ScriptObject;
using Task = System.Threading.Tasks.Task;

namespace SsmsQuickTools
{
    /// <summary>
    /// 主包。SSMS 从未打开解决方案，因此加载由 NoSolution 上下文触发
    /// （在 SSMS 中相当于"始终"），而非由某个命令触发。
    /// </summary>
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [Guid(PackageGuids.PackageString)]
    [ProvideAutoLoad(VSConstants.UICONTEXT.NoSolution_string, PackageAutoLoadFlags.BackgroundLoad)]
    [ProvideMenuResource("Menus.ctmenu", 1)]
    public sealed class SsmsQuickToolsPackage : AsyncPackage
    {
        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);

            var commandService = await GetServiceAsync(typeof(IMenuCommandService)) as OleMenuCommandService;
            if (commandService == null)
            {
                // 没有命令服务时无事可初始化；仍照常注册，
                // 以免导致整个包的加载失败。
                return;
            }

            var catalog = new ConnectionCatalog();
            new QuickConnectCommands(this, commandService, catalog).Register();
            new ManageConnectionsCommand(this, commandService, catalog).Register();
            new ScriptDataCommand(this, commandService).Register();
            new ScriptObjectCommands(this, commandService).Register();
            new CopyXmlSpreadsheetCommand(this, commandService).Register();
            new LocateObjectCommand(this, commandService).Register();
            new CopyCommaListCommand(this, commandService).Register();

            var autoReplacementCatalog = new AutoReplacementCatalog();
            new AutoReplacementService(autoReplacementCatalog);
            new ExpandTokenCommand(this, commandService, autoReplacementCatalog).Register();

            new AboutCommand(this, commandService).Register();
        }
    }
}

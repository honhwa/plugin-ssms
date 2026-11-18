using System;
using System.ComponentModel.Design;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace SsmsQuickTools.Features.About
{
    /// <summary>
    /// Quick Tools 菜单中的"About（关于）"命令：显示版本和构建日期（BuildInfo.g.cs，
    /// 在 SsmsQuickTools.csproj 中由 source.extension.vsixmanifest 生成）以及作者。
    /// 用于在针对 SSMS 的手动测试周期中确认安装的是哪个 .vsix。
    /// </summary>
    public sealed class AboutCommand
    {
        private readonly AsyncPackage _package;
        private readonly OleMenuCommandService _commandService;

        public AboutCommand(AsyncPackage package, OleMenuCommandService commandService)
        {
            _package = package;
            _commandService = commandService;
        }

        public void Register()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var commandId = new CommandID(PackageGuids.QuickToolsCmdSet, (int)PkgCmdId.AboutCommand);
            var command = new OleMenuCommand(OnAbout, commandId);
            _commandService.AddCommand(command);
        }

        private void OnAbout(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var text = "构建版本: " + BuildInfo.Version + Environment.NewLine
                     + "构建日期: " + BuildInfo.Date + Environment.NewLine
                     + "作者: Jose Blando";

            VsShellUtilities.ShowMessageBox(
                _package,
                text,
                "SsmsQuickTools",
                OLEMSGICON.OLEMSGICON_INFO,
                OLEMSGBUTTON.OLEMSGBUTTON_OK,
                OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
        }
    }
}

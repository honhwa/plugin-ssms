using System;
using System.ComponentModel.Design;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.VisualStudio.Shell;
using SsmsQuickTools.Ssms;

namespace SsmsQuickTools.Features.QuickConnect
{
    /// <summary>
    /// 工具栏中的"快速连接"下拉框。选择某个连接后，重新连接活动查询窗口
    /// （切换连接并对 connections.json 中指定的数据库执行 USE）。
    /// 支持 Windows 和 SQL Server 身份验证；当 SQL 条目没有可用密码时
    /// （从未保存过，或 DPAPI 密文无法解密），连接前会要求输入。
    /// </summary>
    public sealed class QuickConnectCommands
    {
        private readonly AsyncPackage _package;
        private readonly OleMenuCommandService _commandService;
        private readonly ConnectionCatalog _catalog;

        private string _selectedConnectionName;

        public QuickConnectCommands(AsyncPackage package, OleMenuCommandService commandService, ConnectionCatalog catalog)
        {
            _package = package;
            _commandService = commandService;
            _catalog = catalog;
        }

        public void Register()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            AddCommand(PkgCmdId.ConnectionCombo, OnConnectionCombo);
            AddCommand(PkgCmdId.ConnectionComboGetList, OnConnectionComboGetList);
        }

        private void AddCommand(uint id, EventHandler handler)
        {
            var commandId = new CommandID(PackageGuids.QuickToolsCmdSet, (int)id);
            var command = new OleMenuCommand(handler, commandId);
            _commandService.AddCommand(command);
        }

        private void OnConnectionCombo(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (!(e is OleMenuCmdEventArgs args))
            {
                return;
            }

            if (args.InValue is string newChoice)
            {
                var connection = _catalog.FindConnection(newChoice);
                if (connection == null)
                {
                    return;
                }

                _selectedConnectionName = connection.Name;
                ConnectToSelection();
                return;
            }

            if (args.OutValue != IntPtr.Zero)
            {
                Marshal.GetNativeVariantForObject(_selectedConnectionName ?? string.Empty, args.OutValue);
            }
        }

        private void OnConnectionComboGetList(object sender, EventArgs e)
        {
            if (!(e is OleMenuCmdEventArgs args) || args.OutValue == IntPtr.Zero)
            {
                return;
            }

            var names = _catalog.Connections.Select(c => c.Name).ToArray();
            Marshal.GetNativeVariantForObject(names, args.OutValue);
        }

        private void ConnectToSelection()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var connection = _catalog.FindConnection(_selectedConnectionName);
            if (connection == null)
            {
                return;
            }

            if (!EnsurePassword(connection))
            {
                return;
            }

            var connectionInfo = QuickConnectionFactory.CreateConnectionInfo(connection);

            // 就地重新连接活动窗口（同一服务器：仅切换数据库；不同服务器：断开后重连）。
            // 仅当 SsmsHost 需要新的 ADO.NET 连接以完成完整重连时才调用 OpenConnection；
            // 此时连接由 SsmsHost 接管（成功则被窗口采纳，失败则被丢弃）。
            var outcome = SsmsHost.TryReconnectActiveWindow(
                connectionInfo,
                connection.Database,
                () => QuickConnectionFactory.Open(connectionInfo, connection.Database),
                out var reason);

            switch (outcome)
            {
                case ReconnectOutcome.DatabaseChanged:
                case ReconnectOutcome.Reconnected:
                    return;

                case ReconnectOutcome.NoQueryWindow:
                    // 没有活动的查询窗口：打开一个新的已连接窗口，使用自有的 ADO.NET 连接
                    // （这种情况下 SsmsHost 没有创建任何连接）。
                    var dbConnection = QuickConnectionFactory.Open(connectionInfo, connection.Database);
                    try
                    {
                        SsmsHost.OpenNewScriptWindow(null, connectionInfo, dbConnection);
                    }
                    catch
                    {
                        dbConnection.Dispose();
                        throw;
                    }

                    return;

                case ReconnectOutcome.Blocked:
                case ReconnectOutcome.Failed:
                    MessageBox.Show(reason, "SSMS Quick Tools", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
            }
        }

        /// <summary>
        /// 确保 SQL 连接在使用前已具备密码。仅当用户取消对话框时返回 false
        /// （此时不会尝试连接）。
        /// </summary>
        private bool EnsurePassword(ConnectionEntry connection)
        {
            if (!connection.NeedsPassword)
            {
                return true;
            }

            using (var dialog = new PasswordPromptDialog(connection))
            {
                if (dialog.ShowDialog() != DialogResult.OK)
                {
                    return false;
                }

                connection.Password = dialog.Password;

                if (dialog.RememberPassword)
                {
                    try
                    {
                        _catalog.AddOrUpdate(connection);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(
                            "无法将密码保存到 connections.json: " + ex.Message,
                            "SSMS Quick Tools",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                    }
                }

                return true;
            }
        }
    }
}

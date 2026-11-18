using System;
using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.SqlServer.Management.Smo.RegSvrEnum;
using SsmsQuickTools.Ssms;

namespace SsmsQuickTools.Features.QuickConnect
{
    /// <summary>
    /// 将 <see cref="ConnectionEntry"/> 转换为 SSMS 所需的一对对象：
    /// <see cref="UIConnectionInfo"/>（用于重新连接窗口）和 ADO.NET 连接
    /// （用于完整重连及"测试连接"）。这是唯一决定身份验证方式以及加密/证书策略的地方，
    /// 以确保管理器的测试与实际连接不会出现分歧。
    /// </summary>
    internal static class QuickConnectionFactory
    {
        // 快速连接的安全性：不强制加密，并验证服务器证书
        // （相当于 SSMS 对话框的默认项 "Optional"/未勾选状态）。
        public static readonly SqlConnectionEncryptOption EncryptOption = SqlConnectionEncryptOption.Optional;
        public const bool TrustServerCertificate = false;

        /// <summary>"测试连接"使用较短的超时：避免因为一个无响应的主机让 UI 卡住 15 秒。</summary>
        private const int TestConnectTimeoutSeconds = 5;

        // 数据库引擎：缺少此 GUID 时，VerifyConnectionInfo (ConnectionDlg.dll) 会以
        // "意外的连接类型"为由拒绝连接。
        private static readonly Guid DatabaseEngineServerType = new Guid("8c91a03d-f9b4-46c0-a305-b5dcc79ff907");

        public static UIConnectionInfo CreateConnectionInfo(ConnectionEntry entry)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }

            var isSql = entry.Authentication == ConnectionAuthentication.SqlServer;

            var connectionInfo = new UIConnectionInfo
            {
                ServerName = entry.Server,
                // 0 = Windows Authentication，1 = SQL Server Authentication。
                AuthenticationType = isSql ? 1 : 0,
                ApplicationName = "SsmsQuickTools",
                ServerType = DatabaseEngineServerType,
            };

            if (isSql)
            {
                connectionInfo.UserName = entry.UserName;
                connectionInfo.Password = entry.Password ?? string.Empty;
            }

            connectionInfo.AdvancedOptions["DATABASE"] = entry.Database;
            // SSMS 会基于这些键构建其自身的连接（脚本编写等）
            // （见 ConnectionDlg.dll 中的 UIConnectionInfoUtil）；缺少它们时会回退为 Mandatory 且不信任
            // 证书，并以"证书链不受信任..."错误失败。
            connectionInfo.AdvancedOptions["ENCRYPT_CONNECTION"] = EncryptOption.ToString();
            connectionInfo.AdvancedOptions["TRUST_SERVER_CERTIFICATE"] = TrustServerCertificate.ToString();

            return connectionInfo;
        }

        /// <summary>
        /// 使用与实际连接相同的策略打开一条新的 ADO.NET 连接。调用方拥有该连接，
        /// 必须负责释放它。
        /// </summary>
        public static IDbConnection Open(UIConnectionInfo connectionInfo, string database)
        {
            var dbConnection = new SqlConnection(BuildConnectionString(connectionInfo, database));
            try
            {
                dbConnection.Open();
                return dbConnection;
            }
            catch
            {
                dbConnection.Dispose();
                throw;
            }
        }

        /// <summary>
        /// 测试连接。失败时抛出异常（由调用方显示消息）；不触碰任何 SSMS 窗口，
        /// 也不会留下未关闭的连接。
        /// </summary>
        public static void Test(ConnectionEntry entry)
        {
            var connectionInfo = CreateConnectionInfo(entry);
            var builder = new SqlConnectionStringBuilder(BuildConnectionString(connectionInfo, entry.Database))
            {
                ConnectTimeout = TestConnectTimeoutSeconds,
            };

            using (var dbConnection = new SqlConnection(builder.ConnectionString))
            {
                dbConnection.Open();
            }
        }

        private static string BuildConnectionString(UIConnectionInfo connectionInfo, string database)
        {
            // Microsoft.Data.SqlClient 默认使用 Encrypt=Mandatory，而 SsmsHost.BuildConnectionString
            // 始终信任证书；此处强制采用快速连接的策略（Optional + 验证证书），
            // 与写入 connectionInfo.AdvancedOptions 的策略一致。
            var builder = new SqlConnectionStringBuilder(SsmsHost.BuildConnectionString(connectionInfo, database))
            {
                Encrypt = EncryptOption,
                TrustServerCertificate = TrustServerCertificate,
            };
            return builder.ConnectionString;
        }
    }
}

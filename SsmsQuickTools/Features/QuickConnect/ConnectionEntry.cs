namespace SsmsQuickTools.Features.QuickConnect
{
    /// <summary>
    /// 快速连接的身份验证类型。其值与 <c>UIConnectionInfo.AuthenticationType</c> 一致
    /// （0 = Windows，1 = SQL Server）。
    /// </summary>
    public enum ConnectionAuthentication
    {
        Windows = 0,
        SqlServer = 1,
    }

    /// <summary>
    /// 一个快速连接：服务器 + 数据库 + 身份验证方式。
    /// <see cref="Password"/> 仅在内存中以明文存在；在磁盘上通过 DPAPI 加密保存
    /// （见 <see cref="SecretProtector"/>）。当没有保存密码或无法解密时（文件被复制到其他用户/计算机），
    /// 其值为 null。
    /// </summary>
    public sealed class ConnectionEntry
    {
        public string Name { get; set; }
        public string Server { get; set; }
        public string Database { get; set; }
        public ConnectionAuthentication Authentication { get; set; } = ConnectionAuthentication.Windows;
        public string UserName { get; set; }
        public string Password { get; set; }

        /// <summary>
        /// 当条目使用 SQL Server 身份验证且没有可用密码时为 True：
        /// 连接前需要输入密码（并可选择保存）。
        /// </summary>
        public bool NeedsPassword =>
            Authentication == ConnectionAuthentication.SqlServer && string.IsNullOrEmpty(Password);

        public ConnectionEntry Clone()
        {
            return new ConnectionEntry
            {
                Name = Name,
                Server = Server,
                Database = Database,
                Authentication = Authentication,
                UserName = UserName,
                Password = Password,
            };
        }
    }
}

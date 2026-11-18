using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace SsmsQuickTools.Features.QuickConnect
{
    /// <summary>
    /// <c>connections.json</c> 的读写。纯逻辑（不依赖 SSMS 或 VS），以便测试：
    /// 密码加密通过委托注入，因此测试使用假的保护器，扩展则使用 <see cref="SecretProtector"/>。
    /// </summary>
    public static class ConnectionsJson
    {
        public const string SqlAuthenticationValue = "sql";
        public const string WindowsAuthenticationValue = "windows";

        /// <summary>
        /// 解析文件内容。不完整的条目（缺少 name/server/database）会被丢弃，与之前一样；
        /// 重名时保留第一个（不区分大小写），因为下拉框和管理器都按名称标识连接。
        /// 若 JSON 无效则抛出 <see cref="SerializationException"/>：是否保留上次的有效配置由调用方决定。
        /// </summary>
        public static List<ConnectionEntry> Parse(string json, Func<string, string> decryptPassword)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new List<ConnectionEntry>();
            }

            if (decryptPassword == null)
            {
                decryptPassword = v => v;
            }

            var bytes = Encoding.UTF8.GetBytes(json.TrimStart('\uFEFF'));
            ConnectionsFileDto file;
            using (var stream = new MemoryStream(bytes))
            {
                var serializer = new DataContractJsonSerializer(typeof(ConnectionsFileDto));
                file = serializer.ReadObject(stream) as ConnectionsFileDto;
            }

            var result = new List<ConnectionEntry>();
            if (file?.Connections == null)
            {
                return result;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dto in file.Connections)
            {
                if (dto == null)
                {
                    continue;
                }

                var name = (dto.Name ?? string.Empty).Trim();
                var server = (dto.Server ?? string.Empty).Trim();
                var database = (dto.Database ?? string.Empty).Trim();
                if (name.Length == 0 || server.Length == 0 || database.Length == 0)
                {
                    continue;
                }

                if (!seen.Add(name))
                {
                    continue;
                }

                var entry = new ConnectionEntry
                {
                    Name = name,
                    Server = server,
                    Database = database,
                    Authentication = ParseAuthentication(dto.Authentication),
                };

                if (entry.Authentication == ConnectionAuthentication.SqlServer)
                {
                    entry.UserName = (dto.User ?? string.Empty).Trim();
                    entry.Password = decryptPassword(dto.Password);
                    // 没有用户则无法进行 SQL 身份验证：降级为 Windows 身份验证，
                    // 以免在下拉框中提供一个在请求凭据时注定失败的连接。
                    if (entry.UserName.Length == 0)
                    {
                        entry.Authentication = ConnectionAuthentication.Windows;
                        entry.UserName = null;
                        entry.Password = null;
                    }
                }

                result.Add(entry);
            }

            return result;
        }

        /// <summary>
        /// 将目录序列化为每行一个对象（缩进 2 个空格），使文件仍便于手动编辑。
        /// 密码通过 <paramref name="encryptPassword"/> 加密，且仅为 SQL 连接写入。
        /// </summary>
        public static string Serialize(IEnumerable<ConnectionEntry> entries, Func<string, string> encryptPassword)
        {
            if (entries == null)
            {
                throw new ArgumentNullException(nameof(entries));
            }

            if (encryptPassword == null)
            {
                encryptPassword = v => v;
            }

            var lines = entries
                .Where(e => e != null)
                .Select(e => "    " + SerializeEntry(e, encryptPassword))
                .ToList();

            var sb = new StringBuilder();
            sb.Append("{\r\n  \"connections\": [");
            if (lines.Count == 0)
            {
                sb.Append("]\r\n}\r\n");
                return sb.ToString();
            }

            sb.Append("\r\n");
            sb.Append(string.Join(",\r\n", lines));
            sb.Append("\r\n  ]\r\n}\r\n");
            return sb.ToString();
        }

        public static ConnectionAuthentication ParseAuthentication(string value)
        {
            var normalized = (value ?? string.Empty).Trim();
            if (normalized.Equals(SqlAuthenticationValue, StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("sqlserver", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("sql server", StringComparison.OrdinalIgnoreCase))
            {
                return ConnectionAuthentication.SqlServer;
            }

            // "windows"、"integrated"、空值或未知值：Windows，即在加入 SQL 身份验证之前
            // 唯一存在的类型（兼容旧文件）。
            return ConnectionAuthentication.Windows;
        }

        public static string AuthenticationToString(ConnectionAuthentication authentication)
        {
            return authentication == ConnectionAuthentication.SqlServer
                ? SqlAuthenticationValue
                : WindowsAuthenticationValue;
        }

        private static string SerializeEntry(ConnectionEntry entry, Func<string, string> encryptPassword)
        {
            var sb = new StringBuilder();
            sb.Append('{');
            AppendProperty(sb, "name", entry.Name, first: true);
            AppendProperty(sb, "server", entry.Server, first: false);
            AppendProperty(sb, "database", entry.Database, first: false);
            AppendProperty(sb, "authentication", AuthenticationToString(entry.Authentication), first: false);

            if (entry.Authentication == ConnectionAuthentication.SqlServer)
            {
                AppendProperty(sb, "user", entry.UserName, first: false);

                var stored = encryptPassword(entry.Password);
                if (!string.IsNullOrEmpty(stored))
                {
                    AppendProperty(sb, "password", stored, first: false);
                }
            }

            sb.Append(" }");
            return sb.ToString();
        }

        private static void AppendProperty(StringBuilder sb, string name, string value, bool first)
        {
            if (!first)
            {
                sb.Append(", ");
            }

            sb.Append('"').Append(name).Append("\": \"");
            AppendEscaped(sb, value ?? string.Empty);
            sb.Append('"');
        }

        private static void AppendEscaped(StringBuilder sb, string value)
        {
            foreach (var c in value)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ')
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4"));
                        }
                        else
                        {
                            sb.Append(c);
                        }

                        break;
                }
            }
        }

        [DataContract]
        private sealed class ConnectionsFileDto
        {
            [DataMember(Name = "connections")]
            public List<ConnectionEntryDto> Connections { get; set; }
        }

        [DataContract]
        private sealed class ConnectionEntryDto
        {
            [DataMember(Name = "name")]
            public string Name { get; set; }

            [DataMember(Name = "server")]
            public string Server { get; set; }

            [DataMember(Name = "database")]
            public string Database { get; set; }

            [DataMember(Name = "authentication")]
            public string Authentication { get; set; }

            [DataMember(Name = "user")]
            public string User { get; set; }

            [DataMember(Name = "password")]
            public string Password { get; set; }
        }
    }
}

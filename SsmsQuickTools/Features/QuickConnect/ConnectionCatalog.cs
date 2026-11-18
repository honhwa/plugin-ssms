using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SsmsQuickTools.Features.QuickConnect
{
    /// <summary>
    /// 加载、监视并保存 Quick Connect 的配置文件
    /// (%APPDATA%\SsmsQuickTools\connections.json)。
    ///
    /// 支持 Windows 身份验证和 SQL Server 身份验证。SQL Server 密码通过 <see cref="SecretProtector"/>
    /// 使用 DPAPI (CurrentUser) 加密保存；若文件被复制到其他用户/计算机，密码将无法读取，
    /// 连接时会要求重新输入，但不会破坏配置的加载。
    /// 解析/序列化本身位于 <see cref="ConnectionsJson"/>（纯逻辑，带测试）。
    /// </summary>
    public sealed class ConnectionCatalog : IDisposable
    {
        private readonly string _configPath;
        private readonly FileSystemWatcher _watcher;
        private readonly object _lock = new object();
        private List<ConnectionEntry> _connections = new List<ConnectionEntry>();

        public event EventHandler Changed;

        public ConnectionCatalog()
        {
            var configDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SsmsQuickTools");
            Directory.CreateDirectory(configDir);
            _configPath = Path.Combine(configDir, "connections.json");

            if (!File.Exists(_configPath))
            {
                WriteExampleFile(_configPath);
            }

            Reload();

            _watcher = new FileSystemWatcher(configDir, "connections.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            _watcher.Changed += (s, e) => Reload();
            _watcher.Created += (s, e) => Reload();
            _watcher.EnableRaisingEvents = true;
        }

        public string ConfigPath => _configPath;

        /// <summary>已加载连接的副本：接收方无法修改目录本身。</summary>
        public IReadOnlyList<ConnectionEntry> Connections
        {
            get
            {
                lock (_lock)
                {
                    return _connections.Select(c => c.Clone()).ToList();
                }
            }
        }

        public ConnectionEntry FindConnection(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            lock (_lock)
            {
                return _connections
                    .FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
                    ?.Clone();
            }
        }

        /// <summary>
        /// 插入或替换（按名称，不区分大小写）并保存到磁盘。返回存储后的条目，
        /// 其中的密码已解密。
        /// </summary>
        public ConnectionEntry AddOrUpdate(ConnectionEntry entry)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }

            var stored = Normalize(entry);

            var list = Snapshot();
            var index = list.FindIndex(c => string.Equals(c.Name, stored.Name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                list[index] = stored;
            }
            else
            {
                list.Add(stored);
            }

            Write(list);
            return stored.Clone();
        }

        /// <summary>按名称删除。若原本不存在则返回 false。</summary>
        public bool Remove(string name)
        {
            var list = Snapshot();
            var removed = list.RemoveAll(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
            {
                Write(list);
            }

            return removed;
        }

        public void Reload()
        {
            try
            {
                string text;
                using (var stream = new FileStream(_configPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                {
                    text = reader.ReadToEnd();
                }

                var parsed = ConnectionsJson.Parse(text, SecretProtector.Unprotect);

                lock (_lock)
                {
                    _connections = parsed;
                }

                Changed?.Invoke(this, EventArgs.Empty);
            }
            catch (IOException)
            {
                // 事件触发时文件可能正在被写入；忽略此次异常，
                // 在检测到下一次更改之前将保留之前的版本。
            }
            catch (Exception)
            {
                // JSON 无效：保留上次加载的有效配置。
            }
        }

        private List<ConnectionEntry> Snapshot()
        {
            lock (_lock)
            {
                return _connections.Select(c => c.Clone()).ToList();
            }
        }

        private static ConnectionEntry Normalize(ConnectionEntry entry)
        {
            var stored = entry.Clone();
            stored.Name = (stored.Name ?? string.Empty).Trim();
            stored.Server = (stored.Server ?? string.Empty).Trim();
            stored.Database = (stored.Database ?? string.Empty).Trim();
            stored.UserName = (stored.UserName ?? string.Empty).Trim();

            if (stored.Name.Length == 0)
            {
                throw new ArgumentException("连接必须有名称。", nameof(entry));
            }

            if (stored.Server.Length == 0)
            {
                throw new ArgumentException("连接必须有服务器。", nameof(entry));
            }

            if (stored.Database.Length == 0)
            {
                throw new ArgumentException("连接必须有数据库。", nameof(entry));
            }

            if (stored.Authentication == ConnectionAuthentication.SqlServer)
            {
                if (stored.UserName.Length == 0)
                {
                    throw new ArgumentException("SQL Server 身份验证需要用户名。", nameof(entry));
                }
            }
            else
            {
                stored.UserName = null;
                stored.Password = null;
            }

            return stored;
        }

        private void Write(List<ConnectionEntry> entries)
        {
            var json = ConnectionsJson.Serialize(entries, SecretProtector.Protect);

            // 原子写入：保存时监视器和 SSMS 可能正在读取该文件。
            var tempPath = _configPath + ".tmp";
            File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (File.Exists(_configPath))
            {
                File.Replace(tempPath, _configPath, destinationBackupFileName: null);
            }
            else
            {
                File.Move(tempPath, _configPath);
            }

            lock (_lock)
            {
                _connections = entries.Select(c => c.Clone()).ToList();
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }

        private static void WriteExampleFile(string path)
        {
            const string example = @"{
  ""connections"": [
    { ""name"": ""LOCAL.master"", ""server"": ""localhost"", ""database"": ""master"", ""authentication"": ""windows"" },
    { ""name"": ""LOCAL.sa"", ""server"": ""localhost"", ""database"": ""master"", ""authentication"": ""sql"", ""user"": ""sa"" }
  ]
}";
            File.WriteAllText(path, example, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        public void Dispose()
        {
            _watcher?.Dispose();
        }
    }
}

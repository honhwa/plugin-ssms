using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace SsmsQuickTools.Features.AutoReplacement
{
    /// <summary>
    /// 加载并监视 Auto Replacement 的配置文件
    /// (%APPDATA%\SsmsQuickTools\autoreplacement.xml)。模式与
    /// Features/QuickConnect/ConnectionCatalog.cs 相同。
    /// </summary>
    public sealed class AutoReplacementCatalog : IDisposable
    {
        private readonly string _configPath;
        private readonly FileSystemWatcher _watcher;
        private readonly object _lock = new object();
        private List<AutoReplacementEntry> _entries = new List<AutoReplacementEntry>();

        public event EventHandler Changed;

        public AutoReplacementCatalog()
        {
            var configDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SsmsQuickTools");
            Directory.CreateDirectory(configDir);
            _configPath = Path.Combine(configDir, "autoreplacement.xml");

            if (!File.Exists(_configPath))
            {
                WriteExampleFile(_configPath);
            }

            Reload();

            _watcher = new FileSystemWatcher(configDir, "autoreplacement.xml")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            _watcher.Changed += (s, e) => Reload();
            _watcher.Created += (s, e) => Reload();
            _watcher.EnableRaisingEvents = true;
        }

        public string ConfigPath => _configPath;

        public IReadOnlyList<AutoReplacementEntry> Entries
        {
            get { lock (_lock) { return _entries; } }
        }

        /// <summary>
        /// 查找其 token 集合包含 <paramref name="word"/> 的条目（按完整单词比较，
        /// 是否区分大小写取决于各条目）。若多个条目之间存在重复的 token，以文件中的第一个条目为准。
        /// </summary>
        public AutoReplacementEntry FindByToken(string word)
        {
            if (string.IsNullOrEmpty(word))
            {
                return null;
            }

            foreach (var entry in Entries)
            {
                var comparison = entry.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                if (entry.Tokens.Any(t => string.Equals(t, word, comparison)))
                {
                    return entry;
                }
            }

            return null;
        }

        public void Reload()
        {
            try
            {
                List<AutoReplacementEntry> parsed;
                using (var stream = new FileStream(_configPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var document = XDocument.Load(stream, LoadOptions.PreserveWhitespace);
                    parsed = document.Root?.Elements("AutoReplacement")
                        .Select(ParseEntry)
                        .Where(e => e != null)
                        .ToList() ?? new List<AutoReplacementEntry>();
                }

                lock (_lock)
                {
                    _entries = parsed;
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
                // XML 无效：保留上次加载的有效配置。
            }
        }

        private static AutoReplacementEntry ParseEntry(XElement element)
        {
            var tokens = element.Elements("Token")
                .Select(t => t.Value)
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .ToList();

            var replacement = element.Element("Replacement")?.Value;

            if (tokens.Count == 0 || string.IsNullOrEmpty(replacement))
            {
                return null;
            }

            return new AutoReplacementEntry
            {
                Tokens = tokens,
                CaseSensitive = ParseBool(element.Element("CaseSensitive")?.Value),
                Name = element.Element("Name")?.Value,
                Replacement = replacement,
                SelectReplacement = ParseBool(element.Element("SelectReplacement")?.Value),
                CursorPositionMarker = element.Element("CursorPositionMarker")?.Value,
            };
        }

        private static bool ParseBool(string value)
        {
            return bool.TryParse(value, out var result) && result;
        }

        private static void WriteExampleFile(string path)
        {
            const string example = @"<?xml version=""1.0"" encoding=""utf-8""?>
<AutoReplacements>

  <AutoReplacement>
    <Token>cm</Token>
    <Token>colamen</Token>
    <CaseSensitive>false</CaseSensitive>
    <Name>Cola Mensajes</Name>
    <Replacement>SELECT TOP 200 * FROM dbo.cola_mensajes_n3 WITH(NOLOCK) WHERE 1=1 #
-- AND id_linea = 11111111
ORDER BY id_mensaje DESC</Replacement>
    <SelectReplacement>false</SelectReplacement>
    <CursorPositionMarker>#</CursorPositionMarker>
  </AutoReplacement>

</AutoReplacements>";
            File.WriteAllText(path, example, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        public void Dispose()
        {
            _watcher?.Dispose();
        }
    }
}

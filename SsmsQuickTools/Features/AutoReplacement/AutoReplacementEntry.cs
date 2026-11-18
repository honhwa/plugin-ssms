using System.Collections.Generic;

namespace SsmsQuickTools.Features.AutoReplacement
{
    /// <summary>
    /// autoreplacement.xml 中的一个条目：一个或多个 token（别名），展开为相同的替换文本。
    /// 纯逻辑，不依赖 SSMS/VS。
    /// </summary>
    public sealed class AutoReplacementEntry
    {
        public List<string> Tokens { get; set; } = new List<string>();
        public bool CaseSensitive { get; set; }
        public string Name { get; set; }
        public string Replacement { get; set; }
        public bool SelectReplacement { get; set; }
        public string CursorPositionMarker { get; set; }
    }
}

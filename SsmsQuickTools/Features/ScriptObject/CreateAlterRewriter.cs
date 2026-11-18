using System.Text.RegularExpressions;

namespace SsmsQuickTools.Features.ScriptObject
{
    /// <summary>
    /// 将可编程对象（存储过程、函数、触发器、视图）定义中的第一个 CREATE 替换为 ALTER，
    /// 保留 CREATE 之前的注释。纯逻辑，不依赖 SSMS/SMO。
    /// </summary>
    public static class CreateAlterRewriter
    {
        public static string ReplaceCreateWithAlter(string definition)
        {
            var match = Regex.Match(definition, @"\bCREATE\b", RegexOptions.IgnoreCase);
            if (!match.Success)
            {
                return definition;
            }

            return definition.Substring(0, match.Index) + "ALTER" + definition.Substring(match.Index + match.Length);
        }
    }
}

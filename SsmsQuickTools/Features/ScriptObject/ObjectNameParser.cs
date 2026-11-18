using System;
using System.Text;

namespace SsmsQuickTools.Features.ScriptObject
{
    /// <summary>
    /// 规范化的对象名称：数据库（可选）、架构（可选，默认 "dbo"）和名称。
    /// 纯逻辑，不依赖 SSMS。
    /// </summary>
    public sealed class ParsedObjectName
    {
        public string Database { get; }
        public string Schema { get; }
        public string Name { get; }

        public ParsedObjectName(string database, string schema, string name)
        {
            Database = database;
            Schema = string.IsNullOrEmpty(schema) ? "dbo" : schema;
            Name = name;
        }

        /// <summary>由架构限定的方括号名称，例如 [dbo].[Clientes]。</summary>
        public string QuotedSchemaQualifiedName => $"{Quote(Schema)}.{Quote(Name)}";

        /// <summary>完整的方括号名称，若指定了数据库则包含数据库部分。</summary>
        public string QuotedFullName => Database == null
            ? QuotedSchemaQualifiedName
            : $"{Quote(Database)}.{QuotedSchemaQualifiedName}";

        private static string Quote(string identifier) => "[" + identifier.Replace("]", "]]") + "]";
    }

    /// <summary>
    /// 将编辑器中选中的文本（或光标下的单词）解析为 SQL 对象名称：
    /// 支持 "db.schema.obj"、"[db].[schema].[obj]"、"schema.obj"、"obj"，
    /// 各部分可带或不带方括号，也可混合使用。
    /// </summary>
    public static class ObjectNameParser
    {
        public static ParsedObjectName Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            var trimmed = text.Trim().TrimEnd(';');
            var parts = SplitParts(trimmed);
            if (parts.Count == 0 || parts.Count > 3)
            {
                return null;
            }

            for (var i = 0; i < parts.Count; i++)
            {
                parts[i] = Unquote(parts[i]);
                if (string.IsNullOrEmpty(parts[i]))
                {
                    return null;
                }
            }

            switch (parts.Count)
            {
                case 1:
                    return new ParsedObjectName(null, null, parts[0]);
                case 2:
                    return new ParsedObjectName(null, parts[0], parts[1]);
                default:
                    return new ParsedObjectName(parts[0], parts[1], parts[2]);
            }
        }

        /// <summary>
        /// 按点号拆分，同时考虑方括号（[ ] 内的点号不作为分隔符）。
        /// </summary>
        private static System.Collections.Generic.List<string> SplitParts(string text)
        {
            var parts = new System.Collections.Generic.List<string>();
            var current = new StringBuilder();
            var insideBrackets = false;

            foreach (var ch in text)
            {
                if (ch == '[')
                {
                    insideBrackets = true;
                    current.Append(ch);
                }
                else if (ch == ']')
                {
                    insideBrackets = false;
                    current.Append(ch);
                }
                else if (ch == '.' && !insideBrackets)
                {
                    parts.Add(current.ToString());
                    current.Clear();
                }
                else
                {
                    current.Append(ch);
                }
            }
            parts.Add(current.ToString());
            return parts;
        }

        private static string Unquote(string part)
        {
            part = part.Trim();
            if (part.Length >= 2 && part[0] == '[' && part[part.Length - 1] == ']')
            {
                return part.Substring(1, part.Length - 2).Replace("]]", "]");
            }
            return part;
        }
    }
}

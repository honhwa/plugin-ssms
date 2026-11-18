using System;
using Microsoft.Data.SqlClient;
using System.Text;
using Microsoft.SqlServer.Management.Common;
using Microsoft.SqlServer.Management.Smo;

namespace SsmsQuickTools.Features.ScriptObject
{
    public enum SsmsObjectKind
    {
        Unknown,
        Table,
        View,
        Procedure,
        Function,
        Trigger,
    }

    public sealed class ScriptResult
    {
        public string Sql { get; }
        public SsmsObjectKind Kind { get; }

        public ScriptResult(string sql, SsmsObjectKind kind)
        {
            Sql = sql;
            Kind = kind;
        }
    }

    /// <summary>
    /// 为 SQL 对象生成 CREATE/ALTER 脚本，使用自有的 ADO.NET 连接
    /// （独立于 SSMS 的"活动"连接）。可编程对象（存储过程、函数、触发器、视图）使用 OBJECT_DEFINITION；
    /// 表使用 SMO Scripter，它不支持 ALTER（不存在能重现完整定义的通用 "ALTER TABLE"）。
    /// </summary>
    public static class ObjectScripter
    {
        public static ScriptResult GenerateCreate(ParsedObjectName name, string connectionString, out string error)
        {
            return Generate(name, connectionString, wantAlter: false, out error);
        }

        public static ScriptResult GenerateAlter(ParsedObjectName name, string connectionString, out string error)
        {
            return Generate(name, connectionString, wantAlter: true, out error);
        }

        private static ScriptResult Generate(ParsedObjectName name, string connectionString, bool wantAlter, out string error)
        {
            using (var connection = new SqlConnection(connectionString))
            {
                try
                {
                    connection.Open();
                }
                catch (Exception ex)
                {
                    error = "无法连接以生成脚本: " + ex.Message;
                    return null;
                }

                var kind = ResolveKind(connection, name, out var notFoundReason);
                if (kind == SsmsObjectKind.Unknown)
                {
                    error = notFoundReason;
                    return null;
                }

                if (kind == SsmsObjectKind.Table)
                {
                    if (wantAlter)
                    {
                        error = "表没有通用的 ALTER（无法完整再现定义）。请使用 CREATE 生成命令，或通过 SSMS 的表设计器修改。";
                        return null;
                    }

                    return GenerateTableCreate(connection, name, out error);
                }

                return GenerateProgrammableObjectScript(connection, name, kind, wantAlter, out error);
            }
        }

        private static SsmsObjectKind ResolveKind(SqlConnection connection, ParsedObjectName name, out string error)
        {
            const string query = @"
SELECT o.type
FROM sys.objects AS o
WHERE o.object_id = OBJECT_ID(@qualifiedName);";

            using (var command = new SqlCommand(query, connection))
            {
                command.Parameters.AddWithValue("@qualifiedName", name.QuotedSchemaQualifiedName);
                var typeCode = (command.ExecuteScalar() as string)?.Trim();

                if (typeCode == null)
                {
                    error = $"在数据库 {(connection.Database ?? "(未知)")} 中未找到对象 {name.QuotedSchemaQualifiedName}。";
                    return SsmsObjectKind.Unknown;
                }

                error = null;
                switch (typeCode)
                {
                    case "U": return SsmsObjectKind.Table;
                    case "V": return SsmsObjectKind.View;
                    case "P": return SsmsObjectKind.Procedure;
                    case "FN":
                    case "IF":
                    case "TF": return SsmsObjectKind.Function;
                    case "TR": return SsmsObjectKind.Trigger;
                    default:
                        error = $"对象 {name.QuotedSchemaQualifiedName} 的类型 ({typeCode}) 不受支持。";
                        return SsmsObjectKind.Unknown;
                }
            }
        }

        private static ScriptResult GenerateProgrammableObjectScript(SqlConnection connection, ParsedObjectName name, SsmsObjectKind kind, bool wantAlter, out string error)
        {
            const string query = "SELECT OBJECT_DEFINITION(OBJECT_ID(@qualifiedName));";
            using (var command = new SqlCommand(query, connection))
            {
                command.Parameters.AddWithValue("@qualifiedName", name.QuotedSchemaQualifiedName);
                var definition = command.ExecuteScalar() as string;

                if (string.IsNullOrWhiteSpace(definition))
                {
                    error = $"对象 {name.QuotedSchemaQualifiedName} 没有可见的定义（是否为加密对象或系统对象？）。";
                    return null;
                }

                var sql = wantAlter ? CreateAlterRewriter.ReplaceCreateWithAlter(definition) : definition.TrimStart();
                error = null;
                return new ScriptResult(sql.TrimEnd() + Environment.NewLine + "GO" + Environment.NewLine, kind);
            }
        }

        private static ScriptResult GenerateTableCreate(SqlConnection connection, ParsedObjectName name, out string error)
        {
            try
            {
                var serverConnection = new ServerConnection(connection);
                var server = new Server(serverConnection);
                var database = server.Databases[connection.Database];
                if (database == null)
                {
                    error = $"未找到数据库 {connection.Database}。";
                    return null;
                }

                var table = database.Tables[name.Name, name.Schema];
                if (table == null)
                {
                    error = $"未找到表 {name.QuotedSchemaQualifiedName}。";
                    return null;
                }

                var options = new ScriptingOptions
                {
                    ScriptDrops = false,
                    IncludeIfNotExists = false,
                    Indexes = true,
                    DriAll = true,
                    Triggers = false,
                    SchemaQualify = true,
                    IncludeHeaders = false,
                };

                var script = new StringBuilder();
                foreach (string line in table.Script(options))
                {
                    script.AppendLine(line);
                    script.AppendLine("GO");
                }

                error = null;
                return new ScriptResult(script.ToString(), SsmsObjectKind.Table);
            }
            catch (Exception ex)
            {
                error = "无法使用 SMO 生成表的脚本: " + ex.Message;
                return null;
            }
        }
    }
}

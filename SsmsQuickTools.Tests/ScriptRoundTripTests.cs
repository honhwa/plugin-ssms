using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.SqlClient;
using SsmsQuickTools.Features.ScriptData;
using SsmsQuickTools.Ssms;
using Xunit;

namespace SsmsQuickTools.Tests
{
    /// <summary>
    /// 针对数据库引擎的真实往返测试：fixture 中的 TSV -> TsvParser -> ValuesScriptBuilder ->
    /// 执行生成的脚本 -> 将返回的行与 fixture 比较。它填补了 <see cref="ValuesScriptBuilderTests"/>
    /// 的单元测试未覆盖的空白：验证生成的 SQL 确实能执行，而不仅仅是文本形式符合预期。
    ///
    /// 实际脚本会生成 <c>INSERT INTO XXXXXXXX ...</c>，它无法单独执行（该标记并非真实表）。
    /// 为运行往返测试，用 <see cref="ToSelectOnly"/> 去掉 <c>INSERT INTO XXXXXXXX</c> 前缀，
    /// 然后单独执行本身即有效的 <c>SELECT * FROM (VALUES ...)</c>。
    ///
    /// 若未定义 SSMSQT_TEST_CONNECTION，则整体跳过，以便在没有服务器的机器上 `dotnet test`
    /// 仍能通过。在开发机上：
    ///   SSMSQT_TEST_CONNECTION=Server=LENOVOJOSE\DEV01;Database=Figuritas;Integrated Security=true;TrustServerCertificate=true
    ///
    /// Fixtures/ 中的 .tsv 是手工编写的，模仿 SSMS 网格生成的格式；理想做法（计划的第 3 层）
    /// 是将其替换为在 SSMS 中用 Ctrl+C 真实捕获的 TSV，这是确认网格实际使用的
    /// 日期/小数/GUID 确切格式的唯一方法。
    /// </summary>
    public class ScriptRoundTripTests
    {
        private static string ConnectionString =>
            Environment.GetEnvironmentVariable("SSMSQT_TEST_CONNECTION");

        private static bool HasConnection => !string.IsNullOrWhiteSpace(ConnectionString);

        /// <summary>
        /// 去掉每条语句的 <c>INSERT INTO XXXXXXXX</c> 前缀，使
        /// <c>SELECT * FROM (VALUES ...) v (...)</c> 独立且可单独执行。
        /// </summary>
        private static string ToSelectOnly(string sql) =>
            sql.Replace("INSERT INTO " + ValuesScriptBuilder.DefaultTargetTable + Environment.NewLine, string.Empty);

        [SkippableFact]
        public void TiposMixtos_ScriptGeneradoEjecutaYDevuelveLasMismasFilas()
        {
            Skip.IfNot(HasConnection, "SSMSQT_TEST_CONNECTION no esta definida.");

            var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "tipos_mixtos.tsv");
            var tsv = File.ReadAllText(fixturePath);
            var data = TsvParser.Parse(tsv);

            var sql = ValuesScriptBuilder.Build(data.Columns.ToList(), data.Rows.ToList());

            using (var connection = new SqlConnection(ConnectionString))
            {
                connection.Open();
                using (var command = new SqlCommand(ToSelectOnly(sql), connection))
                using (var reader = command.ExecuteReader())
                {
                    var actualRows = new List<string[]>();
                    while (reader.Read())
                    {
                        var row = new string[reader.FieldCount];
                        for (var c = 0; c < reader.FieldCount; c++)
                        {
                            row[c] = reader.IsDBNull(c) ? null : NormalizeCell(reader.GetValue(c));
                        }
                        actualRows.Add(row);
                    }

                    Assert.Equal(data.Rows.Count, actualRows.Count);
                    for (var r = 0; r < data.Rows.Count; r++)
                    {
                        for (var c = 0; c < data.Columns.Count; c++)
                        {
                            var expected = NormalizeExpected(c < data.Rows[r].Length ? data.Rows[r][c] : null);
                            Assert.Equal(expected, actualRows[r][c]);
                        }
                    }
                }
            }
        }

        [SkippableFact]
        public void SeleccionParcial_ScriptGeneradoEjecutaYDevuelveLaFilaSeleccionada()
        {
            // 在真实 SSMS 中捕获的 fixture（第 3 层清单，第 2 步）：在 tipos_mixtos 网格中
            // 选择行的子集并复制。仅覆盖行的部分选择——收到的捕获包含全部 7 列，
            // 因此列的部分选择仍没有真实验证。
            Skip.IfNot(HasConnection, "SSMSQT_TEST_CONNECTION no esta definida.");

            var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "tipos_mixtos_seleccion_parcial.tsv");
            var data = TsvParser.Parse(File.ReadAllText(fixturePath));
            Assert.Single(data.Rows); // 确认捕获确实是子集（2 行中的 1 行）

            var sql = ValuesScriptBuilder.Build(data.Columns.ToList(), data.Rows.ToList());

            using (var connection = new SqlConnection(ConnectionString))
            {
                connection.Open();
                using (var command = new SqlCommand(ToSelectOnly(sql), connection))
                using (var reader = command.ExecuteReader())
                {
                    Assert.True(reader.Read());
                    Assert.Equal("1", NormalizeCell(reader.GetValue(0)));
                    Assert.Equal("O'Brien", NormalizeCell(reader.GetValue(1)));
                    Assert.False(reader.Read());
                }
            }
        }

        [SkippableFact]
        public void Volumen1500FilasReales_DoceColumnasSysObjects_EjecutaYDevuelveMismaCantidad()
        {
            // 在真实 SSMS 中捕获的 fixture（第 3 层清单，第 4 步）：sys.objects 的 1500 行，
            // 12 个混合列（负 int、NULL、带尾随空格的 char(2)、datetime2、bit）。
            // 与下面那个合成测试（仅一列 Id）不同，此处检验的是按 1000 行分块，
            // 且每一块都进行真实的按列类型推断。
            Skip.IfNot(HasConnection, "SSMSQT_TEST_CONNECTION no esta definida.");

            var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "volumen_1500filas.tsv");
            var data = TsvParser.Parse(File.ReadAllText(fixturePath));
            Assert.Equal(1500, data.Rows.Count);

            var sql = ValuesScriptBuilder.Build(data.Columns.ToList(), data.Rows.ToList());
            Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(sql, "INSERT INTO XXXXXXXX").Count);

            using (var connection = new SqlConnection(ConnectionString))
            {
                connection.Open();
                using (var command = new SqlCommand(ToSelectOnly(sql), connection))
                using (var reader = command.ExecuteReader())
                {
                    var count = 0;
                    do
                    {
                        while (reader.Read())
                        {
                            count++;
                        }
                    } while (reader.NextResult());
                    Assert.Equal(1500, count);
                }
            }
        }

        [SkippableFact]
        public void MilQuinientasFilas_ParticionadoEnBloquesEjecutaYDevuelveTodasLasFilas()
        {
            Skip.IfNot(HasConnection, "SSMSQT_TEST_CONNECTION no esta definida.");

            var columns = new List<string> { "Id" };
            var rows = new List<string[]>();
            for (var i = 0; i < 1500; i++)
            {
                rows.Add(new[] { i.ToString() });
            }

            var sql = ValuesScriptBuilder.Build(columns, rows);

            using (var connection = new SqlConnection(ConnectionString))
            {
                connection.Open();
                using (var command = new SqlCommand(ToSelectOnly(sql), connection))
                using (var reader = command.ExecuteReader())
                {
                    var count = 0;
                    do
                    {
                        while (reader.Read())
                        {
                            count++;
                        }
                    } while (reader.NextResult());
                    Assert.Equal(1500, count);
                }
            }
        }

        [SkippableFact]
        public void TiposMixtos_ScriptParseaSinErrorDeSintaxis()
        {
            Skip.IfNot(HasConnection, "SSMSQT_TEST_CONNECTION no esta definida.");

            var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "tipos_mixtos.tsv");
            var tsv = File.ReadAllText(fixturePath);
            var data = TsvParser.Parse(tsv);
            var sql = ToSelectOnly(ValuesScriptBuilder.Build(data.Columns.ToList(), data.Rows.ToList()));

            using (var connection = new SqlConnection(ConnectionString))
            {
                connection.Open();
                // SET PARSEONLY 用于区分"无法编译"（会在此处失败）与"能编译但返回数据不同"
                // （由上面的测试验证）。使用 ToSelectOnly 是因为 "INSERT INTO XXXXXXXX"
                // 即使在 PARSEONLY 下也会因"对象名无效"而失败（那是对象名解析问题，而非语法错误）。
                using (var command = new SqlCommand("SET PARSEONLY ON;" + sql + "SET PARSEONLY OFF;", connection))
                {
                    var ex = Record.Exception(() => command.ExecuteNonQuery());
                    Assert.Null(ex);
                }
            }
        }

        // 以规范化文本进行比较。只有 int/bigint/decimal/bit 会以其真实 SQL 类型返回
        // （无引号的数字字面量无需 CAST 就会被类型化）；datetime2 和 uniqueidentifier
        // 则以 varchar/nvarchar 返回（见 NormalizeExpected），因此驱动程序将其作为字符串交付，
        // 落入下面的 default 分支，不做重新格式化。
        private static string NormalizeCell(object value)
        {
            switch (value)
            {
                case decimal dec:
                    return dec.ToString(System.Globalization.CultureInfo.InvariantCulture);
                case bool b:
                    return b ? "1" : "0";
                default:
                    return value?.ToString();
            }
        }

        private static string NormalizeExpected(string raw)
        {
            if (raw == null || raw == "NULL")
            {
                return null;
            }
            // 此处不解析/重新格式化日期或 guid：已通过对真实引擎使用 SQL_VARIANT_PROPERTY 确认的发现——
            // 没有显式 CAST 时，带引号的字面量 '...'（datetime2、uniqueidentifier）不会转换为其类型。
            // 它保持为 varchar/nvarchar，与文本一致，因为 "SELECT * FROM cte" 中没有任何内容强制转换。
            // docs/PLAN.md 曾假定"列类型由引擎根据派生表中的所有字面量推断"——
            // 这仅对无引号的数字字面量成立（int/bigint/decimal/bit）；
            // 对 datetime2/uniqueidentifier，引擎将其视为文本。因此比较是文本对文本，而非类型对类型。
            return raw;
        }
    }
}

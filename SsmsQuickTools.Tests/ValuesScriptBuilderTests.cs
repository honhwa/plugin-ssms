using System.Collections.Generic;
using SsmsQuickTools.Features.ScriptData;
using Xunit;

namespace SsmsQuickTools.Tests
{
    public class ValuesScriptBuilderTests
    {
        [Fact]
        public void Build_TiposMixtos_SinCast()
        {
            var columns = new List<string> { "Id", "Nombre", "Fecha" };
            var rows = new List<string[]>
            {
                new[] { "1", "Ana", "2026-01-15" },
                new[] { "2", "Lu'is", "2026-02-01" },
            };

            var sql = ValuesScriptBuilder.Build(columns, rows);

            Assert.DoesNotContain("CAST(", sql);
            Assert.Contains("(1, N'Ana', '2026-01-15')", sql);
            Assert.Contains("N'Lu''is'", sql); // 单引号转义
            Assert.Contains("INSERT INTO XXXXXXXX", sql);
            Assert.Contains(") v ([Id], [Nombre], [Fecha]);", sql);
        }

        [Fact]
        public void Build_ValorNull_SeConvierteALiteralNull()
        {
            var columns = new List<string> { "Id", "Comentario" };
            var rows = new List<string[]>
            {
                new[] { "1", "NULL" },
                new[] { "2", "algo" },
            };

            var sql = ValuesScriptBuilder.Build(columns, rows);

            Assert.Contains("(1, NULL)", sql);
            Assert.Contains("N'algo'", sql);
        }

        [Fact]
        public void Build_ColumnaEnteramenteNull_UsaNvarcharPorDefecto()
        {
            var columns = new List<string> { "Id", "Comentario" };
            var rows = new List<string[]>
            {
                new[] { "1", "NULL" },
                new[] { "2", "NULL" },
            };

            var sql = ValuesScriptBuilder.Build(columns, rows);

            Assert.Contains("(1, NULL)", sql);
        }

        [Fact]
        public void Build_SinFilas_GeneraSelectVacio()
        {
            var columns = new List<string> { "Id" };
            var rows = new List<string[]>();

            var sql = ValuesScriptBuilder.Build(columns, rows);

            Assert.Contains("WHERE 1 = 0", sql);
            Assert.Contains("INSERT INTO XXXXXXXX", sql);
        }

        [Fact]
        public void Build_MasDe1000Filas_ParticionaEnVariosInsert()
        {
            var columns = new List<string> { "Id" };
            var rows = new List<string[]>();
            for (var i = 0; i < 1500; i++)
            {
                rows.Add(new[] { i.ToString() });
            }

            var sql = ValuesScriptBuilder.Build(columns, rows);

            Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(sql, "INSERT INTO XXXXXXXX").Count);
            Assert.DoesNotContain("UNION ALL", sql);
            Assert.DoesNotContain("CAST(", sql);
        }

        [Theory]
        [InlineData("bit")]
        public void InferColumnTypes_SoloUnosYCeros_InfiereBit(string _)
        {
            var rows = new List<string[]> { new[] { "1" }, new[] { "0" }, new[] { "1" } };
            var types = ValuesScriptBuilder.InferColumnTypes(1, rows);
            Assert.Equal(InferredSqlType.Bit, types[0]);
        }

        [Fact]
        public void InferColumnTypes_GuidValido_InfiereUniqueIdentifier()
        {
            var rows = new List<string[]> { new[] { System.Guid.NewGuid().ToString() } };
            var types = ValuesScriptBuilder.InferColumnTypes(1, rows);
            Assert.Equal(InferredSqlType.UniqueIdentifier, types[0]);
        }

        [Fact]
        public void QuoteIdentifier_EscapaCorcheteDeCierre()
        {
            Assert.Equal("[a]]b]", ValuesScriptBuilder.QuoteIdentifier("a]b"));
        }

        [Fact]
        public void Build_DecimalConSeparadorDeMiles_GeneraLiteralInvalido()
        {
            // 已知缺陷：decimal.TryParse 使用 NumberStyles.Number 时会接受 "1,234.56"，
            // 但 FormatLiteral 输出原始文本（未去除逗号），这不是有效的 SQL。
            var columns = new List<string> { "Monto" };
            var rows = new List<string[]> { new[] { "1,234.56" } };

            var sql = ValuesScriptBuilder.Build(columns, rows);

            Assert.Contains("(1,234.56)", sql); // 无效字面量：SQL Server 会将其读作 2 列
        }

        [Fact]
        public void Build_CeldaVaciaJuntoAValoresNumericos_DegradaLaColumnaANvarchar()
        {
            // "" 不匹配 IsNullText（仅匹配 null 或文本 "NULL"），也不匹配任何数值 TryParse，
            // 因此 InferCellType 将其归类为 NVarChar；作为该列特异性最高的类型，
            // 连 "5" 这一行也被加引号变成 N'5'。这并非无效，但打破了其保持为整数的预期。
            var columns = new List<string> { "Id", "Cantidad" };
            var rows = new List<string[]>
            {
                new[] { "1", "5" },
                new[] { "2", "" },
            };

            var sql = ValuesScriptBuilder.Build(columns, rows);

            Assert.Contains("(1, N'5')", sql);
            Assert.Contains("(2, N'')", sql);
        }

        [Fact]
        public void Build_TextoLiteralNull_SeConfundeConNullReal()
        {
            // 网格 TSV 固有的歧义：无法区分值为字符串 "NULL" 的 nvarchar
            // 与真正为 NULL 的单元格。
            var columns = new List<string> { "Comentario" };
            var rows = new List<string[]> { new[] { "NULL" } };

            var sql = ValuesScriptBuilder.Build(columns, rows);

            Assert.Contains("(NULL)", sql);
            Assert.DoesNotContain("N'NULL'", sql);
        }

        [Fact]
        public void Build_DateTimeConMilisegundosYConSieteDecimales_SeFormateaComoTextoLiteral()
        {
            var columns = new List<string> { "ConMs", "ConSieteDecimales" };
            var rows = new List<string[]>
            {
                new[] { "2026-01-15 10:30:00.123", "2026-01-15 10:30:00.1234567" },
            };

            var sql = ValuesScriptBuilder.Build(columns, rows);

            Assert.Contains("'2026-01-15 10:30:00.123'", sql);
            Assert.Contains("'2026-01-15 10:30:00.1234567'", sql);
        }

        [Fact]
        public void Build_ColumnaSoloDeHora_SeInfiereComoDateTime2()
        {
            var columns = new List<string> { "Hora" };
            var rows = new List<string[]> { new[] { "14:30:00" } };

            var types = ValuesScriptBuilder.InferColumnTypes(1, rows);

            Assert.Equal(InferredSqlType.DateTime2, types[0]);
        }

        [Fact]
        public void Build_Varbinary_SeTrataComoTextoNvarchar()
        {
            // 已知缺陷/已接受的局限：网格仅公开文本，因此渲染为 "0x41424344" 的 varbinary
            // 最终会变成 N'0x...'，而不是二进制值。
            var columns = new List<string> { "Datos" };
            var rows = new List<string[]> { new[] { "0x41424344" } };

            var sql = ValuesScriptBuilder.Build(columns, rows);

            Assert.Contains("N'0x41424344'", sql);
        }

        [Fact]
        public void Build_NombresDeColumnaDuplicadosOConEspacios_SeCitanIgual()
        {
            var columns = new List<string> { "Id", "Id", "Nombre Completo", "(No column name)" };
            var rows = new List<string[]> { new[] { "1", "2", "Ana", "x" } };

            var sql = ValuesScriptBuilder.Build(columns, rows);

            // 不进行去重：生成的 CTE 会重复 [Id]，对 SQL Server 而言无效。
            Assert.Contains("[Id], [Id], [Nombre Completo], [(No column name)]", sql);
        }

        [Fact]
        public void Build_MilQuinientasFilasConColumnaNullEnSegundoBloque_CadaBloqueInfiereSuTipo()
        {
            var columns = new List<string> { "Id", "Extra" };
            var rows = new List<string[]>();
            for (var i = 0; i < 1000; i++)
            {
                rows.Add(new[] { i.ToString(), "1" });
            }
            for (var i = 1000; i < 1500; i++)
            {
                rows.Add(new[] { i.ToString(), "NULL" });
            }

            var sql = ValuesScriptBuilder.Build(columns, rows);

            Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(sql, "INSERT INTO XXXXXXXX").Count);
            Assert.Contains("(1000, NULL)", sql);
        }

        [Fact]
        public void Build_TargetTablePersonalizado_SeEmiteCrudo()
        {
            var columns = new List<string> { "Id" };
            var rows = new List<string[]> { new[] { "1" } };

            var sql = ValuesScriptBuilder.Build(columns, rows, "dbo.Destino");

            Assert.Contains("INSERT INTO dbo.Destino", sql);
        }

        [Fact]
        public void Build_UnicodeYComillasDobles_SeEscapaCorrectamente()
        {
            var columns = new List<string> { "Texto" };
            var rows = new List<string[]> { new[] { "Ñoño \"citado\" áéíóú" } };

            var sql = ValuesScriptBuilder.Build(columns, rows);

            Assert.Contains("N'Ñoño \"citado\" áéíóú'", sql);
        }
    }
}

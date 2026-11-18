using System.Linq;
using SsmsQuickTools.Ssms;
using Xunit;

namespace SsmsQuickTools.Tests
{
    public class TsvParserTests
    {
        [Theory]
        [InlineData("Id\tNombre\r\n1\tAna\r\n2\tLuis\r\n")]
        [InlineData("Id\tNombre\r1\tAna\r2\tLuis\r")]
        [InlineData("Id\tNombre\n1\tAna\n2\tLuis\n")]
        public void Parse_DistintosSeparadoresDeLinea_ProduceMismoResultado(string tsv)
        {
            var data = Parser(tsv);

            Assert.Equal(new[] { "Id", "Nombre" }, data.Columns);
            Assert.Equal(2, data.Rows.Count);
            Assert.Equal(new[] { "1", "Ana" }, data.Rows[0]);
            Assert.Equal(new[] { "2", "Luis" }, data.Rows[1]);
        }

        [Fact]
        public void Parse_ConCrLfFinalDeCierre_NoGeneraFilaFantasma()
        {
            var data = Parser("Id\tNombre\r\n1\tAna\r\n");

            Assert.Single(data.Rows);
        }

        [Fact]
        public void Parse_FilaConMenosColumnasQueElEncabezado_NoRellenaAqui()
        {
            // TsvParser 不会补位；它保留较短的行原样，由消费方
            // (ValuesScriptBuilder.AppendValuesBlock) 将缺失值视为 NULL。
            var data = Parser("Id\tNombre\tFecha\r\n1\tAna\r\n");

            Assert.Equal(new[] { "1", "Ana" }, data.Rows[0]);
        }

        [Fact]
        public void Parse_CeldaConSaltoDeLineaEmbebido_PartaLaFilaEnDos()
        {
            // 已知缺陷：TsvParser 先按行切分，再按列分词，因此单元格内的换行
            // （网格中的多行 nvarchar）会将一行拆开。此测试记录当前行为，而非认可它。
            var data = Parser("Id\tComentario\r\n1\tLinea1\nLinea2\r\n");

            Assert.Equal(2, data.Rows.Count);
            Assert.Equal(new[] { "1", "Linea1" }, data.Rows[0]);
            Assert.Equal(new[] { "Linea2" }, data.Rows[1]);
        }

        [Fact]
        public void Parse_CeldaConTabEmbebido_CorreLasColumnasSiguientes()
        {
            // 已知缺陷：单元格内的 TAB 会使其后的各列错位。
            var data = Parser("Id\tComentario\tExtra\r\n1\tA\tB\tC\r\n");

            Assert.Equal(new[] { "1", "A", "B", "C" }, data.Rows[0]);
        }

        [Fact]
        public void Parse_CeldaVaciaAlFinalDeLaFila_SeConserva()
        {
            var data = Parser("Id\tComentario\r\n1\t\r\n");

            Assert.Equal(new[] { "1", "" }, data.Rows[0]);
        }

        [Fact]
        public void Parse_TextoVacio_DevuelveResultadoVacio()
        {
            var data = Parser("");

            Assert.Empty(data.Columns);
            Assert.Empty(data.Rows);
        }

        private static ResultSetData Parser(string tsv) => TsvParser.Parse(tsv);
    }
}

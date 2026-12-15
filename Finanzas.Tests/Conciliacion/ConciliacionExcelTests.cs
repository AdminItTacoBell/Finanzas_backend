using System.Data;
using System.Data.Common;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Finanzas.Application.Conciliacion;
using Finanzas.Infrastructure.Conciliacion;

namespace Finanzas.Tests.Conciliacion;

public class ConciliacionExcelTests
{
    [Theory]
    [InlineData("CREDOMATIC")]
    [InlineData("VISANET")]
    public async Task DescargaMensual_EscribeElDetalleAntesDePedirOtraHojaYConservaElLibro(string proveedor)
    {
        var corte = new ConciliacionResponse(527, proveedor, "GTQ", "2026-11-01", "2026-11-30",
            1, default, default, 2004, "FINALIZADO", "", 1, "[1]", null);
        using var destino = new MemoryStream();
        string[] vistas = proveedor == "CREDOMATIC"
            ? ["CONCILIACION", "PENDIENTES", "SIN_REGISTRO", "RESTAURANTES", "BASE", "DIARIO", "LIQUIDACIONES", "DESCUENTOS", "RESUMEN"]
            : ["CONCILIACION", "PENDIENTES", "SIN_REGISTRO", "LIQUIDACIONES", "DEPOSITOS", "DESCUENTOS", "DIARIO", "RESTAURANTES", "RESUMEN"];

        async IAsyncEnumerable<(string, DbDataReader)> Datos()
        {
            await Task.CompletedTask;
            foreach (var vista in vistas)
            {
                using var tabla = new DataTable(vista);
                if (vista == "CONCILIACION")
                {
                    tabla.Columns.Add("noFactura");
                    tabla.Columns.Add("registrado", typeof(decimal));
                    for (var i = 1; i <= 1000; i++)
                        tabla.Rows.Add($"F{i:D6}", i + 0.25m);
                }

                using var lector = tabla.CreateDataReader();
                var inicio = destino.Length;
                yield return (vista, lector);
                if (vista == "CONCILIACION")
                    Assert.True(destino.Length > inicio, "La hoja completa sigue en memoria al solicitar la siguiente.");
            }
        }

        await ConciliacionConsultasSql.EscribirLibroAsync(destino, corte, new(1, [1], Consolidado: true),
            new Dictionary<string, string>(), Datos(), default);

        destino.Position = 0;
        using var libro = SpreadsheetDocument.Open(destino, false);
        var parte = libro.WorkbookPart!;
        var hojas = parte.Workbook.Descendants<Sheet>().ToArray();
        Assert.Equal(9, hojas.Length);
        Assert.Equal("Resumen", hojas[0].Name!.Value);
        Assert.NotNull(parte.WorkbookStylesPart!.Stylesheet);
        Assert.True(parte.Workbook.CalculationProperties!.FullCalculationOnLoad!.Value);
        foreach (var hoja in hojas)
            Assert.NotNull(((WorksheetPart)parte.GetPartById(hoja.Id!.Value!)).Worksheet.GetFirstChild<SheetData>());

        var detalle = hojas.Single(h => h.Name!.Value == "Conciliacion");
        var filas = ((WorksheetPart)parte.GetPartById(detalle.Id!.Value!)).Worksheet.Descendants<Row>().ToArray();
        Assert.Equal(1005, filas.Length);
        Assert.Equal("F000001", filas[4].Elements<Cell>().First().InnerText);
        Assert.Equal("F001000", filas[^2].Elements<Cell>().First().InnerText);
        Assert.Equal("1000.25", filas[^2].Elements<Cell>().Last().CellValue!.Text);
        Assert.Equal("SUM(B5:B1004)", filas[^1].Elements<Cell>().Last().CellFormula!.Text);
    }
}

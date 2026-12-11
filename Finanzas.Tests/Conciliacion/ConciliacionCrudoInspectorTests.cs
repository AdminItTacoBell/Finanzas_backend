using Finanzas.Infrastructure.Conciliacion;
using ClosedXML.Excel;
using Xunit;

namespace Finanzas.Tests.Conciliacion;

public sealed class ConciliacionCrudoInspectorTests
{
    [Fact]
    public void Visa_SeReconocePorEstructuraAunqueElNombreDigaCredomatic()
    {
        var result = ConciliacionCrudoInspector.Analyze("Credomatic.xlsx", Visa());
        Assert.Equal("VISANET", result.Proveedor);
        Assert.Equal("2026-10-26", result.FechaDocumento);
        Assert.Equal("2026-10-25", result.FechaVentaInicio);
        Assert.Equal(1, result.FilasTransaccion);
        Assert.Contains(result.Advertencias, a => a.Contains("todavía requieren"));
    }

    [Fact]
    public void Credomatic_FechaNumericaNoSeConfundeConSerialExcel()
    {
        var result = ConciliacionCrudoInspector.Analyze("Visa.xlsx", Credomatic());
        Assert.Equal("CREDOMATIC", result.Proveedor);
        Assert.Equal("2026-10-26", result.FechaDocumento);
        Assert.Equal("2026-10-25", result.FechaVentaInicio);
        Assert.Equal(1, result.FilasTransaccion);
    }

    [Fact]
    public void ArchivoRenombrado_MismoContenidoConservaHuella()
    {
        var bytes = Visa();
        Assert.Equal(ConciliacionCrudoInspector.Analyze("a.xlsx", bytes).HuellaArchivo,
            ConciliacionCrudoInspector.Analyze("b.xlsx", bytes).HuellaArchivo);
    }

    [Fact]
    public void FechaCierreVisaNoSustituyeFechaPagoDocumental()
    {
        var result = ConciliacionCrudoInspector.Analyze("Visa.xlsx", Visa(cierre: new DateTime(2026, 10, 25)));
        Assert.Equal("2026-10-26", result.FechaDocumento);
        Assert.Equal("2026-10-25", result.FechaVentaInicio);
    }

    [Fact]
    public void ReporteDeResultadosNoEsUnCrudo_SeRechaza()
    {
        using var book = new XLWorkbook();
        book.AddWorksheet("Conciliacion").Cell(1, 1).Value = "Resumen";
        Assert.Throws<InvalidOperationException>(() => ConciliacionCrudoInspector.Analyze("Visa.xlsx", Bytes(book)));
    }

    [Fact]
    public void VisaSinMovimientos_NoSeInventaFechaNiPagos()
    {
        var result = ConciliacionCrudoInspector.Analyze("Visa.xlsx", Visa(empty: true));
        Assert.Equal(0, result.FilasTransaccion);
        Assert.Null(result.FechaDocumento);
        Assert.Null(result.FechaVentaInicio);
    }

    [Fact]
    public void FechaDeVentaConFormula_SeRechazaSinEvaluarla()
        => Assert.Throws<InvalidOperationException>(() => ConciliacionCrudoInspector.Analyze("Visa.xlsx", Visa(formula: true)));

    [Fact]
    public void CrudoCredomaticConVariosDiasDocumentales_NoSeAceptaComoDiario()
        => Assert.Throws<InvalidOperationException>(() => ConciliacionCrudoInspector.Analyze("Credomatic.xlsx", Credomatic(multipleDates: true)));

    [Fact]
    public void Cancelacion_InterrumpeLaLectura()
    {
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => ConciliacionCrudoInspector.Analyze("Visa.xlsx", Visa(manyRows: true), cancel.Token));
    }

    internal static byte[] Visa(bool empty = false, bool formula = false, bool manyRows = false, DateTime? cierre = null)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("Original");
        Headers(sheet, 6, ["Fecha Pago", "Afiliación", "Tipo", "Lote", "Consumo"]);
        if (!empty) { sheet.Cell(7, 1).Value = new DateTime(2026, 10, 26); sheet.Cell(7, 3).Value = "PAGO"; }
        sheet.Cell(8, 1).Value = "Balance Pagos";
        Headers(sheet, 20, ["Fecha Cierre", "Afiliación", "Terminal", "Lote", "Tarjeta", "Fecha Venta", "Autorización", "Consumo"]);
        if (!empty)
        {
            sheet.Cell(21, 1).Value = cierre ?? new DateTime(2026, 10, 26);
            if (formula) sheet.Cell(21, 6).FormulaA1 = "TODAY()";
            else sheet.Cell(21, 6).Value = "25/10/2026";
        }
        Headers(sheet, manyRows ? 200 : 30, ["Fecha descuento", "Afiliación", "Monto", "Autorización"]);
        return Bytes(book);
    }

    internal static byte[] Credomatic(bool multipleDates = false)
    {
        using var book = new XLWorkbook(); var sheet = book.AddWorksheet("Detalle");
        Headers(sheet, 1, ["LIQUIDACION", "FECHA", "CODIGO", "LOTE", "NOCIERRE", "VENTA", "CANDOC", "COMISION", "PAGO", "FECHATRANS", "HORATRANS", "AUTORIZACION", "TARJETA", "MONTOTRANS", "TERMINAL", "TIPO_TRANS", "NOMBRE"]);
        sheet.Cell(2, 1).Value = "123"; sheet.Cell(2, 2).Value = 20261026; sheet.Cell(2, 10).Value = "2026-10-25";
        if (multipleDates) { sheet.Cell(3, 1).Value = "124"; sheet.Cell(3, 2).Value = 20261027; sheet.Cell(3, 10).Value = "2026-10-26"; }
        return Bytes(book);
    }
    private static void Headers(IXLWorksheet sheet, int row, string[] headers)
    {
        for (var col = 0; col < headers.Length; col++) sheet.Cell(row, col + 1).Value = headers[col];
    }
    private static byte[] Bytes(XLWorkbook book)
    {
        using var output = new MemoryStream(); book.SaveAs(output, new SaveOptions { EvaluateFormulasBeforeSaving = false }); return output.ToArray();
    }
}

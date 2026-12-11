using ClosedXML.Excel;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

public static partial class ExportacionesSalidasLote
{
    public static ArchivoSalidaLote ConstanciaCaja(DetalleSalidaLote lote)
    {
        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("CONSTANCIA");

        ws.Cell("A1").Value = "CONSTANCIA DE REPOSICION";
        ws.Range("A1:F1").Merge();
        ws.Cell("A1").Style.Font.Bold = true;
        ws.Cell("A1").Style.Font.FontSize = 16;
        ws.Cell("A1").Style.Font.FontColor = XLColor.White;
        ws.Cell("A1").Style.Fill.BackgroundColor = XLColor.FromHtml("#4C1177");
        ws.Cell("A1").Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        ws.Cell("A3").Value = "Numero lote";
        ws.Cell("B3").Value = lote.NumeroLote;
        ws.Cell("C3").Value = "Fecha generacion";
        ws.Cell("D3").Value = lote.FechaGeneracion;
        ws.Cell("D3").Style.DateFormat.Format = "dd/MM/yyyy HH:mm";
        ws.Cell("E3").Value = "Estado";
        ws.Cell("F3").Value = lote.EstadoSalida;

        ws.Cell("A4").Value = "Generado por";
        ws.Cell("B4").Value = lote.NombreGeneradoPor;
        ws.Cell("C4").Value = "Tipo salida";
        ws.Cell("D4").Value = "Reposicion de fondo";
        ws.Cell("E4").Value = "Monto total";
        ws.Cell("F4").Value = lote.MontoTotal;
        ws.Cell("F4").Style.NumberFormat.Format = "#,##0.00";

        ws.Cell("A5").Value = "Restaurante";
        ws.Cell("B5").Value = lote.NombreUbicacion;
        ws.Range("A5:B5").Style.Font.Bold = true;

        ws.Cell("A7").Value = "Liquidacion";
        ws.Cell("B7").Value = "Fecha liquidacion";
        ws.Cell("C7").Value = "Proveedor";
        ws.Cell("D7").Value = "Monto";
        ws.Cell("E7").Value = "Estado";
        ws.Cell("F7").Value = "Cuenta destino";
        ApplyExcelTableHeader(ws.Range("A7:F7"));

        var row = 8;
        foreach (var item in lote.Detalles)
        {
            ws.Cell(row, 1).Value = item.NumeroLiquidacion;
            ws.Cell(row, 2).Value = item.FechaLiquidacion;
            ws.Cell(row, 2).Style.DateFormat.Format = "dd/MM/yyyy";
            ws.Cell(row, 3).Value = item.Proveedor;
            ws.Cell(row, 4).Value = item.MontoIncluido;
            ws.Cell(row, 4).Style.NumberFormat.Format = "#,##0.00";
            ws.Cell(row, 5).Value = item.EstadoDetalle;
            ws.Cell(row, 6).Value = !string.IsNullOrWhiteSpace(item.NombreCuenta)
                ? $"{item.NombreCuenta} - {item.NumeroCuenta ?? ""}".Trim().TrimEnd('-').Trim()
                : item.NumeroCuenta ?? "";
            row++;
        }

        ApplyExcelBodyBorders(ws.Range(7, 1, Math.Max(row - 1, 7), 6));
        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        workbook.SaveAs(ms);
        return new ArchivoSalidaLote(
            ms.ToArray(),
            $"Constancia - Lote {lote.NumeroLote}.xlsx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    public static ArchivoSalidaLote ConstanciaOficina(DetalleSalidaLote lote)
    {
        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("CONSTANCIA");

        ws.Cell("A1").Value = "CONSTANCIA DE DESEMBOLSO VIATICOS OFICINA";
        ws.Range("A1:G1").Merge();
        ws.Range("A1:G1").Style.Font.Bold = true;
        ws.Range("A1:G1").Style.Font.FontSize = 14;
        ws.Range("A1:G1").Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        ws.Cell("A3").Value = "Numero lote";
        ws.Cell("B3").Value = lote.NumeroLote;
        ws.Cell("D3").Value = "Fecha generacion";
        ws.Cell("E3").Value = lote.FechaGeneracion;
        ws.Cell("E3").Style.DateFormat.Format = "dd/MM/yyyy HH:mm";
        ws.Cell("G3").Value = "Generado por";
        ws.Cell("H3").Value = lote.NombreGeneradoPor;

        ws.Cell("A4").Value = "Tipo salida";
        ws.Cell("B4").Value = "Viaticos Oficina";
        ws.Cell("D4").Value = "Facturas";
        ws.Cell("E4").Value = lote.CantidadRegistros;
        ws.Cell("G4").Value = "Monto total";
        ws.Cell("H4").Value = lote.MontoTotal;
        ws.Cell("H4").Style.NumberFormat.Format = "#,##0.00";

        if (!string.IsNullOrWhiteSpace(lote.Observaciones))
        {
            ws.Cell("A5").Value = "Observaciones";
            ws.Range("B5:H5").Merge();
            ws.Cell("B5").Value = lote.Observaciones;
        }

        var startRow = 7;
        var headers = new[]
        {
            "LIQUIDACION", "FECHA LIQUIDACION", "PROVEEDOR", "MONTO", "CUENTA BANCARIA", "BANCO", "ESTADO"
        };

        for (var i = 0; i < headers.Length; i++)
            ws.Cell(startRow, i + 1).Value = headers[i];

        ApplyExcelTableHeader(ws.Range(startRow, 1, startRow, headers.Length));

        var rowIndex = startRow + 1;
        foreach (var item in lote.Detalles)
        {
            ws.Cell(rowIndex, 1).Value = item.NumeroLiquidacion;
            ws.Cell(rowIndex, 2).Value = item.FechaLiquidacion;
            ws.Cell(rowIndex, 2).Style.DateFormat.Format = "dd/MM/yyyy";
            ws.Cell(rowIndex, 3).Value = item.Proveedor;
            ws.Cell(rowIndex, 4).Value = item.MontoIncluido;
            ws.Cell(rowIndex, 4).Style.NumberFormat.Format = "#,##0.00";
            ws.Cell(rowIndex, 5).Value = item.NumeroCuenta ?? "";
            ws.Cell(rowIndex, 6).Value = item.NombreBanco ?? "";
            ws.Cell(rowIndex, 7).Value = item.EstadoDetalle;
            rowIndex++;
        }

        ApplyExcelBodyBorders(ws.Range(startRow, 1, Math.Max(rowIndex - 1, startRow), headers.Length));
        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        workbook.SaveAs(ms);

        return new ArchivoSalidaLote(
            ms.ToArray(),
            $"{lote.NumeroLote}_constancia_viaticos_oficina.xlsx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    private static void ApplyExcelTableHeader(IXLRange range)
    {
        range.Style.Font.Bold = true;
        range.Style.Fill.BackgroundColor = XLColor.FromHtml("#4C1177");
        range.Style.Font.FontColor = XLColor.White;
        range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        range.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        range.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
    }

    private static void ApplyExcelBodyBorders(IXLRange range)
    {
        range.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        range.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        range.Style.Border.OutsideBorderColor = XLColor.FromHtml("#D8D1E8");
        range.Style.Border.InsideBorderColor = XLColor.FromHtml("#E7E1F3");
    }
}

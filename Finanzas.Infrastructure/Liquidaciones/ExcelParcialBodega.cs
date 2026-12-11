using ClosedXML.Excel;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

public static class ExcelParcialBodega
{
    public const string TipoContenido = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static byte[] Generar(string numeroCheque, ParcialBodega parcial)
    {
        using var libro = new XLWorkbook();
        var hoja = libro.Worksheets.Add("Liquidación parcial");
        hoja.Cell(1, 1).Value = $"Liquidación parcial {parcial.NumeroParcial:D2} - No. Cheque: {numeroCheque}";
        hoja.Range(1, 1, 1, 8).Merge().Style.Font.SetBold().Font.SetFontSize(14);
        string[] columnas = ["Fecha de registro", "Fecha de factura", "Serie", "Factura / documento", "Proveedor", "Concepto", "Monto", "Estado de aprobación"];
        for (var indice = 0; indice < columnas.Length; indice++)
            hoja.Cell(3, indice + 1).Value = columnas[indice];
        var encabezados = hoja.Range(3, 1, 3, columnas.Length);
        encabezados.Style.Fill.BackgroundColor = XLColor.FromHtml("#4C1177");
        encabezados.Style.Font.FontColor = XLColor.White;

        var fila = 4;
        foreach (var factura in parcial.Facturas)
        {
            hoja.Cell(fila, 1).Value = factura.FechaRegistro.Date;
            hoja.Cell(fila, 2).Value = factura.FechaFactura.Date;
            hoja.Cell(fila, 3).Value = factura.Serie ?? "";
            hoja.Cell(fila, 4).Value = factura.NumeroFactura;
            hoja.Cell(fila, 5).Value = factura.Proveedor;
            hoja.Cell(fila, 6).Value = factura.Concepto;
            hoja.Cell(fila, 7).Value = factura.Monto;
            hoja.Cell(fila, 8).Value = factura.Estado;
            fila++;
        }

        hoja.Cell(fila, 6).Value = "TOTAL REGISTRADO";
        hoja.Cell(fila, 7).Value = parcial.MontoRegistrado;
        hoja.Cell(fila + 1, 6).Value = "APROBADO FINANZAS";
        hoja.Cell(fila + 1, 7).Value = parcial.AprobadoFinanzas;
        hoja.Range(4, 7, fila + 1, 7).Style.NumberFormat.Format = "\"Q\" #,##0.00";
        hoja.Range(4, 1, fila - 1, 2).Style.DateFormat.Format = "dd/MM/yyyy";
        hoja.Columns(1, 8).AdjustToContents(10, 45);
        hoja.Column(8).Width = 26;
        hoja.SheetView.FreezeRows(3);

        using var contenido = new MemoryStream();
        libro.SaveAs(contenido);
        return contenido.ToArray();
    }
}

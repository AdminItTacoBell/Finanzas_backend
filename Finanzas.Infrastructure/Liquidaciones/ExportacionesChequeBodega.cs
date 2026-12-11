using ClosedXML.Excel;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

public static class ExportacionesChequeBodega
{
    private const string DetalleRechazadaGerente = "RECHAZADA_GERENTE";
    private const string DetalleRechazadaFinanzas = "RECHAZADA_FINANZAS";
    private const string DetalleAprobadaFinanzas = "APROBADA_FINANZAS";
    private const string DetalleAprobadoFinal = "APROBADO";

    public static ArchivoSalidaLote ReporteFacturas(DatosExportacionChequeBodega cheque)
    {
        var filas = cheque.Facturas;
        var fechaMin = filas.Count > 0 ? filas.Min(f => f.FechaEmision) : cheque.FechaAsignacion;
        var fechaMax = filas.Count > 0 ? filas.Max(f => f.FechaEmision) : cheque.FechaAsignacion;

        var filasAprobadas = filas
            .Where(f => IsDetalleAprobado(f.EstadoDetalle))
            .ToList();
        var filasRechazadas = filas
            .Where(f => string.Equals(f.EstadoDetalle, DetalleRechazadaGerente, StringComparison.OrdinalIgnoreCase)
                     || string.Equals(f.EstadoDetalle, DetalleRechazadaFinanzas, StringComparison.OrdinalIgnoreCase))
            .ToList();

        // Solo lo aprobado por Finanzas representa gasto real del cheque.
        // Lo rechazado se muestra para auditoria, pero no afecta total ni saldo.
        var totalAprobado = filasAprobadas.Sum(f => f.Monto);
        var totalRechazado = filasRechazadas.Sum(f => f.Monto);
        var saldoActual = cheque.MontoCheque - totalAprobado;
        var fileName = $"reporte-facturas_{cheque.NumeroCheque}_{fechaMin:yyyyMMdd}_{fechaMax:yyyyMMdd}.xlsx";

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Reporte");

        // — Fila 1: encabezados A–J + metadata cheque en K–M —
        ws.Cell(1, 1).Value = "Fecha Factura";
        ws.Cell(1, 2).Value = "Serie de Factura";
        ws.Cell(1, 3).Value = "Numero DTE";
        ws.Cell(1, 4).Value = "NIT del Emisor";
        ws.Cell(1, 5).Value = "Proveedor";
        ws.Cell(1, 6).Value = "Monto";
        ws.Cell(1, 7).Value = "Descripcion";
        ws.Cell(1, 8).Value = "Referencia";
        ws.Cell(1, 9).Value = "Liquida";
        ws.Cell(1, 10).Value = "Region";
        ws.Cell(1, 11).Value = "Departamento";
        ws.Cell(1, 12).Value = "Placa";
        ws.Cell(1, 13).Value = "Kilometraje";
        ws.Cell(1, 14).Value = "Estado";
        ws.Cell(1, 15).Value = $"Emision: {DateTime.Today:dd/MM/yyyy}";
        ws.Cell(1, 16).Value = $"#LOTE {cheque.NumeroCheque}";
        ws.Cell(1, 17).Value = cheque.MontoCheque;
        ws.Cell(1, 17).Style.NumberFormat.Format = "\"Q\"#,##0.00";

        var reporteEsFinal = cheque.Cerrado;
        ws.Cell(1, 18).Value = reporteEsFinal
            ? "REPORTE FINAL: cheque cerrado"
            : "REPORTE PARCIAL: el cheque aun esta abierto y pueden agregarse mas liquidaciones";
        ws.Cell(1, 18).Style.Font.Bold = true;
        ws.Cell(1, 18).Style.Font.FontColor = reporteEsFinal
            ? XLColor.FromHtml("#166534")
            : XLColor.FromHtml("#92400E");
        ws.Cell(1, 18).Style.Fill.BackgroundColor = reporteEsFinal
            ? XLColor.FromHtml("#DCFCE7")
            : XLColor.FromHtml("#FEF3C7");
        ws.Cell(1, 18).Style.Alignment.WrapText = true;

        ws.Row(1).Style.Font.Bold = true;

        // — Filas de datos a partir de fila 2 —
        void StyleSectionHeader(int row, string title, string backgroundColor, string fontColor)
        {
            ws.Range(row, 1, row, 14).Merge();
            ws.Cell(row, 1).Value = title;
            ws.Cell(row, 1).Style.Font.Bold = true;
            ws.Cell(row, 1).Style.Font.FontColor = XLColor.FromHtml(fontColor);
            ws.Cell(row, 1).Style.Fill.BackgroundColor = XLColor.FromHtml(backgroundColor);
        }

        void WriteDataRow(int row, FacturaReporteChequeBodega f, string estado, bool rejected = false)
        {
            ws.Cell(row, 1).Value = f.FechaEmision.Date;
            ws.Cell(row, 1).Style.DateFormat.Format = "dd/MM/yyyy";
            ws.Cell(row, 2).Value = f.Serie ?? string.Empty;
            ws.Cell(row, 3).Value = f.NumeroFactura;
            ws.Cell(row, 4).Value = f.NitEmisor;
            ws.Cell(row, 5).Value = f.Proveedor;
            ws.Cell(row, 6).Value = f.Monto;
            ws.Cell(row, 6).Style.NumberFormat.Format = "\"Q\"#,##0.00";
            ws.Cell(row, 7).Value = f.Descripcion;
            ws.Cell(row, 8).Value = f.Referencia ?? string.Empty;
            ws.Cell(row, 9).Value = f.Liquida;
            ws.Cell(row, 10).Value = f.Region;
            ws.Cell(row, 11).Value = f.Departamento;
            ws.Cell(row, 12).Value = f.NumeroPlaca ?? string.Empty;
            ws.Cell(row, 13).Value = f.Kilometraje.HasValue ? f.Kilometraje.Value.ToString() : string.Empty;
            ws.Cell(row, 14).Value = estado;
            ws.Cell(row, 14).Style.Font.Bold = true;

            if (rejected)
                ws.Range(row, 1, row, 14).Style.Font.FontColor = XLColor.FromHtml("#DC2626");
        }

        void StyleApprovedTotalCell(IXLCell cell)
        {
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.FromHtml("#166534");
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#DCFCE7");
        }

        var dataRow = 2;
        StyleSectionHeader(dataRow++, "LIQUIDACIONES APROBADAS", "#DCFCE7", "#166534");
        foreach (var f in filasAprobadas)
            WriteDataRow(dataRow++, f, "APROBADA");

        ws.Cell(dataRow, 2).Value = "ELABORADO POR USUARIO:";
        ws.Cell(dataRow, 2).Style.Font.Bold = true;
        ws.Cell(dataRow, 3).Value = cheque.ElaboradoPor;
        ws.Cell(dataRow, 3).Style.Font.Bold = true;
        ws.Cell(dataRow, 9).Value = "TOTAL APROBADO:";
        StyleApprovedTotalCell(ws.Cell(dataRow, 9));
        ws.Cell(dataRow, 10).Value = totalAprobado;
        ws.Cell(dataRow, 10).Style.NumberFormat.Format = "\"Q\"#,##0.00";
        StyleApprovedTotalCell(ws.Cell(dataRow, 10));
        ws.Cell(dataRow, 11).Value = "SALDO ACTUAL:";
        StyleApprovedTotalCell(ws.Cell(dataRow, 11));
        ws.Cell(dataRow, 12).Value = saldoActual;
        ws.Cell(dataRow, 12).Style.NumberFormat.Format = "\"Q\"#,##0.00";
        StyleApprovedTotalCell(ws.Cell(dataRow, 12));
        dataRow += 2;

        StyleSectionHeader(dataRow++, "LIQUIDACIONES RECHAZADAS (NO AFECTAN EL TOTAL NI EL SALDO)", "#FEE2E2", "#991B1B");
        foreach (var f in filasRechazadas)
            WriteDataRow(dataRow++, f, "RECHAZADA", rejected: true);

        ws.Cell(dataRow, 9).Value = "TOTAL RECHAZADAS:";
        ws.Cell(dataRow, 10).Value = totalRechazado;
        ws.Cell(dataRow, 10).Style.NumberFormat.Format = "\"Q\"#,##0.00";
        ws.Range(dataRow, 9, dataRow, 10).Style.Font.Bold = true;
        ws.Range(dataRow, 9, dataRow, 10).Style.Font.FontColor = XLColor.FromHtml("#991B1B");
        ws.Range(dataRow, 9, dataRow, 10).Style.Fill.BackgroundColor = XLColor.FromHtml("#FEE2E2");

        ws.Columns().AdjustToContents();
        ws.Column(18).Width = 48;

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return new ArchivoSalidaLote(
            ms.ToArray(),
            fileName,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    private static string NormalizeNitForGp(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var normalized = value.Trim().Replace(" ", string.Empty);
        if (string.Equals(normalized, "CF", StringComparison.OrdinalIgnoreCase)) return "CF";
        if (normalized.Contains('-')) return normalized;
        return normalized.Length > 1 ? $"{normalized[..^1]}-{normalized[^1]}" : normalized;
    }

    private static bool IsDetalleAprobado(string? estado)
        => string.Equals(estado, DetalleAprobadaFinanzas, StringComparison.OrdinalIgnoreCase)
           || string.Equals(estado, DetalleAprobadoFinal, StringComparison.OrdinalIgnoreCase);

    private static string BuildReciboGpSerie(string codigoUbicacion)
        => $"RECT{codigoUbicacion}";

    private static string BuildReciboGpDocument(
        string codigoUbicacion,
        string? numeroDocumento,
        int idDocumentoNoFiscal)
    {
        var correlativo = idDocumentoNoFiscal.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(numeroDocumento))
        {
            var ultimoGuion = numeroDocumento.LastIndexOf('-');
            if (ultimoGuion >= 0 && ultimoGuion < numeroDocumento.Length - 1)
            {
                var suffix = numeroDocumento[(ultimoGuion + 1)..].Trim();
                if (int.TryParse(suffix, out var numero))
                    correlativo = numero.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
                else if (!string.IsNullOrWhiteSpace(suffix))
                    correlativo = suffix;
            }
        }

        return $"{BuildReciboGpSerie(codigoUbicacion)}{correlativo}";
    }

    public static ArchivoSalidaLote CargaGp(DatosExportacionChequeBodega cheque)
    {
        var codigoUbicacion = cheque.CodigoUbicacion;
        const string lote = "BODEGA#2";
        const string usuarioGp = "N.Dieguez";

        var filas = cheque.Facturas
            .Where(f => IsDetalleAprobado(f.EstadoDetalle))
            .ToList();

        if (filas.Count == 0)
            throw new EscrituraChequeInvalidaException("El cheque no contiene facturas aprobadas para generar la carga GP.");

        var facturasSinCuenta = filas.Count(f => string.IsNullOrWhiteSpace(f.NumeroCuentaContable));
        if (facturasSinCuenta > 0)
            throw new EscrituraChequeInvalidaException(
                $"No se puede generar la carga GP: {facturasSinCuenta} factura(s) aprobada(s) no tienen cuenta contable configurada.");

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("GP");

        string[] encabezados =
        [
            "Tipo de documento", "codigo proveedor", "No. Documento", "Serie", "Fecha del documento", "Monto",
            "Cuenta Contable (Cargo)", "SUBTOTAL", "RESTAURANTE", "Tarjeta",
            "No. Comprobante", "Fecha Comprobante", "LOTE",
        ];
        for (var c = 0; c < encabezados.Length; c++)
            ws.Cell(1, c + 1).Value = encabezados[c];

        var encabezado = ws.Range(1, 1, 1, encabezados.Length);
        encabezado.Style.Font.Bold = true;
        encabezado.Style.Font.FontColor = XLColor.White;
        encabezado.Style.Fill.BackgroundColor = XLColor.FromHtml("#2E3192");
        foreach (var c in new[] { 1, 9, 10 })
        {
            ws.Cell(1, c).Style.Fill.BackgroundColor = XLColor.Yellow;
            ws.Cell(1, c).Style.Font.FontColor = XLColor.Black;
        }

        var row = 2;
        foreach (var f in filas)
        {
            var esDocumentoNoFiscal = f.IdDocumentoNoFiscal.HasValue;
            var numeroDocumento = esDocumentoNoFiscal
                ? BuildReciboGpDocument(codigoUbicacion, f.NumeroDocumentoNoFiscal, f.IdDocumentoNoFiscal!.Value)
                : f.NumeroFactura;
            var serieDocumento = esDocumentoNoFiscal
                ? BuildReciboGpSerie(codigoUbicacion)
                : f.Serie ?? string.Empty;

            ws.Cell(row, 1).Value = esDocumentoNoFiscal ? 3 : 1;
            ws.Cell(row, 2).Value = esDocumentoNoFiscal ? "RECIBO" : NormalizeNitForGp(f.NitEmisor);
            ws.Cell(row, 3).Value = numeroDocumento;
            ws.Cell(row, 4).Value = serieDocumento;
            ws.Cell(row, 5).Value = f.FechaEmision.Date;
            ws.Cell(row, 6).Value = f.Monto;
            ws.Cell(row, 7).Value = f.NumeroCuentaContable ?? string.Empty;
            // Monto sin IVA (12%), que es lo que GP registra como subtotal.
            ws.Cell(row, 8).Value = Math.Round(f.Monto / 1.12m, 2, MidpointRounding.AwayFromZero);
            ws.Cell(row, 9).Value = usuarioGp;
            ws.Cell(row, 10).Value = usuarioGp;
            ws.Cell(row, 11).Value = numeroDocumento;
            ws.Cell(row, 12).Value = f.FechaEmision.Date;
            ws.Cell(row, 13).Value = lote;
            row++;
        }

        if (row > 2)
        {
            ws.Range(2, 1, row - 1, 1).Style.Fill.BackgroundColor = XLColor.Yellow;
            ws.Range(2, 9, row - 1, 10).Style.Fill.BackgroundColor = XLColor.Yellow;
            ws.Range(2, 5, row - 1, 5).Style.DateFormat.Format = "d/M/yyyy";
            ws.Range(2, 12, row - 1, 12).Style.DateFormat.Format = "d/M/yyyy";
            ws.Range(2, 6, row - 1, 6).Style.NumberFormat.Format = "#,##0.00";
            ws.Range(2, 8, row - 1, 8).Style.NumberFormat.Format = "#,##0.00";
        }

        ws.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return new ArchivoSalidaLote(
            ms.ToArray(),
            $"carga-gp_{cheque.NumeroCheque}.xlsx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }
}

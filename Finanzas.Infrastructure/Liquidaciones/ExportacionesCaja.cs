using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

public static partial class ExportacionesSalidasLote
{
    private const string DetalleRechazado = "RECHAZADO";
    private const string DetalleAprobadaGerente = "APROBADA_GERENTE";
    private const string DetalleRechazadaGerente = "RECHAZADA_GERENTE";
    private const string DetalleAprobadaFinanzas = "APROBADA_FINANZAS";
    private const string DetalleRechazadaFinanzas = "RECHAZADA_FINANZAS";

    public static ArchivoSalidaLote CargaCaja(ExportacionLoteCaja header)
    {
        var liquidaciones = header.Liquidaciones;
        var facturas = header.Facturas;
        var liqIndex = liquidaciones.ToDictionary(l => l.IdLiquidacion);
        var lote = $"CCHSM {header.NumeroSemana}";

        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("CARGA");

        var headers = new[] {
            "Tipo de documento", "codigo proveedor", "No. Documento", "Serie",
            "Fecha del documento", "Monto", "Cuenta Contable (Cargo)", "SUBTOTAL",
            "RESTAURANTE", "Tarjeta", "No. Comprobante", "Fecha Comprobante", "LOTE"
        };
        for (var i = 0; i < headers.Length; i++)
            ws.Cell(1, i + 1).Value = headers[i];
        ApplyExcelTableHeader(ws.Range(1, 1, 1, headers.Length));

        var row = 2;
        foreach (var f in facturas.Where(f => f.MontoAprobado.HasValue))
        {
            if (!liqIndex.TryGetValue(f.IdLiquidacion, out var liq)) continue;
            var monto = f.MontoAprobado!.Value;
            var subtotal = Math.Round(monto / 1.12m, 2);
            var codigoRestaurante = SafeUbicacionCode(liq.CodigoUbicacion);
            var esRecibo = f.IdDocumentoNoFiscal.HasValue;
            var serieDocumento = esRecibo ? BuildReciboExportSerie(codigoRestaurante) : (f.Serie ?? "");
            var numeroDocumento = esRecibo
                ? BuildReciboExportDocument(codigoRestaurante, f.NumeroDocumento, f.IdDocumentoNoFiscal!.Value)
                : (f.NumeroFactura ?? "");
            var noComprobante = numeroDocumento;

            ws.Cell(row, 1).Value = esRecibo ? 3 : 1;
            ws.Cell(row, 2).Value = esRecibo ? "RECIBO" : NormalizeNit(f.NitEmisor);
            ws.Cell(row, 3).Value = numeroDocumento;
            ws.Cell(row, 4).Value = serieDocumento;
            if (f.FechaEmision.HasValue)
            {
                ws.Cell(row, 5).Value = f.FechaEmision.Value;
                ws.Cell(row, 5).Style.DateFormat.Format = "dd/MM/yyyy";
            }
            ws.Cell(row, 6).Value = monto;
            ws.Cell(row, 6).Style.NumberFormat.Format = "#,##0.00";
            ws.Cell(row, 7).Value = f.NumeroCuentaContable ?? "";
            ws.Cell(row, 8).Value = subtotal;
            ws.Cell(row, 8).Style.NumberFormat.Format = "#,##0.00";
            ws.Cell(row, 9).Value = codigoRestaurante;
            ws.Cell(row, 10).Value = codigoRestaurante;
            ws.Cell(row, 11).Value = noComprobante;
            if (f.FechaEmision.HasValue)
            {
                ws.Cell(row, 12).Value = f.FechaEmision.Value;
                ws.Cell(row, 12).Style.DateFormat.Format = "dd/MM/yyyy";
            }
            ws.Cell(row, 13).Value = lote;
            row++;
        }

        ApplyExcelBodyBorders(ws.Range(1, 1, Math.Max(row - 1, 1), headers.Length));
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        workbook.SaveAs(ms);
        return new ArchivoSalidaLote(
            ms.ToArray(),
            $"carga_{header.NumeroLote}.xlsx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    public static ArchivoSalidaLote BorradorCaja(ExportacionLoteCaja header) => BorradorCaja(header, null);

    public static ArchivoSalidaLote BorradorCaja(ExportacionLoteCaja header, DateTime? fechaLiquidacion)
    {
        var liquidaciones = header.Liquidaciones;
        var facturas = header.Facturas;
        var chequesPorUbicacion = header.ChequesPorUbicacion;
        using var workbook = new XLWorkbook();
        var colHeaders = new[]
        {
            "FECHA FAC.", "SERIE", "No. FACTURA O RECIBO", "NIT", "PROVEEDOR",
            "TOTAL FACTURA", "DESCRIPCION DEL GASTO", "APROBACION GA",
            "COMENTARIO DE RECHAZO", "TIPO DE GASTO", "APROBACION CONTA", "COMENTARIO"
        };

        foreach (var tiendaGroup in liquidaciones.GroupBy(l => SafeUbicacionCode(l.CodigoUbicacion)).OrderBy(g => g.Key))
        {
            var tiendaLiqs = tiendaGroup.ToList();
            var primera = tiendaLiqs.First();
            var ws = workbook.Worksheets.Add(BuildWorksheetName("BORRADOR", primera.CodigoUbicacion));

            ws.Cell("A1").Value = SafeUbicacionCode(primera.CodigoUbicacion);
            ws.Cell("B1").Value = fechaLiquidacion is DateTime fecha ? $"FECHA {fecha:dd/MM/yyyy}" : $"SEMANA {header.NumeroSemana}";
            ws.Cell("C1").Value = $"ANIO {header.SemanaInicio.Year}";
            ws.Cell("G1").Value = "LEYENDA: UNICAMENTE SE REINTEGRAN LOS GASTOS PAGADOS EN EFECTIVO.";
            ws.Range("A1:L1").Style.Font.Bold = true;

            ws.Cell("B2").Value = fechaLiquidacion is DateTime dia ? $"LIQUIDACIONES DEL {dia:dd/MM/yyyy}"
                : $"DEL {header.SemanaInicio:dd/MM/yyyy} AL {header.SemanaFin:dd/MM/yyyy}";
            ws.Range("A4:G4").Merge();
            ws.Range("H4:I4").Merge();
            ws.Range("J4:L4").Merge();
            ws.Cell("A4").Value = "INFORMACION DEL RESTAURANTE";
            ws.Cell("H4").Value = "INFORMACION G.A.";
            ws.Cell("J4").Value = "INFORMACION ANALISTA CONTABLE";
            ws.Range("A4:L4").Style.Font.Bold = true;
            ws.Range("A4:L4").Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            ws.Range("A4:G4").Style.Fill.BackgroundColor = XLColor.FromHtml("#FCD34D");
            ws.Range("H4:I4").Style.Fill.BackgroundColor = XLColor.FromHtml("#C7EACD");
            ws.Range("J4:L4").Style.Fill.BackgroundColor = XLColor.FromHtml("#CDEBF8");

            for (var i = 0; i < colHeaders.Length; i++)
                ws.Cell(5, i + 1).Value = colHeaders[i];
            ApplyExcelTableHeader(ws.Range(5, 1, 5, colHeaders.Length));
            ws.Range("A5:F5").Style.Fill.BackgroundColor = XLColor.FromHtml("#D5E3F4");
            ws.Range("G5:G5").Style.Fill.BackgroundColor = XLColor.FromHtml("#FBBF24");
            ws.Range("H5:I5").Style.Fill.BackgroundColor = XLColor.FromHtml("#DCFCE7");
            ws.Range("J5:L5").Style.Fill.BackgroundColor = XLColor.FromHtml("#D9F0FB");
            ws.Range(5, 1, 5, colHeaders.Length).Style.Font.FontColor = XLColor.Black;

            var idLiqsTienda = tiendaLiqs.Select(l => l.IdLiquidacion).ToHashSet();
            var facsTienda = facturas.Where(f => idLiqsTienda.Contains(f.IdLiquidacion)).ToList();
            decimal totalGastos = 0;
            var dataRow = 6;

            foreach (var f in facsTienda)
            {
                var monto = f.MontoAprobado ?? f.Monto;
                if (!IsRejectedDetail(f.EstadoDetalle))
                    totalGastos += monto;

                if (f.FechaEmision.HasValue)
                {
                    ws.Cell(dataRow, 1).Value = f.FechaEmision.Value;
                    ws.Cell(dataRow, 1).Style.DateFormat.Format = "dd/MM/yyyy";
                }

                ws.Cell(dataRow, 2).Value = f.Serie ?? "";
                ws.Cell(dataRow, 3).Value = f.NumeroFactura ?? f.Concepto;
                ws.Cell(dataRow, 4).Value = NormalizeNit(f.NitEmisor);
                ws.Cell(dataRow, 5).Value = f.NombreEmisor ?? "";
                ws.Cell(dataRow, 6).Value = monto;
                ws.Cell(dataRow, 6).Style.NumberFormat.Format = "#,##0.00";
                ws.Cell(dataRow, 7).Value = f.Concepto;
                ws.Cell(dataRow, 8).Value = MapGerenciaEstado(f.EstadoDetalle);
                ws.Cell(dataRow, 9).Value = f.MotivoRechazo ?? "";
                ws.Cell(dataRow, 10).Value = f.DescripcionCuenta ?? "";
                ws.Cell(dataRow, 11).Value = MapContaEstado(f.EstadoDetalle);
                ws.Cell(dataRow, 12).Value = "";
                dataRow++;
            }

            var fondo = chequesPorUbicacion.TryGetValue(primera.IdUbicacion, out var montoCheque) ? montoCheque : 0m;
            var totalRow = dataRow + 3;
            var gerenteRow = totalRow + 1;
            var netoRow = gerenteRow + 1;

            ws.Cell(totalRow, 4).Value = "( - ) TOTAL GASTOS EN CAJA CHICA";
            ws.Cell(totalRow, 6).Value = totalGastos;
            ws.Cell(totalRow, 6).Style.NumberFormat.Format = "#,##0.00";

            ws.Cell(gerenteRow, 1).Value = "GERENTE:";
            ws.Cell(gerenteRow, 2).Value = primera.NombreSolicitante;
            ws.Cell(gerenteRow, 1).Style.Font.Bold = true;
            ws.Cell(gerenteRow, 4).Value = "FONDO TOTAL DE CAJA CHICA";
            ws.Cell(gerenteRow, 6).Value = fondo;
            ws.Cell(gerenteRow, 6).Style.NumberFormat.Format = "#,##0.00";

            ws.Cell(netoRow, 4).Value = "VALOR NETO EN CAJA CHICA";
            ws.Cell(netoRow, 6).Value = fondo - totalGastos;
            ws.Cell(netoRow, 6).Style.NumberFormat.Format = "#,##0.00";

            ApplyExcelBodyBorders(ws.Range(5, 1, Math.Max(netoRow, 5), 12));
            ws.Columns().AdjustToContents();
            ws.Column(1).Width = 14;
            ws.Column(2).Width = 14;
            ws.Column(3).Width = 18;
            ws.Column(4).Width = 14;
            ws.Column(5).Width = 30;
            ws.Column(6).Width = 14;
            ws.Column(7).Width = 48;
            ws.Column(8).Width = 16;
            ws.Column(9).Width = 28;
            ws.Column(10).Width = 24;
            ws.Column(11).Width = 18;
            ws.Column(12).Width = 28;
        }

        using var ms = new MemoryStream();
        workbook.SaveAs(ms);
        var tiendaCodes = liquidaciones.Select(l => SafeUbicacionCode(l.CodigoUbicacion)).Distinct().OrderBy(c => c).ToList();
        var nombreBorrador = fechaLiquidacion is DateTime fechaBorrador
            ? $"borrador_gerente_{tiendaCodes[0]}_{fechaBorrador:yyyyMMdd}.xlsx"
            : tiendaCodes.Count == 1
            ? $"borrador_gerente_{tiendaCodes[0]}_SM{header.NumeroSemana:00}.xlsx"
            : $"borrador_gerentes_SM{header.NumeroSemana:00}.xlsx";
        return new ArchivoSalidaLote(
            ms.ToArray(),
            nombreBorrador,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    public static ArchivoSalidaLote BancoCaja(ExportacionLoteCaja header)
    {
        var liquidaciones = header.Liquidaciones;
        var porTienda = liquidaciones
            .GroupBy(l => l.IdUbicacion)
            .Select(g => new
            {
                g.First().IdUbicacion,
                g.First().CodigoUbicacion,
                g.First().NombreUbicacion,
                g.First().NombreSolicitante,
                g.First().NombreAprobador,
                g.First().CorreoUbicacion,
                g.First().CodigoEmpleadoUbicacion,
                g.First().NumeroCuentaBancaria,
                Monto = g.Sum(x => x.MontoIncluido),
            })
            .OrderBy(t => t.CodigoUbicacion)
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine("NO,CUENTA,DEPTO,NOMBRE,DESCRIPCION,E-MAIL,NO DE DOCUMENTO,MONTO,Responsable por Area");
        var totalPagar = 0m;

        foreach (var t in porTienda)
        {
            var codigoUbicacion = SafeUbicacionCode(t.CodigoUbicacion);
            var depto = string.IsNullOrWhiteSpace(t.CodigoEmpleadoUbicacion)
                ? codigoUbicacion
                : $"{t.IdUbicacion}-{t.CodigoEmpleadoUbicacion}";
            var responsable = string.IsNullOrWhiteSpace(t.NombreAprobador) ? "FINANZAS" : t.NombreAprobador!;
            var descripcion = $"{FirstWord(responsable).ToUpperInvariant()} SM{header.NumeroSemana:00}";
            var cuenta = string.IsNullOrWhiteSpace(t.NumeroCuentaBancaria)
                ? $"PENDIENTE-{codigoUbicacion}"
                : t.NumeroCuentaBancaria!;
            var correo = string.IsNullOrWhiteSpace(t.CorreoUbicacion)
                ? $"{codigoUbicacion.ToLowerInvariant()}@tacobell.com.gt"
                : t.CorreoUbicacion!;
            var nombre = string.IsNullOrWhiteSpace(t.NombreSolicitante) ? t.NombreUbicacion : t.NombreSolicitante;

            sb.AppendLine(string.Join(",",
                1,
                CsvField(cuenta),
                CsvField(depto),
                CsvField(nombre),
                CsvField(descripcion),
                CsvField(correo),
                CsvField(descripcion),
                CsvField(t.Monto.ToString("0.00", CultureInfo.InvariantCulture)),
                CsvField(responsable)));

            totalPagar += t.Monto;
        }

        sb.AppendLine();
        sb.AppendLine(string.Join(",",
            CsvField(string.Empty),
            CsvField(string.Empty),
            CsvField(string.Empty),
            CsvField("TOTAL A PAGAR"),
            CsvField(string.Empty),
            CsvField(string.Empty),
            CsvField(string.Empty),
            CsvField(totalPagar.ToString("0.00", CultureInfo.InvariantCulture)),
            CsvField(string.Empty)));

        return new ArchivoSalidaLote(
            Encoding.UTF8.GetBytes(sb.ToString()),
            $"pago_banco_SM{header.NumeroSemana:00}.csv",
            "text/csv");
    }

    public static ArchivoSalidaLote BancoAreaCaja(ExportacionLoteCaja header)
    {
        var liquidaciones = header.Liquidaciones;
        var porArea = liquidaciones
            .GroupBy(l => string.IsNullOrWhiteSpace(l.NombreAprobador) ? "FINANZAS" : l.NombreAprobador!)
            .Select(g => new
            {
                NombreAprobador = g.Key,
                Monto = g.Sum(x => x.MontoIncluido),
            })
            .OrderBy(a => a.NombreAprobador)
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine("NO,CUENTA,DEPTO,NOMBRE,DESCRIPCION,E-MAIL,NO DE DOCUMENTO,MONTO,Responsable por Area");
        var totalPagar = 0m;
        var no = 1;

        foreach (var a in porArea)
        {
            var responsable = a.NombreAprobador;
            var descripcion = $"{FirstWord(responsable).ToUpperInvariant()} SM{header.NumeroSemana:00}";

            sb.AppendLine(string.Join(",",
                no++,
                CsvField(string.Empty),
                CsvField(string.Empty),
                CsvField(responsable),
                CsvField(descripcion),
                CsvField(string.Empty),
                CsvField(descripcion),
                CsvField(a.Monto.ToString("0.00", CultureInfo.InvariantCulture)),
                CsvField(responsable)));

            totalPagar += a.Monto;
        }

        sb.AppendLine();
        sb.AppendLine(string.Join(",",
            CsvField(string.Empty),
            CsvField(string.Empty),
            CsvField(string.Empty),
            CsvField("TOTAL A PAGAR"),
            CsvField(string.Empty),
            CsvField(string.Empty),
            CsvField(string.Empty),
            CsvField(totalPagar.ToString("0.00", CultureInfo.InvariantCulture)),
            CsvField(string.Empty)));

        return new ArchivoSalidaLote(
            Encoding.UTF8.GetBytes(sb.ToString()),
            $"pago_banco_area_SM{header.NumeroSemana:00}.csv",
            "text/csv");
    }

    private static string SafeUbicacionCode(string? codigoUbicacion)
    {
        if (string.IsNullOrWhiteSpace(codigoUbicacion)) return "TB00";
        var trimmed = codigoUbicacion.Trim().ToUpperInvariant();
        return int.TryParse(trimmed, out var numericCode) ? $"TB{numericCode:00}" : trimmed;
    }

    private static string BuildWorksheetName(string prefix, string? code)
    {
        var raw = $"{prefix} {SafeUbicacionCode(code)}";
        var cleaned = new string(raw.Where(ch => ch != ':' && ch != '\\' && ch != '/' && ch != '?' && ch != '*' && ch != '[' && ch != ']').ToArray());
        return cleaned.Length > 31 ? cleaned[..31] : cleaned;
    }

    private static bool IsRejectedDetail(string? estadoDetalle)
        => string.Equals(estadoDetalle, DetalleRechazado, StringComparison.OrdinalIgnoreCase)
            || string.Equals(estadoDetalle, DetalleRechazadaGerente, StringComparison.OrdinalIgnoreCase)
            || string.Equals(estadoDetalle, DetalleRechazadaFinanzas, StringComparison.OrdinalIgnoreCase);

    private static string MapGerenciaEstado(string? estadoDetalle)
    {
        if (string.Equals(estadoDetalle, DetalleRechazadaGerente, StringComparison.OrdinalIgnoreCase))
            return "RECHAZADO";
        if (string.Equals(estadoDetalle, DetalleAprobadaGerente, StringComparison.OrdinalIgnoreCase)
            || string.Equals(estadoDetalle, DetalleAprobadaFinanzas, StringComparison.OrdinalIgnoreCase))
            return "APROBADO";
        return "";
    }

    private static string MapContaEstado(string? estadoDetalle)
    {
        if (string.Equals(estadoDetalle, DetalleRechazadaFinanzas, StringComparison.OrdinalIgnoreCase))
            return "RECHAZADO";
        if (string.Equals(estadoDetalle, DetalleAprobadaFinanzas, StringComparison.OrdinalIgnoreCase))
            return "APROBADO";
        return "";
    }

    private static string FirstWord(string value)
        => value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? value;
}

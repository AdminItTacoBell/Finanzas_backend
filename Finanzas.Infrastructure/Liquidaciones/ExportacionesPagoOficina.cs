using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using Finanzas.Application.Liquidaciones;

namespace Finanzas.Infrastructure.Liquidaciones;

public static partial class ExportacionesSalidasLote
{
    public static ArchivoSalidaLote CargaOficina(ExportacionLoteOficina header)
    {
        var liquidaciones = header.Liquidaciones;
        using var workbook = new XLWorkbook();

        var carga = workbook.Worksheets.Add("CARGA");
        var headers = new[]
        {
            "Tipo de documento", "codigo proveedor", "No. Documento", "Serie", "Fecha del documento", "Monto",
            "Cuenta Contable (Cargo)", "SUBTOTAL", "EMPLEADO", "Tarjeta", "No. Comprobante", "Fecha Comprobante", "LOTE"
        };

        for (var i = 0; i < headers.Length; i++)
            carga.Cell(1, i + 1).Value = headers[i];
        ApplyExcelTableHeader(carga.Range(1, 1, 1, headers.Length));

        var row = 2;
        foreach (var factura in header.Facturas)
        {
            var liquidacion = liquidaciones.First(x => x.IdLiquidacion == factura.IdLiquidacion);
            var monto = factura.MontoAprobado ?? factura.Monto;
            var subtotal = Math.Round(monto / 1.12m, 2);
            var esRecibo = factura.IdDocumentoNoFiscal.HasValue;
            var serieDocumento = esRecibo ? BuildReciboExportSerie(liquidacion.CodigoUbicacion) : (factura.Serie ?? "");
            var numeroDocumento = esRecibo
                ? BuildReciboExportDocument(liquidacion.CodigoUbicacion, factura.NumeroDocumento, factura.IdDocumentoNoFiscal!.Value)
                : (factura.NumeroFactura ?? "");
            carga.Cell(row, 1).Value = esRecibo ? 3 : 1;
            carga.Cell(row, 2).Value = esRecibo ? "RECIBO" : NormalizeNit(factura.NitEmisor);
            carga.Cell(row, 3).Value = numeroDocumento;
            carga.Cell(row, 4).Value = serieDocumento;
            if (factura.FechaEmision.HasValue)
            {
                carga.Cell(row, 5).Value = factura.FechaEmision.Value;
                carga.Cell(row, 5).Style.DateFormat.Format = "dd/MM/yyyy";
            }
            carga.Cell(row, 6).Value = monto;
            carga.Cell(row, 6).Style.NumberFormat.Format = "#,##0.00";
            carga.Cell(row, 7).Value = factura.NumeroCuentaContable ?? "";
            carga.Cell(row, 8).Value = subtotal;
            carga.Cell(row, 8).Style.NumberFormat.Format = "#,##0.00";
            carga.Cell(row, 9).Value = AbbreviateEmployeeName(liquidacion.NombreSolicitante);
            carga.Cell(row, 10).Value = AbbreviateEmployeeName(liquidacion.NombreSolicitante);
            carga.Cell(row, 11).Value = numeroDocumento;
            if (factura.FechaEmision.HasValue)
            {
                carga.Cell(row, 12).Value = factura.FechaEmision.Value;
                carga.Cell(row, 12).Style.DateFormat.Format = "dd/MM/yyyy";
            }
            var numeroSemanaLote = factura.NumeroSemanaFactura ?? liquidacion.NumeroSemana;
            carga.Cell(row, 13).Value = numeroSemanaLote.HasValue
                ? $"COMBSM{numeroSemanaLote.Value}"
                : $"COMB{header.NumeroSemanaLabel}";
            row++;
        }

        ApplyExcelBodyBorders(carga.Range(1, 1, Math.Max(row - 1, 1), headers.Length));
        carga.Columns().AdjustToContents();

        var tarjetas = workbook.Worksheets.Add("TARJETAS");
        var tarjetasHeaders = new[]
        {
            "DEPARTAMENTO", "NOMBRE", "TARJETA", "CODIGOS DE NOMENCLATURA POR DEPARTAMENTOS", "CORREO"
        };

        for (var i = 0; i < tarjetasHeaders.Length; i++)
            tarjetas.Cell(1, i + 1).Value = tarjetasHeaders[i];
        ApplyExcelTableHeader(tarjetas.Range(1, 1, 1, tarjetasHeaders.Length));

        row = 2;
        foreach (var liquidacion in liquidaciones.GroupBy(x => x.CodigoEmpleado ?? x.NombreSolicitante).Select(g => g.First()).OrderBy(x => x.NombreSolicitante))
        {
            tarjetas.Cell(row, 1).Value = "";
            tarjetas.Cell(row, 2).Value = liquidacion.NombreSolicitante;
            tarjetas.Cell(row, 3).Value = AbbreviateEmployeeName(liquidacion.NombreSolicitante);
            tarjetas.Cell(row, 4).Value = liquidacion.CodigoEmpleado ?? "";
            tarjetas.Cell(row, 5).Value = liquidacion.CorreoSolicitante ?? "";
            row++;
        }

        ApplyExcelBodyBorders(tarjetas.Range(1, 1, Math.Max(row - 1, 1), tarjetasHeaders.Length));
        tarjetas.Columns().AdjustToContents();

        using var ms = new MemoryStream();
        workbook.SaveAs(ms);
        return new ArchivoSalidaLote(
            ms.ToArray(),
            $"{header.NumeroLote}_carga_viaticos_oficina.xlsx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    public static ArchivoSalidaLote PagoOficina(ExportacionLoteOficina header)
    {
        var pagos = header.Liquidaciones
            .GroupBy(x => new
            {
                x.NombreSolicitante,
                x.CodigoEmpleado,
                x.CorreoSolicitante,
                x.NumeroCuenta,
            })
            .Select(g => new
            {
                g.Key.NombreSolicitante,
                g.Key.CodigoEmpleado,
                g.Key.CorreoSolicitante,
                g.Key.NumeroCuenta,
                Monto = g.Sum(x => x.MontoIncluido),
            })
            .OrderBy(x => x.NombreSolicitante)
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine("MONETARIO,CUENTA,CODIGOS,NOMBRE,MONTO,DESCRIPCION,E-MAIL");

        decimal total = 0;
        foreach (var item in pagos)
        {
            sb.AppendLine(string.Join(",",
                CsvField("1"),
                CsvField(string.IsNullOrWhiteSpace(item.NumeroCuenta) ? "PENDIENTE" : item.NumeroCuenta),
                CsvField(item.CodigoEmpleado ?? ""),
                CsvField(item.NombreSolicitante),
                CsvField(item.Monto.ToString("0.00", CultureInfo.InvariantCulture)),
                CsvField($"VIATICOS CAR {header.NumeroSemanaLabel}"),
                CsvField(item.CorreoSolicitante)));
            total += item.Monto;
        }

        sb.AppendLine();
        sb.AppendLine(string.Join(",",
            CsvField(""),
            CsvField(""),
            CsvField(""),
            CsvField("TOTAL A PAGAR"),
            CsvField(total.ToString("0.00", CultureInfo.InvariantCulture)),
            CsvField(""),
            CsvField("")));

        return new ArchivoSalidaLote(
            Encoding.UTF8.GetBytes(sb.ToString()),
            $"{header.NumeroLote}_pago_viaticos_oficina.csv",
            "text/csv");
    }

    private static string BuildReciboExportSerie(string? codigoUbicacion)
        => $"RECT{codigoUbicacion ?? ""}";

    private static string BuildReciboExportDocument(string? codigoUbicacion, string? numeroDocumento, int idDocumentoNoFiscal)
    {
        var correlativo = idDocumentoNoFiscal.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);

        if (!string.IsNullOrWhiteSpace(numeroDocumento))
        {
            var ultimoGuion = numeroDocumento.LastIndexOf('-');
            if (ultimoGuion >= 0 && ultimoGuion < numeroDocumento.Length - 1)
            {
                var rawSuffix = numeroDocumento[(ultimoGuion + 1)..].Trim();
                if (!string.IsNullOrWhiteSpace(rawSuffix))
                {
                    var normalizedSuffix = rawSuffix.TrimStart('0');
                    if (string.IsNullOrWhiteSpace(normalizedSuffix))
                        correlativo = "00";
                    else if (int.TryParse(normalizedSuffix, out var numero))
                        correlativo = numero.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
                    else
                        correlativo = rawSuffix;
                }
            }
        }

        return $"{BuildReciboExportSerie(codigoUbicacion)}{correlativo}";
    }

    private static string NormalizeNit(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var trimmed = value.Trim().Replace(" ", "");
        if (trimmed.Contains('-')) return trimmed;
        return trimmed.Length > 1 ? $"{trimmed[..^1]}-{trimmed[^1]}" : trimmed;
    }

    private static string AbbreviateEmployeeName(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return "";
        var parts = fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "";
        var initial = char.ToUpperInvariant(parts[0][0]);
        if (parts.Length == 1) return initial.ToString();
        var apellidoIndex = parts.Length >= 4 ? 2 : 1;
        var apellido = parts[apellidoIndex];
        var capitalizado = char.ToUpperInvariant(apellido[0]) + (apellido.Length > 1 ? apellido[1..].ToLowerInvariant() : "");
        return $"{initial}.{capitalizado}";
    }

    private static string CsvField(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }
}

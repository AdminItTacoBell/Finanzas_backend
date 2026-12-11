using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Finanzas.Application.Conciliacion;
using ClosedXML.Excel;

namespace Finanzas.Infrastructure.Conciliacion;

// Inspeccion estructural y de fechas, NO validacion monetaria ni conciliacion.
// No confiar en el nombre del archivo para identificar proveedor, periodo o duplicados.
internal static class ConciliacionCrudoInspector
{
    private static readonly string[] ColumnasCredomatic =
        ["FECHA","CODIGO","VENTA","COMISION","PAGO","FECHATRANS","HORATRANS","AUTORIZACION","TARJETA","MONTOTRANS"];
    internal static bool EsCabeceraCredomatic(IXLWorksheet sheet,int row,int lastCol,string token)
    {
        if(token=="LIQUIDACION") return true;
        if(token is not ("CANDOC" or "LOTE" or "NOCIERRE" or "NOMBRE" or "TIPOTRANS" or "TERMINAL") &&
           Array.IndexOf(ColumnasCredomatic,token)<0) return false;
        return Enumerable.Range(1,lastCol).Any(col=>sheet.Cell(row,col) is {DataType: XLDataType.Text,HasFormula:false} cell &&
            Key(cell.GetString())=="MONTOTRANS");
    }
    internal static IXLCell? PrimeraCelda(IXLWorksheet sheet,int row) =>
        sheet.Row(row).FirstCellUsed(XLCellsUsedOptions.Contents);
    internal static ConciliacionCrudoAnalisisResponse Analyze(string name, byte[] bytes, CancellationToken ct = default)
        => Leer(name, bytes, (_, analysis) => analysis, ct);

    internal static T Leer<T>(string name, byte[] bytes, Func<XLWorkbook, ConciliacionCrudoAnalisisResponse, T> procesar, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var expandido = ConciliacionConsultasSql.ValidateContainer(name, bytes, reconocerCredomatic: true);
        try
        {
            using var workbook = ConciliacionLibroCrudo.Abrir(bytes, ct);
            var analysis = Inspect(workbook, Path.GetFileName(name.Replace('\\', '/')), bytes, expandido, ct);
            return procesar(workbook, analysis);
        }
        catch (OperationCanceledException) { throw; }
        catch (InvalidOperationException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidOperationException("No se pudo leer el Excel. Usa el archivo crudo original del portal, sin modificarlo.", ex);
        }
    }

    private static ConciliacionCrudoAnalisisResponse Inspect(XLWorkbook workbook, string name, byte[] bytes, long expandido, CancellationToken ct)
    {
        var providers = new HashSet<string>();
        var dates = new HashSet<DateTime>();
        var sales = new HashSet<DateTime>();
        var sections = new HashSet<string>();
        var count = 0;
        if (workbook.Worksheets.Count > 20) throw new InvalidOperationException("El crudo contiene demasiadas hojas.");
        foreach (var sheet in workbook.Worksheets)
        {
            var lastRow = sheet.LastRowUsed(XLCellsUsedOptions.Contents)?.RowNumber() ?? 0;
            var lastCol = sheet.LastColumnUsed(XLCellsUsedOptions.Contents)?.ColumnNumber() ?? 0;
            if (lastRow > 250000 || lastCol > 100)
                throw new InvalidOperationException("El archivo excede el tamaño de lectura permitido para un crudo diario.");
            Dictionary<string, int>? headers = null;
            var mode = "";
            for (var row = 1; row <= lastRow; row++)
            {
                if (row % 128 == 0) ct.ThrowIfCancellationRequested();
                var first = sheet.Cell(row, 1);
                var token = first.DataType == XLDataType.Text && !first.HasFormula ? Key(first.GetString()) : "";
                var dataCell=first.IsEmpty() && (mode=="" || mode=="CREDOMATIC") ? PrimeraCelda(sheet,row) : first;
                var credoToken=dataCell is {DataType: XLDataType.Text, HasFormula: false} && dataCell.Address.ColumnNumber!=1
                    ? Key(dataCell.GetString()) : token;
                if (token is "PAGOS" or "DETALLE" or "DESCUENTOS") { mode = ""; headers = null; continue; }
                string? detected = token switch
                {
                    "LIQUIDACION" => "CREDOMATIC",
                    "FECHAPAGO" => "PAGOS",
                    "FECHACIERRE" => "DETALLE",
                    "FECHADESCUENTO" => "DESCUENTOS",
                    _ => EsCabeceraCredomatic(sheet,row,lastCol,credoToken) ? "CREDOMATIC" : null,
                };
                if (detected is not null)
                {
                    if (detected != "CREDOMATIC" && expandido > ConciliacionConsultasSql.MaximoExpandidoDiario)
                        throw new InvalidOperationException("El crudo de Visa supera el límite de 80 MiB descomprimidos.");
                    var candidate = new Dictionary<string, int>();
                    for (var col = 1; col <= lastCol; col++)
                    {
                        var cell = sheet.Cell(row, col);
                        if (cell.HasFormula) throw new InvalidOperationException("Los encabezados del crudo no deben contener fórmulas.");
                        var key = Key(cell.GetString());
                        if (key.Length > 0) candidate.TryAdd(key, col);
                    }
                    var required = detected switch
                    {
                        "CREDOMATIC" => ColumnasCredomatic,
                        "PAGOS" => new[] { "FECHAPAGO", "AFILIACION", "TIPO", "LOTE", "CONSUMO" },
                        "DETALLE" => new[] { "FECHACIERRE", "AFILIACION", "TERMINAL", "LOTE", "TARJETA", "FECHAVENTA", "AUTORIZACION", "CONSUMO" },
                        _ => new[] { "FECHADESCUENTO", "AFILIACION", "MONTO", "AUTORIZACION" },
                    };
                    if (required.Any(column => !candidate.ContainsKey(column)))
                        throw new InvalidOperationException($"La estructura de {detected} está incompleta en la hoja «{sheet.Name}». Usa el crudo del portal, no el reporte conciliado.");
                    headers = candidate; mode = detected;
                    providers.Add(detected == "CREDOMATIC" ? "CREDOMATIC" : "VISANET");
                    sections.Add(detected);
                    continue;
                }
                if (headers is null || dataCell is null || dataCell.IsEmpty()
                    || (mode!="CREDOMATIC" && first.DataType == XLDataType.Text && !first.HasFormula && string.IsNullOrWhiteSpace(first.GetString()))
                    || credoToken.StartsWith("TOTAL", StringComparison.Ordinal) || (mode == "PAGOS" && token == "BALANCEPAGOS")) continue;
                if (mode == "CREDOMATIC")
                {
                    dates.Add(Date(sheet.Cell(row, headers["FECHA"])));
                    sales.Add(Date(sheet.Cell(row, headers["FECHATRANS"])));
                    count++;
                }
                else if (mode is "PAGOS" or "DETALLE" or "DESCUENTOS")
                {
                    var dateKey = mode == "PAGOS" ? "FECHAPAGO" : mode == "DETALLE" ? "FECHACIERRE" : "FECHADESCUENTO";
                    var documentDate = Date(sheet.Cell(row, headers[dateKey]));
                    // Fecha Cierre y fecha de cargo pueden diferir de Fecha Pago: no son la fecha documental de Visa.
                    if (mode == "PAGOS") dates.Add(documentDate);
                    if (mode == "DETALLE") { sales.Add(Date(sheet.Cell(row, headers["FECHAVENTA"]))); count++; }
                }
            }
        }
        if (providers.Count != 1) throw new InvalidOperationException("No se reconoció un único formato bancario. Selecciona el crudo de Visa o de Credomatic.");
        var provider = providers.Single();
        if (provider == "VISANET" && (!sections.Contains("PAGOS") || !sections.Contains("DETALLE") || !sections.Contains("DESCUENTOS")))
            throw new InvalidOperationException("El crudo de Visa debe incluir las secciones PAGOS, DETALLE y DESCUENTOS, aunque no tengan movimientos.");
        if (dates.Count > 1) throw new InvalidOperationException("El archivo contiene varias fechas documentales. Esta carga admite el crudo diario original de cada proveedor, no un consolidado de varios días.");
        var warnings = new List<string> { "Se reconocieron estructura y fechas. Los montos y coincidencias todavía requieren procesamiento financiero." };
        if (count == 0) warnings.Add("No se detectaron transacciones. Esto no significa que los vouchers de BellConnect estén pagados.");
        if (dates.Count == 0) warnings.Add("El archivo no informa una fecha documental: debes confirmarla antes de guardarlo.");
        return new(name, provider, Convert.ToHexString(SHA256.HashData(bytes)),
            dates.Count == 0 ? null : Iso(dates.Single()), sales.Count == 0 ? null : Iso(sales.Min()),
            sales.Count == 0 ? null : Iso(sales.Max()), count, warnings);
    }

    internal static string Key(string text) => Regex.Replace(string.Concat(text.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToUpperInvariant(), "[^A-Z0-9]", "");

    internal static DateTime Date(IXLCell cell)
    {
        if (!cell.HasFormula)
        {
            if (cell.DataType == XLDataType.DateTime) return ValidDate(cell.GetDateTime());
            var text = cell.GetString().Trim();
            if (DateTime.TryParseExact(text, new[] { "yyyyMMdd", "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "dd/MM/yyyy HH:mm:ss", "yyyy-MM-dd HH:mm:ss" },
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return ValidDate(parsed);
            if (cell.DataType == XLDataType.Number && cell.TryGetValue<double>(out var serial) && serial is >= 36526 and < 73051)
                return ValidDate(DateTime.FromOADate(serial));
        }
        throw new InvalidOperationException($"Fecha ausente, inválida o calculada por fórmula en «{cell.Worksheet.Name}», fila {cell.Address.RowNumber}, columna {cell.Address.ColumnLetter}.");
    }

    private static DateTime ValidDate(DateTime date) => date.Year is >= 2000 and < 2100 ? date.Date
        : throw new InvalidOperationException("El crudo contiene una fecha fuera del intervalo permitido (2000–2099).");
    private static string Iso(DateTime value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

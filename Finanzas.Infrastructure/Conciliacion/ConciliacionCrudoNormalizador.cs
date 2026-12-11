using System.Globalization;
using System.Text.RegularExpressions;
using Finanzas.Application.Conciliacion;
using ClosedXML.Excel;
using static Finanzas.Infrastructure.Conciliacion.ConciliacionCeldasCrudo;

namespace Finanzas.Infrastructure.Conciliacion;

// Primera fase financiera: normalizacion y controles, sin emparejar ventas ni publicar resultados.
internal static class ConciliacionCrudoNormalizador
{
    internal static ConciliacionCrudoNormalizado Normalize(string name, byte[] bytes, CancellationToken ct = default)
        => AnalyzeAndNormalize(name, bytes, ct).Normalized;

    internal static (ConciliacionCrudoAnalisisResponse Analysis, ConciliacionCrudoNormalizado Normalized) AnalyzeAndNormalize(
        string name, byte[] bytes, CancellationToken ct)
        => ConciliacionCrudoInspector.Leer(name, bytes, (book, analysis) => (analysis, Normalize(book, analysis, ct)), ct);

    private static ConciliacionCrudoNormalizado Normalize(XLWorkbook book, ConciliacionCrudoAnalisisResponse analysis, CancellationToken ct)
    {
        var movements = new List<ConciliacionMovimientoCrudo>();
        var controls = new List<ConciliacionControlCrudo>();
        DateTime? documentDate = analysis.FechaDocumento is null ? null : DateTime.ParseExact(analysis.FechaDocumento, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (analysis.Proveedor == "VISANET") ReadVisa(book, documentDate, movements, controls, ct);
        else if (analysis.Proveedor == "CREDOMATIC") ReadCredomatic(book, movements, controls, ct);
        else throw new InvalidOperationException("Proveedor no soportado por el normalizador.");
        if (movements.Count(m => m.Tipo == "TRANSACCION") != analysis.FilasTransaccion)
            controls.Add(new("FILAS_TRANSACCION", "ERROR", "El reconocimiento y la normalizacion no detectaron la misma cantidad de transacciones.",
                Esperado: analysis.FilasTransaccion, Obtenido: movements.Count(m => m.Tipo == "TRANSACCION")));
        CheckDuplicates(movements, controls);
        if (movements.Any(m => m.Evidencia.Count > 0))
            controls.Add(new("IMPORTES_RECUPERADOS", "ADVERTENCIA", "Hay importes recuperados de formatos fecha. Se conserva evidencia por celda; requieren validacion contable."));
        if (!movements.Any(m => m.Tipo == "TRANSACCION"))
            controls.Add(new("SIN_TRANSACCIONES", "ADVERTENCIA", "Archivo sin transacciones; no demuestra que las ventas internas esten pagadas."));
        // Versión del contrato persistido que aceptan GuardarNormalizado y Preparacion para ambos adquirentes.
        return new(analysis.Proveedor, "normalizacion-1", documentDate, movements, controls);
    }

    private static Dictionary<string, int> Headers(IXLWorksheet sheet, int row, int lastColumn)
    {
        var result = new Dictionary<string, int>();
        for (var col = 1; col <= lastColumn; col++)
        {
            var text = Texto(sheet.Cell(row, col));
            if (text is null) continue;
            var key = ConciliacionCrudoInspector.Key(text);
            if (key.Length > 0 && !result.TryAdd(key, col))
                throw Error(sheet.Cell(row, col), "Encabezado duplicado.");
        }
        return result;
    }

    private sealed class Row(IXLWorksheet sheet, int number, Dictionary<string, int> headers, bool recover)
    {
        internal List<ConciliacionEvidenciaImporte> Evidence { get; } = [];
        internal IXLCell? Cell(params string[] names)
        {
            foreach (var name in names) if (headers.TryGetValue(name, out var col)) return sheet.Cell(number, col);
            return null;
        }
        internal IXLCell Required(params string[] names) => Cell(names)
            ?? throw new InvalidOperationException($"Falta columna {names[0]} en hoja «{sheet.Name}», fila {number}.");
        internal string? Text(params string[] names) => Cell(names) is { } cell ? Texto(cell) : null;
        internal string Identity(params string[] names) => Text(names)
            ?? throw Error(Required(names), $"Identificador {names[0]} ausente.");
        internal DateTime Date(params string[] names) => ConciliacionCrudoInspector.Date(Required(names));
        internal decimal? Money(bool required, params string[] names) => Cell(names) is { } cell
            ? Importe(cell, names[0], required, recover, Evidence)
            : required ? throw new InvalidOperationException($"Falta columna monetaria {names[0]} en hoja «{sheet.Name}».") : null;
    }

    private static void ReadVisa(XLWorkbook book, DateTime? documentDate, List<ConciliacionMovimientoCrudo> output,
        List<ConciliacionControlCrudo> controls, CancellationToken ct)
    {
        var map = new Dictionary<string, string>();
        foreach (var sheet in book.Worksheets)
        {
            Dictionary<string, int>? headers = null;
            var mode = "";
            var last = sheet.LastRowUsed(XLCellsUsedOptions.Contents)?.RowNumber() ?? 0;
            var lastCol = sheet.LastColumnUsed(XLCellsUsedOptions.Contents)?.ColumnNumber() ?? 0;
            for (var number = 1; number <= last; number++)
            {
                if (number % 128 == 0) ct.ThrowIfCancellationRequested();
                var first = Texto(sheet.Cell(number, 1));
                var token = ConciliacionCrudoInspector.Key(first ?? "");
                if (token is "PAGOS" or "DETALLE" or "DESCUENTOS") { headers = null; mode = ""; continue; }
                if (token == "TB" && ConciliacionCrudoInspector.Key(Texto(sheet.Cell(number, 2)) ?? "") == "CALLCENTER")
                { mode = "MAPA"; headers = null; continue; }
                if (token is "FECHAPAGO" or "FECHACIERRE" or "FECHADESCUENTO")
                {
                    headers = Headers(sheet, number, lastCol);
                    mode = token == "FECHAPAGO" ? "PAGOS" : token == "FECHACIERRE" ? "DETALLE" : "DESCUENTOS";
                    continue;
                }
                if (token.StartsWith("TOTAL", StringComparison.Ordinal) || token == "BALANCEPAGOS") continue;
                if (mode == "MAPA")
                {
                    var code = Texto(sheet.Cell(number, 3));
                    if (code is null || !Regex.IsMatch(code, @"^TB\d{1,3}$", RegexOptions.IgnoreCase)) continue;
                    for (var col = 1; col <= 2; col++)
                    {
                        var original = Texto(sheet.Cell(number, col)); var key = Afiliacion(original);
                        if (key is null) continue;
                        if (map.TryGetValue(key, out var previous) && previous != code.ToUpperInvariant())
                            controls.Add(new("MAPA_CONFLICTIVO", "ERROR", "Una afiliacion esta asignada a mas de una tienda.", sheet.Name, number));
                        else map[key] = code.ToUpperInvariant();
                        output.Add(new() { Hoja = sheet.Name, Fila = number, Subregistro = col - 1, Tipo = "MAPA_AFILIACION",
                            AfiliacionOriginal = original, AfiliacionNormalizada = key, CodigoRestaurante = code.ToUpperInvariant(),
                            RolAfiliacion = col == 1 ? "RESTAURANTE" : "CALL_CENTER" });
                    }
                    continue;
                }
                if (headers is null) continue;
                if (first is null)
                {
                    if (headers.Values.Any(col => Texto(sheet.Cell(number, col)) is not null))
                        throw Error(sheet.Cell(number, 1), "Fila con datos pero sin fecha obligatoria.");
                    continue;
                }
                var row = new Row(sheet, number, headers, false);
                var affiliation = row.Identity("AFILIACION");
                ConciliacionMovimientoCrudo movement;
                if (mode == "PAGOS")
                {
                    var type = row.Identity("TIPO").ToUpperInvariant();
                    if (type is not ("LOTE" or "PAGO" or "DESC")) throw Error(row.Required("TIPO"), "Tipo PAGOS no soportado.");
                    movement = new() { Hoja = sheet.Name, Fila = number, Tipo = type,
                        FechaPago = row.Date("FECHAPAGO"), AfiliacionOriginal = affiliation, AfiliacionNormalizada = Afiliacion(affiliation),
                        Referencia = row.Text("REFERENCIA"), Lote = type == "LOTE" ? row.Identity("LOTE") : row.Text("LOTE"), Documento = row.Text("DOCUMENTO"),
                        Descripcion = row.Text("DESCRIPCIONPAGO"), Marca = row.Text("MARCA"),
                        Bruto = row.Money(true, "CONSUMO"), Comision = row.Money(true, "COMISION"),
                        IvaComision = row.Money(true, "IVACOMISI", "IVACOMISION"), Retencion = row.Money(true, "RETENCION"),
                        Neto = row.Money(true, "LIQUIDO"), IvaVenta = row.Money(false, "IVA"),
                        Turismo = row.Money(false, "IMPTURIS", "IMPTURISMO"), Propina = row.Money(false, "PROPINA") };
                }
                else if (mode == "DETALLE")
                {
                    var authorization = row.Text("AUTORIZACION");
                    movement = new() { Hoja = sheet.Name, Fila = number, Tipo = "TRANSACCION", FechaPago = documentDate,
                        FechaCierre = row.Date("FECHACIERRE"), FechaVenta = row.Date("FECHAVENTA"), HoraVenta = Hora(row.Required("HORAVEN", "HORAVENTA")),
                        AfiliacionOriginal = affiliation, AfiliacionNormalizada = Afiliacion(affiliation), Terminal = row.Identity("TERMINAL"),
                        Lote = row.Identity("LOTE"), AutorizacionOriginal = authorization, AutorizacionNormalizada = Autorizacion(authorization),
                        UltimosCuatro = Tarjeta(row.Text("TARJETA")), Marca = row.Text("MARCA"), TipoTransaccion = row.Text("TIPOTRANS"),
                        Bruto = row.Money(true, "CONSUMO"), Comision = row.Money(true, "COMISION"), Neto = row.Money(true, "LIQUIDO"),
                        IvaVenta = row.Money(false, "IVA"), Turismo = row.Money(false, "IMPTURISM", "IMPTURISMO"), Propina = row.Money(false, "PROPINA") };
                }
                else
                {
                    var authorization = row.Text("AUTORIZACION");
                    var transactionDate = row.Cell("FECHATRANSACC", "FECHATRANSACCION");
                    movement = new() { Hoja = sheet.Name, Fila = number, Tipo = "DESCUENTO_DETALLE",
                        FechaDescuento = row.Date("FECHADESCUENTO"),
                        FechaTransaccionDescuento = transactionDate is null || transactionDate.IsEmpty() ? null : ConciliacionCrudoInspector.Date(transactionDate),
                        AfiliacionOriginal = affiliation, AfiliacionNormalizada = Afiliacion(affiliation),
                        Referencia = row.Text("REFERENCIA"),
                        AutorizacionOriginal = authorization, AutorizacionNormalizada = Autorizacion(authorization),
                        UltimosCuatro = Tarjeta(row.Text("TARJETA")), Descuento = row.Money(false, "MONTO"),
                        Descripcion = row.Text("DESCRIPCION"), Razon = row.Text("RAZON"), Marca = row.Text("MARCA") };
                }
                movement.Evidencia.AddRange(row.Evidence); output.Add(movement);
            }
        }
        var lots = output.Where(m => m.Tipo == "LOTE").ToList();
        var transactions = output.Where(m => m.Tipo == "TRANSACCION").ToList();
        ControlAmount(controls, "VISA_LOTES_DETALLE", lots.Sum(m => m.Bruto ?? 0), transactions.Sum(m => m.Bruto ?? 0));
        var expectedDeposit = lots.Sum(m => (m.Bruto ?? 0) - (m.Comision ?? 0) - (m.IvaComision ?? 0) - (m.Retencion ?? 0))
            + output.Where(m => m.Tipo == "DESC").Sum(m => m.Neto ?? m.Bruto ?? 0);
        ControlAmount(controls, "VISA_DEPOSITO", expectedDeposit, output.Where(m => m.Tipo == "PAGO").Sum(m => Math.Abs(m.Neto ?? 0)));
        var groups = transactions.GroupBy(m => (m.AfiliacionNormalizada, m.Terminal, m.Lote, m.FechaCierre)).Select(g => g.ToArray()).ToArray();
        var porLote = output.Select((fila, indice) => (fila, indice))
            .Where(x => x.fila.Tipo == "LOTE" && x.fila.Bruto.HasValue)
            .ToLookup(x => (Afiliacion(x.fila.Lote), x.fila.Bruto!.Value), x => x.indice);
        var gruposConClave = groups.Select(grupo => (grupo, clave: (Afiliacion(grupo[0].Lote), grupo.Sum(m => m.Bruto ?? 0)))).ToArray();
        var cantidadPorClave = gruposConClave.GroupBy(x => x.clave).ToDictionary(g => g.Key, g => g.Count());
        foreach (var (grupo, clave) in gruposConClave)
        {
            var indices = porLote[clave];
            if (cantidadPorClave[clave] == 1 && indices.Count() == 1)
            {
                var padre = indices.First();
                foreach (var movement in grupo) movement.Padre = padre;
            }
            else controls.Add(new("VISA_LOTE_NO_UNIVOCO", "ADVERTENCIA", "El grupo de transacciones no identifica un unico lote por numero e importe; no se asigno padre.", grupo[0].Hoja, grupo[0].Fila));
        }
        var detailNet = transactions.Sum(m => m.Neto ?? 0);
        var paid = output.Where(m => m.Tipo == "PAGO").Sum(m => Math.Abs(m.Neto ?? 0));
        if (detailNet != paid) controls.Add(new("VISA_NETO_DETALLE", "ADVERTENCIA", "El neto por transaccion difiere del deposito; se conservan ambos sin ajustar las filas.", Esperado: paid, Obtenido: detailNet));
    }

    private sealed record CredomaticRow(int Orden,ConciliacionMovimientoCrudo Transaction, ConciliacionMovimientoCrudo Lot);

    // Partir por identificadores disponibles en todas las filas del grupo. Una celda vacía
    // no crea un lote adicional. Si persisten identificadores contradictorios, no asignar la cabecera.
    private static IEnumerable<CredomaticRow[]> SepararLotes(CredomaticRow[] filas)
    {
        foreach(var campo in ClavesLote)
        {
            if(filas.Any(f=>campo(f.Lot) is null)) continue;
            var grupos=filas.GroupBy(f=>campo(f.Lot)).ToArray();
            if(grupos.Length<2) continue;
            foreach(var grupo in grupos)
                foreach(var lote in SepararLotes(grupo.ToArray())) yield return lote;
            yield break;
        }
        yield return filas;
    }
    private static readonly Func<ConciliacionMovimientoCrudo,string?>[] ClavesLote=[l=>l.Liquidacion,l=>l.Lote,l=>l.Cierre];

    private static void ReadCredomatic(XLWorkbook book, List<ConciliacionMovimientoCrudo> output,
        List<ConciliacionControlCrudo> controls, CancellationToken ct)
    {
        var rows = new List<CredomaticRow>();
        foreach (var sheet in book.Worksheets)
        {
            Dictionary<string, int>? headers = null;
            var last = sheet.LastRowUsed(XLCellsUsedOptions.Contents)?.RowNumber() ?? 0;
            var lastCol = sheet.LastColumnUsed(XLCellsUsedOptions.Contents)?.ColumnNumber() ?? 0;
            for (var number = 1; number <= last; number++)
            {
                if (number % 128 == 0) ct.ThrowIfCancellationRequested();
                var primera=sheet.Cell(number,1);
                var celda=primera.IsEmpty()?ConciliacionCrudoInspector.PrimeraCelda(sheet,number):primera;
                if(celda is null) continue;
                var token=ConciliacionCrudoInspector.Key(Texto(celda)??"");
                if (ConciliacionCrudoInspector.EsCabeceraCredomatic(sheet,number,lastCol,token)) { headers = Headers(sheet, number, lastCol); continue; }
                if (headers is null) continue;
                if (token.StartsWith("TOTAL", StringComparison.Ordinal)) continue;
                var row = new Row(sheet, number, headers, true);
                var sale = row.Money(true, "VENTA"); var fee = row.Money(true, "COMISION"); var net = row.Money(true, "PAGO");
                var quantityText = row.Text("CANDOC");
                int? quantity=null;
                if(quantityText is not null)
                {
                    if(int.TryParse(quantityText,NumberStyles.None,CultureInfo.InvariantCulture,out var n) && n>0)
                        quantity=n;
                    else
                        controls.Add(new("CREDO_CANDOC","ADVERTENCIA","CANDOC no indica una cantidad válida.",sheet.Name,number));
                }
                var date = row.Date("FECHA"); var liquidation = row.Text("LIQUIDACION"); var commerce = row.Text("CODIGO");
                var lotNumber = row.Text("LOTE"); var closing = row.Text("NOCIERRE"); var terminal = row.Text("TERMINAL");
                var lot = new ConciliacionMovimientoCrudo { Hoja = sheet.Name, Fila = number, Subregistro = 1,
                    Tipo = "LOTE", Origen = "AGRUPADO_CRUDO", FechaPago = date, Liquidacion = liquidation,
                    Comercio = commerce, NombreComercio = row.Text("NOMBRE"), Lote = lotNumber, Cierre = closing, Terminal = terminal,
                    CantidadReportada = quantity, Bruto = sale, Comision = fee, Neto = net };
                lot.Evidencia.AddRange(row.Evidence); row.Evidence.Clear();
                var authorization = row.Text("AUTORIZACION");
                var card = row.Text("TARJETA");
                var transaction = new ConciliacionMovimientoCrudo { Hoja = sheet.Name, Fila = number, Tipo = "TRANSACCION",
                    FechaPago = date, FechaVenta = row.Date("FECHATRANS"), HoraVenta = Hora(row.Required("HORATRANS")),
                    Liquidacion = liquidation, Comercio = commerce, NombreComercio = lot.NombreComercio, Lote = lotNumber, Cierre = closing, Terminal = terminal,
                    AutorizacionOriginal = authorization, AutorizacionNormalizada = Autorizacion(authorization), UltimosCuatro = Tarjeta(card),
                    Marca = Marca(card),
                    TipoTransaccion = row.Text("TIPOTRANS"), Bruto = row.Money(true, "MONTOTRANS") };
                transaction.Evidencia.AddRange(row.Evidence); rows.Add(new(rows.Count,transaction, lot));
            }
        }
        var lotes=rows.GroupBy(r=>(r.Lot.FechaPago,r.Lot.Comercio)).SelectMany(g=>SepararLotes(g.ToArray()))
            .OrderBy(g=>g[0].Orden);
        foreach (var group in lotes)
        {
            ct.ThrowIfCancellationRequested();
            var lot = group[0].Lot;
            var cantidades=group.Select(r=>r.Lot.CantidadReportada).OfType<int>().Distinct().ToArray();
            var totalDetalle=group.Sum(r=>r.Transaction.Bruto??0);
            var cabecerasDistintas=group.Any(r=>r.Lot.Bruto!=lot.Bruto || r.Lot.Comision!=lot.Comision || r.Lot.Neto!=lot.Neto);
            var incompleto=group.Any(r=>ClavesLote.Any(c=>c(r.Lot) is null));
            if(incompleto && (ClavesLote.All(c=>group.Any(r=>c(r.Lot) is null)) ||
                ClavesLote.Any(c=>group.Select(r=>c(r.Lot)).OfType<string>().Distinct().Skip(1).Any()) ||
                cabecerasDistintas || cantidades.Any(n=>n!=group.Length) || totalDetalle!=lot.Bruto))
            {
                controls.Add(new("CREDO_LOTE_SIN_IDENTIFICAR","ADVERTENCIA",
                    $"Se conservaron {group.Length} transacciones. Los identificadores disponibles no permiten confirmar el lote; sus importes de cabecera quedan pendientes.",lot.Hoja,lot.Fila));
                output.AddRange(group.Select(r=>r.Transaction));
                continue;
            }
            if (cabecerasDistintas)
                controls.Add(new("CREDO_CABECERA_INCONSISTENTE", "ERROR", "Las filas del mismo lote contienen importes de cabecera diferentes.", lot.Hoja, lot.Fila));
            if (cantidades.Length>1 ||
                group.Select(r=>r.Lot.Terminal).OfType<string>().Distinct().Skip(1).Any() ||
                group.Select(r=>r.Lot.NombreComercio).OfType<string>().Distinct().Skip(1).Any())
                controls.Add(new("CREDO_DATOS_LOTE","ADVERTENCIA","El lote contiene cantidades reportadas, terminales o nombres de comercio diferentes.",lot.Hoja,lot.Fila));
            var parent = output.Count; output.Add(lot);
            foreach (var entry in group) { entry.Transaction.Padre = parent; output.Add(entry.Transaction); }
            lot.CantidadReportada=cantidades.Length==1?cantidades[0]:null;
            if (lot.CantidadReportada.HasValue && lot.CantidadReportada != group.Length)
                controls.Add(new("CREDO_CANDOC", "ADVERTENCIA", "CANDOC no coincide con la cantidad de transacciones del lote.", lot.Hoja, lot.Fila, lot.CantidadReportada, group.Length));
            ControlAmount(controls, "CREDO_VENTA_DETALLE", lot.Bruto ?? 0, totalDetalle, lot.Hoja, lot.Fila, "ERROR");
        }
        foreach (var type in rows.Select(r => r.Transaction.TipoTransaccion).Where(type => type != "0").Distinct())
            controls.Add(new("CREDO_TIPO_TRANSACCION", "ADVERTENCIA", type is null
                ? "Hay operaciones sin tipo de transacción. Se conservan para revisión sin contarlas como ventas tipo 0."
                : $"Se conservaron operaciones tipo {type}; no deben tratarse automaticamente como ventas tipo 0."));
    }

    private static void ControlAmount(List<ConciliacionControlCrudo> controls, string code, decimal expected, decimal actual,
        string? sheet = null, int? row = null, string level = "ADVERTENCIA") =>
        controls.Add(new(code, expected == actual ? "OK" : level, expected == actual ? "Control monetario correcto." : "Diferencia monetaria: revisar el detalle sin forzar el cuadre.", sheet, row, expected, actual));

    private static void CheckDuplicates(List<ConciliacionMovimientoCrudo> movements, List<ConciliacionControlCrudo> controls)
    {
        var duplicates = movements.Where(m => m.Tipo == "TRANSACCION").GroupBy(m =>
            (m.Comercio ?? m.AfiliacionNormalizada, m.Terminal, m.Liquidacion, m.Lote, m.AutorizacionNormalizada, m.UltimosCuatro, m.Bruto, m.FechaVenta, m.HoraVenta))
            .Where(group => group.Count() > 1);
        foreach (var duplicate in duplicates)
            controls.Add(new("POSIBLE_DUPLICADO_EXTERNO", "ADVERTENCIA", $"Hay {duplicate.Count()} filas con la misma clave de negocio; se conservaron todas para revision.", duplicate.First().Hoja, duplicate.First().Fila));
    }
}

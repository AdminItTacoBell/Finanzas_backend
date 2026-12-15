using System.Globalization;
using System.IO.Compression;
using System.Data.Common;
using System.Diagnostics;
using Finanzas.Application.Common;
using Finanzas.Infrastructure.Auditoria;
using Microsoft.Extensions.Logging;
using Finanzas.Application.Conciliacion;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Finanzas.Infrastructure.Conciliacion;

internal sealed partial class ConciliacionConsultasSql
{
    internal static IReadOnlyList<(string View,string Sheet)> ExportSheets(string provider) => provider=="VISANET"
        ? [("RESUMEN","Resumen"),("DIARIO","Cuadre diario"),("RESTAURANTES","Resumen por restaurante"),("CONCILIACION","Conciliacion"),
            ("PENDIENTES","Pendientes de pago"),("SIN_REGISTRO","Pagadas no registradas"),("LIQUIDACIONES","Detalle liquidaciones"),("DEPOSITOS","Depositos"),("DESCUENTOS","Descuentos")]
        : [("RESUMEN","Resumen"),("RESTAURANTES","Cuadre por restaurante"),("DIARIO","Cuadre diario"),("DESCUENTOS","Descuentos"),
            ("CONCILIACION","Conciliacion"),("PENDIENTES","Pendientes de pago"),("SIN_REGISTRO","Pagado sin registro"),("BASE","Base Credomatic"),("LIQUIDACIONES","Liquidaciones")];

    public async Task<ConciliacionDescarga> ExportAsync(int id,int? restaurantId,AlcanceConciliacion scope,ContextoOperacion solicitud,CancellationToken ct)
    {
        var cut=await ObtenerAsync(id,scope,ct)??throw new KeyNotFoundException();
        if(cut.IdEstadoConciliacion is not(2004 or 2006))throw new InvalidOperationException("Espera a que termine el procesamiento antes de exportar la conciliacion completa.");
        if(scope.Consolidado)
        {
            if(scope.Desde is null || scope.Hasta is null) throw new InvalidOperationException("Selecciona ambas fechas del reporte.");
            scope=scope with { PublicadosHastaUtc=DateTime.UtcNow };
            cut=cut with {FechaInicio=scope.Desde.Value.ToString("yyyy-MM-dd"),FechaFin=scope.Hasta.Value.ToString("yyyy-MM-dd")};
        }
        var notas=scope.Consolidado?new Dictionary<string,string>():(await ObservacionesAsync(id,scope,ct)).ToDictionary(n=>n.Tienda,n=>n.Observaciones);
        // SAX + disco temporal privado: no materializar 333 mil filas por hoja en ClosedXML/MemoryStream.
        var path=Path.Combine(Path.GetTempPath(),$"BellConnectConciliacion-{Guid.NewGuid():N}.xlsx");
        var stream=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,FileOptions.DeleteOnClose);
        try
        {
            var inicio = Stopwatch.GetTimestamp();
            await EscribirLibroAsync(stream,cut,scope,notas,LeerHojasExcelAsync(id,cut.Proveedor,restaurantId,scope,ct),ct);
            _logger.LogInformation("Excel de conciliación generado. Corte {IdCorte}, adquirente {Proveedor}, consolidado {Consolidado}, duración {DuracionMs} ms, tamaño {Bytes} bytes.",
                id,cut.Proveedor,scope.Consolidado,Stopwatch.GetElapsedTime(inicio).TotalMilliseconds,stream.Length);
            await using var conexion = _conexiones.CreateConnection();
            await conexion.OpenAsync(ct);
            await AuditoriaFinancieraSql.RegistrarAsync(conexion, null, solicitud, "CONCILIACION", "CONCILIACION_LOTE",
                Id(id), "EXPORTAR_EXCEL", "Excel generado desde las mismas proyecciones y filtros de pantalla.",
                new { IdConciliacion = id, scope.Desde, scope.Hasta, scope.Consolidado, IdRestaurante = restaurantId }, ct);
            stream.Position=0;return new(stream,$"Conciliacion_{cut.Proveedor}_{cut.FechaInicio}_{cut.FechaFin}_{(scope.Consolidado?"Consolidado":$"V{cut.NumeroRevision}")}.xlsx");
        }
        catch{await stream.DisposeAsync();throw;}
    }
    internal static async Task EscribirLibroAsync(Stream stream,ConciliacionResponse cut,AlcanceConciliacion scope,
        IReadOnlyDictionary<string,string> notas,IAsyncEnumerable<(string View,DbDataReader Reader)> datos,CancellationToken ct)
    {
        using(var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var definitions=ExportSheets(cut.Proveedor);
            var rutas = EscribirEstructuraLibro(zip, definitions, cut.Moneda);
            var ranges=new Dictionary<string,ExportRange>();
            var hojas = definitions.ToDictionary(d => d.View);
            await foreach(var (vista,reader) in datos)
            {
                ct.ThrowIfCancellationRequested();
                var definition = hojas[vista];
                var columns=ExportColumns(definition.View,cut.Proveedor,DescribeReport(reader));
                // Comprimir cada hoja al escribirla para que el paquete no retenga el XML del mes en memoria.
                using var salida = zip.CreateEntry(rutas[vista], CompressionLevel.Fastest).Open();
                using var writer = OpenXmlWriter.Create(salida);
                if(definition.View=="DIARIO")
                {
                    await WriteDailyMatrixAsync(writer,reader,cut,ct,ranges,scope.Consolidado);
                    continue;
                }
                writer.WriteStartElement(new Worksheet());
                writer.WriteElement(new SheetViews(new SheetView(new Pane{VerticalSplit=4D,TopLeftCell="A5",ActivePane=PaneValues.BottomLeft,State=PaneStateValues.Frozen}){WorkbookViewId=0U,ShowGridLines=false}));
                var widths=new Columns();
                for(var i=0;i<columns.Length;i++)widths.Append(new Column{Min=(uint)i+1,Max=(uint)i+1,Width=columns[i].Campo.Contains("observ",StringComparison.OrdinalIgnoreCase)?55D:22D,CustomWidth=true,Hidden=columns[i].Oculta});
                writer.WriteElement(widths);writer.WriteStartElement(new SheetData());
                WriteRow(writer,1,[Inline($"Conciliacion {cut.Proveedor} · {definition.Sheet}",1)]);
                WriteRow(writer,2,[Inline(scope.Consolidado?$"Ventas {cut.FechaInicio} al {cut.FechaFin} · Consolidado":$"Ventas {cut.FechaInicio} al {cut.FechaFin} · Version {cut.NumeroRevision} · Corte {cut.FechaCorte:yyyy-MM-dd HH:mm} UTC")]);
                WriteRow(writer,3,[Inline(scope.Consolidado && cut.Proveedor=="CREDOMATIC" && definition.View=="DESCUENTOS"
                    ?"IVA y retención calculados con las tasas de cada corte publicado."
                    :cut.Proveedor=="CREDOMATIC"&&definition.View=="DESCUENTOS"
                    ?"Tasas editables en C6 y C7 solo para esta copia. Comisión promedio observada en C5. Liquidaciones conserva el detalle por lote; el archivo original no cambia."
                    :"Importes reportados y calculados separados. Finalizado no significa ausencia de diferencias.")]);
                WriteRow(writer,4,columns.Select(c=>Inline(c.Etiqueta,2)));
                uint row=5;
                var summaryRows=new List<Dictionary<string,object?>>();
                var campos = Enumerable.Range(0,reader.FieldCount).Select(reader.GetName).ToArray();
                var values = new Dictionary<string,object?>(campos.Length+1);
                // Estas tres proyecciones conservan el orden SQL y cada celda depende solo de su campo.
                var detalle = vista is "CONCILIACION" or "PENDIENTES" or "SIN_REGISTRO"
                    ? columns.Select(c => new ColumnaDetalle(c,reader.GetOrdinal(c.Campo))).ToArray() : null;
                while(await reader.ReadAsync(ct))
                {
                    ct.ThrowIfCancellationRequested();
                    if(row>=1048576)throw new InvalidOperationException("La hoja supera el limite Excel. Exporta un periodo menor; no se entrego un archivo truncado.");
                    if (detalle is not null)
                    {
                        writer.WriteStartElement(new Row { RowIndex = row++ });
                        foreach (var columna in detalle) writer.WriteElement(columna.LeerCelda(reader));
                        writer.WriteEndElement();
                        continue;
                    }
                    // Una sola fila en memoria; leer ordinales en orden aun cuando el perfil Excel reordene columnas.
                    for(var i=0;i<campos.Length;i++)values[campos[i]]=reader.IsDBNull(i)?null:reader.GetValue(i);
                    if(definition.View=="RESTAURANTES")values["observaciones"]=scope.Consolidado?values["notasDelRango"]:notas.GetValueOrDefault(Convert.ToString(values["tienda"])??"");
                    if(definition.View=="RESUMEN")summaryRows.Add(new(values));
                    // Los controles por fecha/archivo se presentan una sola vez en sus tablas propias.
                    if(definition.View=="RESUMEN"&&(Convert.ToString(values["seccion"])!.StartsWith("ARCHIVO",StringComparison.Ordinal)
                        ||Convert.ToString(values["seccion"])=="FECHA DE VENTA"
                        ||Convert.ToString(values["seccion"])=="METODOS"&&Convert.ToString(values["concepto"])!.StartsWith("SIN CRUCE",StringComparison.Ordinal)))continue;
                    WriteRow(writer,row,columns.Select(c=>scope.Consolidado && cut.Proveedor=="CREDOMATIC" && definition.View=="LIQUIDACIONES" && c.Campo is ("ivaComision" or "retencion") ? ExcelCell(values[c.Campo],c.Tipo) : ExportCell(definition.View,c,values,row,columns,ranges,cut)));
                    row++;
                }
                if(row>5&&definition.View!="RESUMEN"&&!(cut.Proveedor=="CREDOMATIC"&&definition.View=="DESCUENTOS"))
                {
                    WriteRow(writer,row,columns.Select((c,i)=> c.Tipo=="moneda"
                        ? new Cell(new CellFormula($"SUM({ExcelColumn(i)}5:{ExcelColumn(i)}{row-1})")){StyleIndex=3U}
                        : Inline(i==0?"TOTAL":"")));
                }
                var lastDataRow=row-1;
                ranges.Add(definition.View,new(definition.Sheet,columns,lastDataRow));
                if(definition.View=="RESUMEN")WriteSummaryBreakdowns(writer,ref row,summaryRows,ranges,cut.Proveedor);
                writer.WriteEndElement();
                if(columns.Length>0)writer.WriteElement(new AutoFilter{Reference=$"A4:{ExcelColumn(columns.Length-1)}{Math.Max(4,lastDataRow)}"});
                writer.WriteEndElement();
            }
        }
    }

    private static Dictionary<string, string> EscribirEstructuraLibro(ZipArchive destino,
        IReadOnlyList<(string View, string Sheet)> hojas, string moneda)
    {
        // Open XML genera las relaciones, los estilos y el orden de pestañas sin cargar las filas.
        using var estructura = new MemoryStream();
        var rutas = new Dictionary<string, string>();
        using (var libro = SpreadsheetDocument.Create(estructura, SpreadsheetDocumentType.Workbook))
        {
            var parte = libro.AddWorkbookPart();
            var pestañas = new Sheets();
            parte.Workbook = new Workbook(pestañas,
                new CalculationProperties { FullCalculationOnLoad = true, ForceFullCalculation = true });
            parte.AddNewPart<WorkbookStylesPart>().Stylesheet = ExcelStyles(moneda);
            uint id = 0;
            foreach (var (vista, nombre) in hojas)
            {
                var hoja = parte.AddNewPart<WorksheetPart>();
                rutas.Add(vista, hoja.Uri.OriginalString.TrimStart('/'));
                pestañas.Append(new Sheet { Id = parte.GetIdOfPart(hoja), SheetId = ++id, Name = nombre });
            }
        }

        using var plantilla = new ZipArchive(estructura, ZipArchiveMode.Read);
        foreach (var entrada in plantilla.Entries)
        {
            if (rutas.ContainsValue(entrada.FullName)) continue;
            using var origen = entrada.Open();
            using var copia = destino.CreateEntry(entrada.FullName).Open();
            origen.CopyTo(copia);
        }
        return rutas;
    }

    private static void WriteRow(OpenXmlWriter writer,uint row,IEnumerable<Cell> cells)
    {writer.WriteStartElement(new Row{RowIndex=row});foreach(var cell in cells)writer.WriteElement(cell);writer.WriteEndElement();}

    private sealed class ColumnaDetalle(ConciliacionColumna columna,int ordinal)
    {
        private object? ultimoValor;
        private Cell ultimaCelda = new();

        internal Cell LeerCelda(DbDataReader reader)
        {
            var valor = reader.GetValue(ordinal);
            if (valor is DBNull) valor = null;
            if (!Equals(ultimoValor,valor))
            {
                ultimoValor = valor;
                ultimaCelda = CeldaDeDato(columna,valor);
            }
            return ultimaCelda;
        }
    }
    internal static Cell Inline(string value,uint style=0) => new(new InlineString(new Text(value){Space=SpaceProcessingModeValues.Preserve}))
        {DataType=CellValues.InlineString,StyleIndex=style}; // Nunca ejecutar texto bancario como formula.
    private static Cell ExcelCell(object? value,string type)
    {
        if(value is null)return new Cell();
        if(value is DateTime date)return new Cell(new CellValue(date.ToOADate().ToString(CultureInfo.InvariantCulture))){StyleIndex=date.TimeOfDay==TimeSpan.Zero?4U:5U};
        if(value is bool flag)return new Cell(new CellValue(flag?"1":"0")){DataType=CellValues.Boolean};
        if(value is decimal or double or float or int or long or short)
            return new Cell(new CellValue(Convert.ToString(value,CultureInfo.InvariantCulture)!)){StyleIndex=type=="moneda"?3U:type=="porcentaje"?6U:0U};
        return Inline(Convert.ToString(value,CultureInfo.InvariantCulture)??"");
    }
    private static string ExcelColumn(int index)
    {var name="";for(var n=index+1;n>0;n=(n-1)/26)name=(char)('A'+(n-1)%26)+name;return name;}
    private sealed record Daily(decimal Registered,decimal Bank,decimal? Difference,decimal Opening,bool Boundary,decimal Transit);
    private static async Task WriteDailyMatrixAsync(OpenXmlWriter writer,DbDataReader reader,ConciliacionResponse cut,CancellationToken ct,
        IReadOnlyDictionary<string,ExportRange> ranges,bool consolidado)
    {
        var values=new Dictionary<(DateTime Date,string Store),Daily>();
        var dates=new SortedSet<DateTime>();var storeSet=new HashSet<string>();
        while(await reader.ReadAsync(ct))
        {
            var r=reader;var date=r.GetDateTime(r.GetOrdinal("fecha"));var store=r.GetString(r.GetOrdinal("tienda"));
            decimal Amount(string key)=>r.IsDBNull(r.GetOrdinal(key))?0:r.GetDecimal(r.GetOrdinal(key));
            values.Add((date,store),new(Amount("registrado"),Amount("acreditado"),r.IsDBNull(r.GetOrdinal("diferencia"))?null:Amount("diferencia"),
                Amount("saldoAnterior"),r.GetBoolean(r.GetOrdinal("esFrontera")),Amount("transito")));
            dates.Add(date);storeSet.Add(store);
        }
        var begin=DateTime.ParseExact(cut.FechaInicio,"yyyy-MM-dd",CultureInfo.InvariantCulture);
        if(consolidado && dates.Count==0)
        {
            var end=DateTime.ParseExact(cut.FechaFin,"yyyy-MM-dd",CultureInfo.InvariantCulture);
            for(var day=begin;day<=end;day=day.AddDays(1)) dates.Add(day);
        }
        var stores=storeSet.OrderBy(s=>int.TryParse(s.Replace("TB","",StringComparison.Ordinal),out var code)?code:int.MaxValue).ThenBy(s=>s,StringComparer.Ordinal).ToArray();
        writer.WriteStartElement(new Worksheet());writer.WriteElement(new SheetViews(new SheetView(new Pane{VerticalSplit=4D,HorizontalSplit=1D,TopLeftCell="B5",State=PaneStateValues.Frozen,ActivePane=PaneValues.BottomRight}){WorkbookViewId=0U,ShowGridLines=false}));
        writer.WriteElement(new Columns(new Column{Min=1,Max=1,Width=29D,CustomWidth=true},new Column{Min=2,Max=(uint)Math.Max(2,stores.Length*3+1),Width=19D,CustomWidth=true}));
        writer.WriteStartElement(new SheetData());
        WriteRow(writer,1,[Inline($"Cuadre diario · {cut.Proveedor}",1)]);
        WriteRow(writer,2,[Inline(consolidado?$"Ventas {cut.FechaInicio} al {cut.FechaFin} · — Sin conciliación publicada":$"Ventas {cut.FechaInicio} al {cut.FechaFin}. Fronteras de acreditacion visibles; importes no desplazados artificialmente.")]);
        WriteRow(writer,3,new[]{Inline("TIENDA",2)}.Concat(stores.SelectMany(s=>new[]{Inline(s,2),Inline("",2),Inline("",2)})));
        WriteRow(writer,4,new[]{Inline("FECHA",2)}.Concat(stores.SelectMany(_=>new[]{Inline(cut.Proveedor,2),Inline("REPORTE DE VENTAS",2),Inline("DIF. +/-",2)})));
        var opening=stores.ToDictionary(s=>s,s=>values.Where(p=>p.Key.Store==s).Sum(p=>p.Value.Opening));
        var openingCells=new List<Cell>{Inline("SALDO ANTERIOR")};
        foreach(var store in stores)
        {
            var openingCell=ExcelCell(opening[store],"moneda");
            if(ranges.TryGetValue("CONCILIACION",out var pos)&&pos.Column("saldoAnterior") is not null&&ranges.TryGetValue("SIN_REGISTRO",out var outside))
                openingCell=FormulaCell($"SUMIF({pos.Column("tienda")},{ExcelLiteral(store)},{pos.Column("saldoAnterior")})+SUMIF({outside.Column("tienda")},{ExcelLiteral(store)},{outside.Column("saldoAnterior")})",opening[store]);
            var index=Array.IndexOf(stores,store);var initialBank=values[(dates.Min,store)].Bank;
            var openingDifference=cut.Proveedor=="CREDOMATIC"
                ?FormulaCell($"{ExcelColumn(index*3+2)}5-{ExcelColumn(index*3+1)}6",opening[store]-initialBank)
                :ExcelCell(0m,"moneda");
            openingCells.AddRange([ExcelCell(0m,"moneda"),openingCell,openingDifference]);
        }
        WriteRow(writer,5,openingCells);
        uint row=6;
        foreach(var date in dates)
        {
            ct.ThrowIfCancellationRequested();var currentRow=row;
            var boundary=stores.Length>0 && values[(date,stores[0])].Boundary;
            var cells=new List<Cell>{boundary?Inline($"FRONTERA {date:dd/MM/yyyy}"):ExcelCell(date,"fecha")};
            for(var i=0;i<stores.Length;i++)
            {
                var data=values[(date,stores[i])];
                var bankCell=ExcelCell(data.Bank,"moneda");var registeredCell=ExcelCell(data.Registered,"moneda");
                if(ranges.TryGetValue("CONCILIACION",out var posDetail)&&ranges.TryGetValue("SIN_REGISTRO",out var bankOnly))
                {
                    var day=$"DATE({date.Year},{date.Month},{date.Day})";var store=ExcelLiteral(stores[i]);
                    var paymentDay=cut.Proveedor=="VISANET"?day+"-1":day;
                    bankCell=FormulaCell($"SUMIFS({posDetail.Column("liquidado")},{posDetail.Column("tienda")},{store},{posDetail.Column("fechaPago")},{paymentDay})+SUMIFS({bankOnly.Column("liquidado")},{bankOnly.Column("tienda")},{store},{bankOnly.Column("fechaPago")},{paymentDay})",data.Bank);
                    registeredCell=FormulaCell($"SUMIFS({posDetail.Column("registrado")},{posDetail.Column("tienda")},{store},{posDetail.Column("fecha")},{day},{posDetail.Column("fecha")},\">=\"&DATE({begin.Year},{begin.Month},{begin.Day}))",data.Registered);
                }
                cells.Add(bankCell);cells.Add(registeredCell);
                if(consolidado)
                {
                    if(data.Difference is null)
                    {
                        cells.Add(Inline("—"));
                        continue;
                    }
                    if(!ranges.TryGetValue("CONCILIACION",out var pos) || !ranges.TryGetValue("SIN_REGISTRO",out var ext))
                        cells.Add(ExcelCell(data.Difference,"moneda"));
                    else
                    {
                        // Incluso en la última fecha, consultar el pago en el detalle exportado.
                        var day=$"DATE({date.Year},{date.Month},{date.Day})";
                        var payDay=cut.Proveedor=="VISANET"?day:day+"+1";
                        var store=ExcelLiteral(stores[i]);
                        string Paid(ExportRange detail)=>$"SUMIFS({detail.Column("liquidado")},{detail.Column("tienda")},{store},{detail.Column("fechaPago")},{payDay})";
                        var carry=date==begin?$"+{ExcelColumn(i*3+2)}$5":"";
                        var openingBank=cut.Proveedor=="CREDOMATIC" && date.Day==1 && date.Year==begin.Year && date.Month==begin.Month
                            ?$"-{ExcelColumn(i*3+1)}{currentRow}":"";
                        cells.Add(FormulaCell($"ROUND({ExcelColumn(i*3+2)}{currentRow}{carry}{openingBank}-{Paid(pos)}-{Paid(ext)},2)",data.Difference));
                    }
                    cells[^1].StyleIndex=7U;
                    continue;
                }
                if(boundary){cells.Add(new Cell());continue;}
                var bankCol=ExcelColumn(i*3+1);var salesCol=ExcelColumn(i*3+2);
                var next=dates.Contains(date.AddDays(1))?$"{bankCol}{currentRow+1}":"0";
                var initial=cut.Proveedor=="VISANET"&&date==begin?$"+{salesCol}$5":"";
                var nextBank=values.TryGetValue((date.AddDays(1),stores[i]),out var nextValue)?nextValue.Bank:0m;
                var dailyDifference=data.Registered+(cut.Proveedor=="VISANET"&&date==begin?opening[stores[i]]:0m)-nextBank;
                cells.Add(new Cell(new CellFormula($"ROUND({salesCol}{currentRow}{initial}-{next},2)"),
                    new CellValue(dailyDifference.ToString(CultureInfo.InvariantCulture))){StyleIndex=7U});
            }
            WriteRow(writer,row++,cells);
        }
        var totalRow=row;var totalCells=new List<Cell>{Inline("TOTAL",2)};
        for(var i=0;i<stores.Length;i++)
        {
            var bank=ExcelColumn(i*3+1);var sales=ExcelColumn(i*3+2);
            totalCells.Add(new Cell(new CellFormula($"SUM({bank}6:{bank}{row-1})")){StyleIndex=3U});
            totalCells.Add(new Cell(new CellFormula($"SUM({sales}5:{sales}{row-1})")){StyleIndex=3U});
            totalCells.Add(new Cell(new CellFormula(consolidado?$"SUM({ExcelColumn(i*3+3)}6:{ExcelColumn(i*3+3)}{row-1})":$"{sales}{row}-{bank}{row}")){StyleIndex=3U});
        }
        WriteRow(writer,row++,totalCells);
        var transitCells=new List<Cell>{Inline("EN TRANSITO / EN ESPERA")};
        foreach(var store in stores)
        {
            var amount=values.Where(p=>p.Key.Store==store).Sum(p=>p.Value.Transit);
            var transit=ranges.TryGetValue("CONCILIACION",out var detail)&&detail.Column("idEstadoPago") is not null
                ?FormulaCell($"SUMIFS({detail.Column("registrado")},{detail.Column("tienda")},{ExcelLiteral(store)},{detail.Column("idEstadoPago")},2402)",amount)
                :ExcelCell(amount,"moneda");
            transitCells.AddRange([ExcelCell(0m,"moneda"),transit,new Cell()]);
        }
        var transitRow=row;WriteRow(writer,row++,transitCells);
        var netCells=new List<Cell>{Inline("TOTAL NETO",2)};
        for(var i=0;i<stores.Length;i++)
        {
            var bank=ExcelColumn(i*3+1);var sales=ExcelColumn(i*3+2);var diff=ExcelColumn(i*3+3);
            netCells.Add(new Cell(new CellFormula($"{bank}{totalRow}")){StyleIndex=3U});
            netCells.Add(new Cell(new CellFormula($"{sales}{totalRow}-{sales}{transitRow}")){StyleIndex=3U});
            netCells.Add(new Cell(new CellFormula($"{diff}{totalRow}-{sales}{transitRow}")){StyleIndex=3U});
        }
        WriteRow(writer,row,netCells);writer.WriteEndElement();
        var merges=new MergeCells();for(var i=0;i<stores.Length;i++)merges.Append(new MergeCell{Reference=$"{ExcelColumn(i*3+1)}3:{ExcelColumn(i*3+3)}3"});
        if(stores.Length>0)writer.WriteElement(merges);writer.WriteEndElement();
    }
    private static Stylesheet ExcelStyles(string currency) => new(
        new NumberingFormats(new NumberingFormat{NumberFormatId=164U,FormatCode="Q#,##0.00;(Q#,##0.00);-"},
            new NumberingFormat{NumberFormatId=165U,FormatCode="dd/mm/yyyy"},new NumberingFormat{NumberFormatId=166U,FormatCode="dd/mm/yyyy hh:mm:ss"},
            new NumberingFormat{NumberFormatId=167U,FormatCode="0.00%"},
            new NumberingFormat{NumberFormatId=168U,FormatCode=currency=="USD"?"\"$\"#,##0.00;(\"$\"#,##0.00);\"$\"0.00":"\"Q\"#,##0.00;(\"Q\"#,##0.00);\"Q\"0.00"}){Count=5U},
        new Fonts(new Font(new FontSize{Val=9D},new FontName{Val="Arial"}),new Font(new Bold(),new FontSize{Val=14D},new Color{Rgb="FF1F3864"},new FontName{Val="Arial"}),
            new Font(new Bold(),new Color{Rgb="FFFFFFFF"},new FontName{Val="Arial"})){Count=3U},
        new Fills(new Fill(new PatternFill{PatternType=PatternValues.None}),new Fill(new PatternFill{PatternType=PatternValues.Gray125}),
            new Fill(new PatternFill(new ForegroundColor{Rgb="FF1F3864"}){PatternType=PatternValues.Solid})){Count=3U},
        new Borders(new Border()){Count=1U},new CellStyleFormats(new CellFormat()){Count=1U},
        new CellFormats(new CellFormat{FontId=0U,FillId=0U,BorderId=0U},new CellFormat{FontId=1U,ApplyFont=true},new CellFormat{FontId=2U,FillId=2U,ApplyFont=true,ApplyFill=true},
            new CellFormat{NumberFormatId=164U,ApplyNumberFormat=true},new CellFormat{NumberFormatId=165U,ApplyNumberFormat=true},
            new CellFormat{NumberFormatId=166U,ApplyNumberFormat=true},new CellFormat{NumberFormatId=167U,ApplyNumberFormat=true},
            new CellFormat{NumberFormatId=168U,ApplyNumberFormat=true}){Count=8U},
        new CellStyles(new CellStyle{Name="Normal",FormatId=0U,BuiltinId=0U}){Count=1U});
}

using System.Globalization;
using Finanzas.Application.Conciliacion;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Finanzas.Infrastructure.Conciliacion;

internal sealed partial class ConciliacionConsultasSql
{
    internal static ConciliacionColumna[] ExportColumns(string view, string provider, IReadOnlyList<ConciliacionColumna> source)
    {
        if (provider=="VISANET" && view=="LIQUIDACIONES")
        {
            return source.Where(c=>!c.Oculta || c.Campo=="nombreArchivo").Select(c=>c with
            {
                Oculta=false,
                Etiqueta=c.Campo switch
                {
                    "nombreArchivo"=>"Archivo de liquidación", "fechaPago"=>"Fecha de pago", "fechaCierre"=>"Fecha de cierre",
                    "afiliacion"=>"Afiliación", "terminal"=>"Terminal", "lote"=>"Lote", "tarjeta"=>"Últimos 4",
                    "fechaVenta"=>"Fecha de venta", "horaVenta"=>"Hora de venta", "autorizacion"=>"Autorización",
                    "marca"=>"Marca", "liquidado"=>"Consumo", "comision"=>"Comisión", "ivaVenta"=>"IVA", "neto"=>"Líquido",
                    "enRegistroVentas"=>"¿En registro de ventas?", "tienda"=>"Tienda", _=>c.Etiqueta,
                }
            }).ToArray();
        }
        var itemNotes = view is "PENDIENTES" or "SIN_REGISTRO";
        var pending = new HashSet<string> { "tipoPendiente", "tienda", "restaurante", "fecha", "operacionInterna", "noFactura", "serie", "registrado",
            "autorizacion", "referencia", "afiliacion", "terminalPuntoVenta", "tarjeta", "nombreCajero", "estadoPago", "observacion", "clasificacionTemporal", "comentarioRevision" };
        var columns = source.Where(c => (!c.Oculta || c.Campo is "nombreArchivo" or "requiereValidacion" or "idEstadoPago" || itemNotes && c.Campo=="comentarioRevision") &&
            !(provider=="VISANET" && (view is "DEPOSITOS" or "DESCUENTOS") && (c.Campo is "netoOriginal" or "origen" or "montoDetalleInformativo" or "aplicacionDescuento" or "tratamiento")) &&
            (view != "PENDIENTES" || pending.Contains(c.Campo))&&
            (view!="SIN_REGISTRO"||(provider=="VISANET" && c.Campo is "comision" or "neto")||new[]{"tienda","restaurante","nombreArchivo","fechaPago","fechaVenta","fechaNegocioAplicada","horaVenta","liquidacion","codigoComercio","nombreComercio","lote","terminal","autorizacionExterna","tarjetaExterna","marca","liquidado","estadoPago","clasificacionTemporal","saldoAnterior","observacion","comentarioRevision"}.Contains(c.Campo))&&
            !(provider=="CREDOMATIC"&&view=="LIQUIDACIONES"&&c.Campo is "tasaIva" or "tasaRetencion")&&
            // El desglose por fecha de venta ya va en su tabla de fórmulas; en la tabla principal quedaría vacío.
            !(view=="RESUMEN"&&c.Campo is "pagadas" or "montoPagado" or "pendientes" or "montoPendiente" or "enEspera" or "montoEspera" or "tasaPagado" or "comision" or "neto")).Select(c => c with
            {
                Oculta = c.Campo=="nombreArchivo" || itemNotes && c.Campo=="comentarioRevision" ? false : c.Oculta,
                Etiqueta = c.Campo switch
                {
                    "nombreArchivo" => "Archivo de origen",
                    "comentarioRevision" when itemNotes => "Observaciones",
                    "observacion" when itemNotes => "Detalle del cruce",
                    "ivaComision" => provider == "VISANET" ? "IVA sobre comisión reportado" : "IVA sobre comisión calculado",
                    "retencion" => provider == "VISANET" ? "Retención reportada" : "Retención calculada",
                    "autorizacion" when view is "LIQUIDACIONES" or "DEPOSITOS" or "DESCUENTOS" => $"Autorización {provider}",
                    "afiliacion" when view is "LIQUIDACIONES" or "DEPOSITOS" or "DESCUENTOS" => $"Afiliación {provider}",
                    "tarjeta" when view is "LIQUIDACIONES" or "DESCUENTOS" => $"Últimos 4 · {provider}",
                    "monto" when view == "DESCUENTOS" => "Descuento aplicado al depósito",
                    "neto" when view == "DEPOSITOS" => "Líquido depositado",
                    "montoDetalleInformativo" => "Detalle informativo (no sumar al aplicado)",
                    "saldoAnterior" => "Saldo anterior",
                    "seccion"=>"Grupo", "concepto"=>"Concepto", "cantidad"=>"Transacciones", "importe"=>"Importe", "tasa"=>"Tasa",
                    "registrado" when view == "RESUMEN" => "BellConnect",
                    "liquidado" when view == "RESUMEN" => "Adquirente · bruto",
                    "diferencia" when view == "RESUMEN" => "Diferencia / control (debe ser cero)",
                    _ => c.Etiqueta,
                }
            }).ToList();
        if (view == "RESTAURANTES")
        {
            columns.Insert(columns.FindIndex(c=>c.Campo=="estado")+1,new("observaciones","Observaciones","texto"));
            columns.Insert(columns.FindIndex(c => c.Campo == "registrado") + 1, new("totalAcobrar", "Total a cobrar", "moneda"));
            var explicacion = columns.FindIndex(c => c.Campo == "explicacion");
            if (explicacion >= 0) columns[explicacion] = columns[explicacion] with { Etiqueta = "Explicación financiera" };
            else columns.Add(new("explicacion", "Explicación financiera", "texto"));
        }
        return columns.ToArray();
    }

    private sealed record ExportRange(string Sheet, ConciliacionColumna[] Columns, uint LastRow)
    {
        internal string? Column(string field)
        {
            var index = Array.FindIndex(Columns, c => c.Campo == field);
            return index < 0 ? null : $"'{Sheet.Replace("'", "''")}'!${ExcelColumn(index)}$5:${ExcelColumn(index)}${Math.Max(5, LastRow)}";
        }
    }
    private static Cell FormulaCell(string formula, object? cached, string type = "moneda")
    {
        var cell = ExcelCell(cached, type);
        cell.CellFormula = new CellFormula(formula);
        // Numeric formulas must not retain the inline-string type of a blank/text source.
        cell.DataType = null;
        cell.StyleIndex = type == "moneda" ? 3U : type == "porcentaje" ? 6U : type=="fecha"?4U:0U;
        return cell;
    }
    private static string ExcelLiteral(string text) => "\"" + text.Replace("\"", "\"\"") + "\"";

    private static Cell ExportCell(string view, ConciliacionColumna column, IReadOnlyDictionary<string, object?> data,
        uint row, ConciliacionColumna[] columns, IReadOnlyDictionary<string, ExportRange> ranges, ConciliacionResponse cut)
    {
        data.TryGetValue(column.Campo, out var value);
        string Local(string field) => $"{ExcelColumn(Array.FindIndex(columns, c => c.Campo == field))}{row}";
        if(cut.Proveedor=="CREDOMATIC"&&view=="LIQUIDACIONES")
        {
            var formula=column.Campo switch {
                "ivaComision"=>$"ROUND({Local("comision")}*'Descuentos'!$C$6,2)",
                "retencion"=>$"ROUND({Local("liquidado")}/(1+'Descuentos'!$C$6)*'Descuentos'!$C$6*'Descuentos'!$C$7,2)",
                "otrosAjustes"=>$"{Local("liquidado")}-{Local("comision")}-{Local("ivaComision")}-{Local("retencion")}-{Local("neto")}",
                "totalDescuentos"=>$"{Local("liquidado")}-{Local("neto")}",_=>null};
            if(formula is not null)return FormulaCell(formula,value);
        }
        if(cut.Proveedor=="CREDOMATIC"&&view=="DESCUENTOS"&&ranges.TryGetValue("LIQUIDACIONES",out var lots))
        {
            var field=row switch{5=>"comision",6=>"ivaComision",7=>"retencion",8=>"otrosAjustes",9=>"totalDescuentos",_=>null};
            if(column.Campo=="importe"&&field is not null)return FormulaCell($"SUM({lots.Column(field)})",value);
            if(column.Campo=="tasa"&&row==5)return FormulaCell($"IFERROR(SUM({lots.Column("comision")})/SUM({lots.Column("liquidado")}),0)",value,"porcentaje");
        }
        if (view == "RESTAURANTES")
        {
            if (column.Campo == "totalAcobrar") return FormulaCell($"{Local("saldoAnterior")}+{Local("registrado")}",
                Convert.ToDecimal(data["saldoAnterior"] ?? 0) + Convert.ToDecimal(data["registrado"] ?? 0));
            if (column.Campo == "diferenciaFinal") return FormulaCell($"{Local("totalAcobrar")}-{Local("liquidado")}", value);
            if (column.Campo == "diferenciaNeta") return FormulaCell($"{Local("diferenciaFinal")}-{Local("transito")}", value);
            if (column.Campo == "explicacion" && Convert.ToString(data.GetValueOrDefault("explicacion")) is { Length: > 0 } calculada)
                return Inline(calculada);
            if (column.Campo == "explicacion") return Inline(Convert.ToString(data.GetValueOrDefault("estado")) == "Sin cobertura interna"
                ? "Sin ventas internas suficientes para confirmar el cuadre; no concluir faltantes."
                : "Saldo anterior + ventas del período − liquidado bruto − ventas en tránsito. Revisar pendientes y pagos sin registro.");
            if (ranges.TryGetValue("CONCILIACION", out var detail) && ranges.TryGetValue("SIN_REGISTRO", out var external))
            {
                var store = Local("tienda");
                string Sum(ExportRange range, string field) => range.Column(field) is { } amount && range.Column("tienda") is { } stores
                    ? $"SUMIF({stores},{store},{amount})" : "0";
                var expression = column.Campo switch
                {
                    "registrado" => $"SUMIFS({detail.Column("registrado")},{detail.Column("tienda")},{store},{detail.Column("fecha")},\">=\"&DATE({cut.FechaInicio.Replace('-', ',')}))",
                    "saldoAnterior" when detail.Column("saldoAnterior") is not null => $"{Sum(detail, "saldoAnterior")}+{Sum(external, "saldoAnterior")}",
                    "liquidado" => $"{Sum(detail, "liquidado")}+{Sum(external, "liquidado")}",
                    "transito" when detail.Column("idEstadoPago") is not null => $"SUMIFS({detail.Column("registrado")},{detail.Column("tienda")},{store},{detail.Column("idEstadoPago")},2402)",
                    _ => null,
                };
                if (expression is not null) return FormulaCell(expression, value);
            }
        }
        if (view == "RESUMEN" && ranges.TryGetValue("CONCILIACION", out var matches))
        {
            var section = Convert.ToString(data["seccion"]);
            var concept = Convert.ToString(data["concepto"]) ?? "";
            var field = column.Campo;
            string? expression = null;
            if (section == "INDICADORES" && concept == "Ventas registradas")
                expression = field == "cantidad" ? $"COUNT({matches.Column("registrado")})" : field == "registrado" ? $"SUM({matches.Column("registrado")})" : null;
            if (section == "METODOS" && matches.Column("requiereValidacion") is { } validation)
            {
                var warning = concept.EndsWith(" - validar", StringComparison.Ordinal);
                var method = concept.Replace(" - validar", "", StringComparison.Ordinal);
                var criteria = $"{matches.Column("metodoCruce")},{ExcelLiteral(MethodLabel(method == "SIN CRUCE" ? "" : method))},{validation},{(warning ? "TRUE" : "FALSE")}";
                expression = field == "cantidad" ? $"COUNTIFS({criteria})" : field is "registrado" or "liquidado"
                    ? $"SUMIFS({matches.Column(field)},{criteria})" : field == "diferencia" ? $"SUMIFS({matches.Column("montoDiferencia")},{criteria})" : null;
            }
            if (expression is not null) return FormulaCell(expression, value, column.Tipo);
        }
        if(view=="RESUMEN"&&column.Campo=="concepto"&&Convert.ToString(data["seccion"])=="METODOS")return Inline(MethodLabel(Convert.ToString(value)!.Replace(" - validar",""))+(Convert.ToString(value)!.EndsWith(" - validar")?" · revisar":""));
        return CeldaDeDato(column,value);
    }

    private static Cell CeldaDeDato(ConciliacionColumna column, object? value)
    {
        if(column.Campo=="metodoCruce"&&value is string code)return Inline(MethodLabel(code));
        if (column.Campo == "estadoPago" && value is string state)
            return Inline(state switch
            {
                "LOCALIZADO" => "Pagada",
                "PENDIENTE" => "Pendiente por revisar",
                "ESPERANDO_LIQUIDACION" => "En tránsito",
                "SIN_REGISTRO_INTERNO" => "Liquidado sin registro",
                "DATOS_INSUFICIENTES" => "Sin cobertura interna",
                _ => state
            });
        return ExcelCell(column.Campo=="observacion"&&value is string observation
            ? TextoFinanciero(observation) : value, column.Tipo);
    }

    private static string MethodLabel(string code)=>code switch{
        "AUTORIZACION_UNICA"=>"Autorización única",
        "EXACTA"=>"Coincidencia exacta","AUTORIZACION_MONTO"=>"Autorización y monto","TARJETA_NO_COINCIDE"=>"Autorización y monto; tarjeta por revisar",
        "MADRUGADA_SIN_TARJETA_POS"=>"Pago de madrugada identificado sin los últimos cuatro del POS",
        "AUTORIZACION_MONTO_DIFIERE"=>"Autorización; monto diferente","TB_FECHA_HORA_MONTO"=>"Tienda, fecha, hora y monto",
        "TB_FECHA_MONTO_HORA_APROX"=>"Tienda, fecha y monto; hora aproximada","COBRO_POSTERIOR"=>"Cobro posterior",_=>code};

    private static void WriteSummaryBreakdowns(OpenXmlWriter writer, ref uint row, IReadOnlyList<Dictionary<string, object?>> summary,
        IReadOnlyDictionary<string, ExportRange> ranges,string provider)
    {
        if (!ranges.TryGetValue("CONCILIACION", out var detail) || detail.Column("idEstadoPago") is null) return;
        row += 2;
        WriteRow(writer, row++, [Inline("CONTROL POR FECHA DE VENTA · fórmulas sobre Conciliación", 1)]);
        var dateHeaders=new[] { "Fecha", "Registradas", "Venta BellConnect", "Pagadas", "Importe pagado", "Por revisar", "Importe por revisar", "En tránsito", "Importe en tránsito", "% cobrado por monto" };
        WriteRow(writer,row++,dateHeaders.Concat(provider=="VISANET"?new[]{"Comisión del detalle","Neto del detalle (no depósito)"}:[]).Select(s=>Inline(s,2)));
        var firstDateRow=row;
        foreach (var item in summary.Where(d => Convert.ToString(d["seccion"]) == "FECHA DE VENTA"))
        {
            if (!DateTime.TryParseExact(Convert.ToString(item["concepto"]), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
            var criteria = $"{detail.Column("fecha")},A{row}";
            string Count(int? state) => $"COUNTIFS({criteria}{(state is null ? "" : $",{detail.Column("idEstadoPago")},{state}")})";
            string Sum(int? state) => $"SUMIFS({detail.Column("registrado")},{criteria}{(state is null ? "" : $",{detail.Column("idEstadoPago")},{state}")})";
            var dateRow=row;
            Cell BankSum(string field) => ranges.TryGetValue("SIN_REGISTRO",out var external)
                ? FormulaCell($"SUMIFS({detail.Column(field)},{detail.Column("fechaVenta")},A{dateRow})+SUMIFS({external.Column(field)},{external.Column("fechaVenta")},A{dateRow})",null) : new Cell();
            var dateCells=new List<Cell>{ExcelCell(date, "fecha"), FormulaCell(Count(null), null, "numero"), FormulaCell(Sum(null), item["registrado"]),
                FormulaCell(Count(2400), null, "numero"), FormulaCell(Sum(2400), null),
                FormulaCell(Count(2401), null, "numero"), FormulaCell(Sum(2401), null),
                FormulaCell(Count(2402), null, "numero"), FormulaCell(Sum(2402), null),
                FormulaCell($"IFERROR(E{row}/C{row},0)", null, "porcentaje")};
            if(provider=="VISANET")dateCells.AddRange([BankSum("comision"),BankSum("neto")]);
            WriteRow(writer,row,dateCells);
            row++;
        }
        if(row>firstDateRow){var total=new List<Cell>{Inline("TOTAL",2)};for(var c=1;c<dateHeaders.Length;c++)total.Add(FormulaCell(c==9?$"IFERROR(E{row}/C{row},0)":$"SUM({ExcelColumn(c)}{firstDateRow}:{ExcelColumn(c)}{row-1})",null,c is 1 or 3 or 5 or 7?"numero":c==9?"porcentaje":"moneda"));WriteRow(writer,row++,total);}
        if(provider=="CREDOMATIC"){WriteCredomaticFiles(writer,ref row,summary,ranges);return;}
        row += 2;
        WriteRow(writer, row++, [Inline("CONTROL BANCARIO POR ARCHIVO · descuentos aplicados una sola vez", 1)]);
        WriteRow(writer, row++, new[] { "Archivo", "Transacciones", "Consumo", "Comisión", "IVA comisión", "Retención", "Descuento aplicado", "Depósito bancario", "Diferencia", "Nota" }.Select(s => Inline(s, 2)));
        foreach (var file in summary.Where(d => Convert.ToString(d["seccion"]) == "ARCHIVO - BRUTO / NETO"))
        {
            var name = Convert.ToString(file["concepto"]) ?? "";
            object? Fee(string section) => summary.FirstOrDefault(d => Convert.ToString(d["seccion"]) == section && Convert.ToString(d["concepto"]) == name)?.GetValueOrDefault("registrado");
            WriteRow(writer, row, [Inline(name), ExcelCell(file["cantidad"], "numero"), ExcelCell(file["registrado"], "moneda"),
                ExcelCell(Fee("ARCHIVO - COMISION"), "moneda"), ExcelCell(Fee("ARCHIVO - IVA COMISION"), "moneda"),
                ExcelCell(Fee("ARCHIVO - RETENCION"), "moneda"), ExcelCell(Fee("ARCHIVO - DESCUENTO APLICADO"), "moneda"),
                ExcelCell(file["liquidado"], "moneda"), FormulaCell($"ROUND(C{row}-D{row}-E{row}-F{row}-G{row}-H{row},2)", file["diferencia"]),
                Inline(Convert.ToInt32(file["cantidad"] ?? 0) == 0 ? "Archivo sin transacciones" : "Consumo y cargos de PAGOS LOTE; depósito PAGO; descuento DESC. No usar neto de DETALLE para sustituir el depósito.")]);
            row++;
        }
    }
}

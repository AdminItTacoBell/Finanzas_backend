using Finanzas.Application.Conciliacion;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Finanzas.Infrastructure.Conciliacion;

internal sealed partial class ConciliacionConsultasSql
{
    private static void WriteCredomaticFiles(OpenXmlWriter writer,ref uint row,IReadOnlyList<Dictionary<string,object?>> summary,
        IReadOnlyDictionary<string,ExportRange> ranges)
    {
        if(!ranges.TryGetValue("LIQUIDACIONES",out var lots))return;
        row+=2;
        WriteRow(writer,row++,[Inline("LIQUIDACIONES POR ARCHIVO · importes por lote, sin repetir transacciones",1)]);
        WriteRow(writer,row++,new[]{"Archivo","Fecha de pago","Transacciones","Venta bruta","Comisión","IVA comisión","Retención IVA","Otros / ajustes","Total descuentos","Pago neto","Venta menos detalle"}.Select(s=>Inline(s,2)));
        foreach(var file in summary.Where(s=>Convert.ToString(s["seccion"])=="ARCHIVO - BRUTO / NETO"))
        {
            var current=row;
            string Sum(string field)=>$"SUMIF({lots.Column("nombreArchivo")},A{current},{lots.Column(field)})";
            var date=FormulaCell($"IFERROR(INDEX({lots.Column("fechaPago")},MATCH(A{current},{lots.Column("nombreArchivo")},0)),\"\")",null,"fecha");
            WriteRow(writer,row++,[Inline(Convert.ToString(file["concepto"])??""),date,
                FormulaCell(Sum("transacciones"),file["cantidad"],"numero"),FormulaCell(Sum("liquidado"),file["registrado"]),
                FormulaCell(Sum("comision"),null),FormulaCell(Sum("ivaComision"),null),FormulaCell(Sum("retencion"),null),
                FormulaCell(Sum("otrosAjustes"),null),FormulaCell(Sum("totalDescuentos"),null),FormulaCell(Sum("neto"),file["liquidado"]),
                FormulaCell($"ROUND({Sum("liquidado")}-{Sum("sumaDetalle")},2)",0m)]);
        }
    }
}

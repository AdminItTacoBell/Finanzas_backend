using ClosedXML.Excel;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;

namespace Finanzas.Infrastructure.Conciliacion;

// Adaptación en memoria: el archivo, su hash y su nombre originales nunca se sustituyen.
internal static class ConciliacionLibroCrudo
{
    internal static bool EsXls(byte[] bytes) => bytes.AsSpan().StartsWith(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 });

    internal static XLWorkbook Abrir(byte[] bytes, CancellationToken ct)
    {
        using var stream = new MemoryStream(bytes, false);
        if (!EsXls(bytes)) return new XLWorkbook(stream);
        using var legacy = new HSSFWorkbook(stream);
        if (legacy.NumberOfSheets > 20) throw new InvalidOperationException("El crudo contiene demasiadas hojas.");
        var book = new XLWorkbook();
        try
        {
            for (var index = 0; index < legacy.NumberOfSheets; index++)
            {
                var source = legacy.GetSheetAt(index);
                var target = book.AddWorksheet(source.SheetName);
                for (var rowIndex = source.FirstRowNum; rowIndex <= source.LastRowNum; rowIndex++)
                {
                    ct.ThrowIfCancellationRequested();
                    var row = source.GetRow(rowIndex);
                    if (row is null) continue;
                    if (rowIndex >= 250000 || row.LastCellNum > 100)
                        throw new InvalidOperationException("El archivo excede el tamaño de lectura permitido para un crudo diario.");
                    foreach (var cell in row.Cells)
                    {
                        var output = target.Cell(rowIndex + 1, cell.ColumnIndex + 1);
                        switch (cell.CellType)
                        {
                            case CellType.Formula:
                                // No evaluar fórmulas ni usar su valor en caché: el normalizador las rechazará si son relevantes.
                                output.FormulaA1 = cell.CellFormula;
                                break;
                            case CellType.String: output.Value = cell.StringCellValue; break;
                            case CellType.Numeric:
                                if (DateUtil.IsCellDateFormatted(cell) && cell.DateCellValue is DateTime date) output.Value = date;
                                else output.Value = cell.NumericCellValue;
                                output.Style.NumberFormat.Format = cell.CellStyle.GetDataFormatString();
                                break;
                            case CellType.Boolean: output.Value = cell.BooleanCellValue; break;
                            case CellType.Error: throw new InvalidOperationException("El crudo contiene una celda con error de Excel.");
                        }
                    }
                }
            }
            return book;
        }
        catch { book.Dispose(); throw; }
    }
}

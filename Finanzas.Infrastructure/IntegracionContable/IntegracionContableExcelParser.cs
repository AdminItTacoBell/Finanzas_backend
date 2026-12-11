using ClosedXML.Excel;

namespace Finanzas.Infrastructure.IntegracionContable;

internal static class IntegracionContableExcelParser
{
    private const int HeaderRow = 1;
    private const int FirstDataRow = 2;
    private const int FechaColumn = 1;
    private const int ReferenciaColumn = 2;
    private const int CuentaColumn = 3;
    private const int DescripcionColumn = 4;
    private const int DebitoColumn = 5;
    private const int CreditoColumn = 6;

    public static IntegracionContableParsedWorkbook Parse(byte[] fileContent)
    {
        using var stream = new MemoryStream(fileContent, writable: false);
        using var workbook = new XLWorkbook(stream);
        var worksheet = workbook.Worksheets.FirstOrDefault()
            ?? throw new InvalidOperationException("La plantilla no contiene hojas para procesar.");

        ValidateHeaders(worksheet);

        var usedLastRow = worksheet.LastRowUsed()?.RowNumber() ?? FirstDataRow - 1;
        if (usedLastRow < FirstDataRow)
        {
            throw new InvalidOperationException("La plantilla no contiene lineas contables.");
        }

        var lineas = new List<IntegracionContableParsedLine>();
        var precisionIssues = new List<IntegracionContablePrecisionIssue>();
        DateTime? fechaTransaccion = null;
        string? referencia = null;

        for (var rowNumber = FirstDataRow; rowNumber <= usedLastRow; rowNumber++)
        {
            var row = worksheet.Row(rowNumber);

            var numeroCuenta = row.Cell(CuentaColumn).GetString().Trim();
            var descripcion = NullIfEmpty(row.Cell(DescripcionColumn).GetString());
            var montoDebito = ReadAmount(row.Cell(DebitoColumn), rowNumber, "debito", precisionIssues);
            var montoCredito = ReadAmount(row.Cell(CreditoColumn), rowNumber, "credito", precisionIssues);

            if (string.IsNullOrWhiteSpace(numeroCuenta) && montoDebito == 0m && montoCredito == 0m)
            {
                continue;
            }

            fechaTransaccion ??= ReadDate(row.Cell(FechaColumn));
            referencia ??= NullIfEmpty(row.Cell(ReferenciaColumn).GetString());

            lineas.Add(new IntegracionContableParsedLine(
                lineas.Count + 1,
                numeroCuenta,
                descripcion,
                montoDebito,
                montoCredito));
        }

        if (lineas.Count == 0)
        {
            throw new InvalidOperationException("La plantilla no contiene lineas contables validas.");
        }

        if (!fechaTransaccion.HasValue)
        {
            throw new InvalidOperationException("No se encontro la fecha de transaccion en la plantilla.");
        }

        if (string.IsNullOrWhiteSpace(referencia))
        {
            throw new InvalidOperationException("No se encontro la referencia en la plantilla.");
        }

        return new IntegracionContableParsedWorkbook(
            fechaTransaccion.Value.Date,
            referencia.Trim(),
            lineas,
            precisionIssues);
    }

    private static void ValidateHeaders(IXLWorksheet worksheet)
    {
        static string Normalize(string value) => value.Trim().ToUpperInvariant();

        var expectedHeaders = new Dictionary<int, string>
        {
            [FechaColumn] = "FECHA DE TRANSACCIÓN:",
            [ReferenciaColumn] = "REFERENCIA:",
            [CuentaColumn] = "CUENTA",
            [DescripcionColumn] = "DESCRIPCIÓN",
            [DebitoColumn] = "DÉBITO",
            [CreditoColumn] = "CRÉDITO",
        };

        foreach (var (column, expectedHeader) in expectedHeaders)
        {
            var value = worksheet.Cell(HeaderRow, column).GetString();
            if (Normalize(value) != Normalize(expectedHeader))
            {
                throw new InvalidOperationException("La plantilla de Integracion Contable no coincide con el formato esperado.");
            }
        }
    }

    private static DateTime ReadDate(IXLCell cell)
    {
        if (cell.IsEmpty())
        {
            throw new InvalidOperationException("La fecha de transaccion esta vacia en la plantilla.");
        }

        if (cell.TryGetValue<DateTime>(out var dateValue))
        {
            return dateValue.Date;
        }

        if (cell.TryGetValue<double>(out var oaDate))
        {
            return DateTime.FromOADate(oaDate).Date;
        }

        if (DateTime.TryParse(cell.GetString(), out var parsedDate))
        {
            return parsedDate.Date;
        }

        throw new InvalidOperationException("No se pudo interpretar la fecha de transaccion de la plantilla.");
    }

    private static decimal ReadDecimal(IXLCell cell)
    {
        if (cell.IsEmpty())
        {
            return 0m;
        }

        if (cell.TryGetValue<decimal>(out var decimalValue))
        {
            return decimalValue;
        }

        if (cell.TryGetValue<double>(out var doubleValue))
        {
            return Convert.ToDecimal(doubleValue);
        }

        return decimal.TryParse(cell.GetString(), out var parsed) ? parsed : 0m;
    }

    private static decimal ReadAmount(
        IXLCell cell,
        int rowNumber,
        string columnName,
        ICollection<IntegracionContablePrecisionIssue> precisionIssues)
    {
        var rawAmount = ReadDecimal(cell);
        var accountingAmount = decimal.Round(rawAmount, 2, MidpointRounding.AwayFromZero);

        if (rawAmount != accountingAmount)
        {
            precisionIssues.Add(new IntegracionContablePrecisionIssue(
                rowNumber,
                columnName,
                rawAmount,
                accountingAmount));
        }

        return accountingAmount;
    }

    private static string? NullIfEmpty(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized;
    }
}

internal sealed record IntegracionContableParsedWorkbook(
    DateTime FechaTransaccion,
    string Referencia,
    IReadOnlyList<IntegracionContableParsedLine> Lineas,
    IReadOnlyList<IntegracionContablePrecisionIssue> PrecisionIssues)
{
    public int TotalLineas => Lineas.Count;
    public decimal TotalDebito => Lineas.Sum(x => x.MontoDebito);
    public decimal TotalCredito => Lineas.Sum(x => x.MontoCredito);
}

internal sealed record IntegracionContableParsedLine(
    int OrdenLinea,
    string NumeroCuenta,
    string? Descripcion,
    decimal MontoDebito,
    decimal MontoCredito);

internal sealed record IntegracionContablePrecisionIssue(
    int NumeroFila,
    string Columna,
    decimal ValorOriginal,
    decimal ValorContabilizado);

using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;

namespace Finanzas.Infrastructure.Conciliacion;

internal static class ConciliacionCeldasCrudo
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    internal static string? Texto(IXLCell cell)
    {
        if (cell.HasFormula) throw Error(cell, "Las formulas no se evaluan en el crudo.");
        if (cell.IsEmpty()) return null;
        var value = cell.DataType == XLDataType.Number
            ? cell.GetDouble().ToString("0.################", Invariant) : cell.GetString().Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    internal static string? Autorizacion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim() == "-") return null;
        var text = value.Trim().ToUpperInvariant();
        return text.All(char.IsAsciiDigit) ? text.TrimStart('0') is { Length: > 0 } number ? number : null : text;
    }

    internal static string? Afiliacion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var digits = string.Concat(value.Where(char.IsAsciiDigit)).TrimStart('0');
        return digits.Length == 0 ? null : digits;
    }

    internal static string? Marca(string? value)
    {
        var first = value?.Trim().FirstOrDefault();
        return first switch { '4' => "VISA", '5' or '2' => "MASTERCARD", '3' => "AMEX", _ => null };
    }

    internal static string? Tarjeta(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim() is "0" or "0000" or "-") return null;
        var suffix = Regex.Match(value.Trim(), @"\d{1,4}$");
        return suffix.Success ? suffix.Value.PadLeft(4, '0') : null;
    }

    internal static TimeSpan? Hora(IXLCell cell)
    {
        if (cell.HasFormula) throw Error(cell, "Hora calculada por formula.");
        if (cell.IsEmpty()) return null;
        if (cell.DataType == XLDataType.TimeSpan) return HoraValida(cell, cell.GetTimeSpan());
        if (cell.DataType == XLDataType.Number && cell.TryGetValue<double>(out var fraction) && fraction is >= 0 and < 1)
            return HoraValida(cell, TimeSpan.FromSeconds(Math.Round(fraction * 86400, MidpointRounding.AwayFromZero)));
        if (TimeSpan.TryParseExact(Texto(cell), [@"hh\:mm\:ss", @"h\:mm\:ss", @"hh\:mm"], Invariant, out var time))
            return HoraValida(cell, time);
        throw Error(cell, "Hora invalida.");
    }

    private static TimeSpan HoraValida(IXLCell cell, TimeSpan time) => time >= TimeSpan.Zero && time < TimeSpan.FromDays(1)
        ? time : throw Error(cell, "Hora fuera del dia.");

    internal static decimal? Importe(IXLCell cell, string campo, bool requerido,
        bool recuperarFecha, List<ConciliacionEvidenciaImporte> evidencia)
    {
        if (cell.HasFormula) throw Error(cell, "Importe calculado por formula.");
        if (cell.IsEmpty() || (cell.DataType == XLDataType.Text && string.IsNullOrWhiteSpace(cell.GetString())))
            return requerido ? throw Error(cell, $"Falta {campo}.") : null;
        decimal value;
        if (cell.DataType == XLDataType.Text)
        {
            var text = cell.GetString().Trim();
            var negative = text.StartsWith('(') && text.EndsWith(')');
            if (negative) text = text[1..^1].Trim();
            if (text.StartsWith("Q", StringComparison.OrdinalIgnoreCase)) text = text[1..].Trim();
            // Acepta millares agrupados y punto decimal, no formatos ambiguos como 12,34.
            if (!Regex.IsMatch(text, @"^[+-]?(?:\d+|\d{1,3}(?:,\d{3})+)(?:\.\d{1,2})?$"))
                throw Error(cell, $"Formato monetario no reconocido en {campo}.");
            if (!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands, Invariant, out value))
                throw Error(cell, $"Importe fuera de rango en {campo}.");
            if (negative) { if (value < 0) throw Error(cell, "Signo monetario duplicado."); value = -value; }
        }
        else if (cell.DataType == XLDataType.DateTime)
        {
            if (!recuperarFecha) throw Error(cell, $"Fecha encontrada en {campo}; no se admite como dinero para este proveedor.");
            var format = cell.Style.NumberFormat.Format.ToLowerInvariant().Replace("\\", "").Replace("\"", "");
            var date = cell.GetDateTime();
            if (date.TimeOfDay != TimeSpan.Zero) throw Error(cell, $"Fecha monetaria con hora no soportada en {campo}.");
            // Solo formatos comprobados en el crudo. No redondear seriales ni adivinar otros formatos.
            var interpreted = format switch
            {
                "yyyy.mm" when date.Day == 1 => $"{date.Year:D4}.{date.Month:D2}",
                "yyyy.m" when date.Day == 1 => $"{date.Year:D4}.{date.Month}",
                "dd.mm" => $"{date.Day:D2}.{date.Month:D2}",
                "d.m" => $"{date.Day}.{date.Month}",
                _ => throw Error(cell, $"Formato fecha monetario no soportado en {campo}."),
            };
            value = decimal.Parse(interpreted, Invariant);
            evidencia.Add(new(cell.Worksheet.Name, cell.Address.RowNumber, cell.Address.ColumnLetter, campo,
                cell.DataType.ToString(), date.ToString("O", Invariant), cell.Style.NumberFormat.Format, value,
                "RECUPERADO_FORMATO_FECHA"));
        }
        else if (cell.DataType == XLDataType.Number && cell.TryGetValue<decimal>(out value)) { }
        else throw Error(cell, $"Tipo de celda no monetario en {campo}.");
        if (value != decimal.Round(value, 2) || value > 999999999999999.99m || value < -999999999999999.99m)
            throw Error(cell, $"Importe fuera de precision/rango en {campo}; no se redondea silenciosamente.");
        return value;
    }

    internal static InvalidOperationException Error(IXLCell cell, string message) =>
        new($"{message} Hoja «{cell.Worksheet.Name}», fila {cell.Address.RowNumber}, columna {cell.Address.ColumnLetter}.");
}

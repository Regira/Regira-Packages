using System.Globalization;

namespace Regira.Office.Csv.CsvHelper.Internal;

internal static class CsvValueFormatter
{
    /// <summary>
    /// The text of a field: <c>null</c> is empty, and a formattable value is written with <paramref name="culture"/> and,
    /// when given, <paramref name="format"/> (a date with the culture's general pattern otherwise).
    /// </summary>
    public static string Format(object? value, CultureInfo culture, string? format)
        => value switch
        {
            null => string.Empty,
            string text => text,
            IFormattable formattable => formattable.ToString(format, culture),
            _ => value.ToString() ?? string.Empty,
        };
}

using System.Text.RegularExpressions;

namespace Regira.Utilities;

/// <summary>
/// Bounds the precision a standard .NET format asks for, such as the 6 of <c>D6</c> or the 2 of <c>N2</c>: the precision is
/// the number of digits written, so a format that comes from a template or a user decides how long the text becomes.
/// </summary>
public static class FormatPrecisionUtility
{
    /// <summary>The largest precision <see cref="StringUtility.Inject(string?, System.Collections.Hashtable?, System.Globalization.CultureInfo?)"/> accepts, and the template parser's default: 50.</summary>
    public const int DefaultMaxPrecision = 50;

    /// <summary>
    /// Whether <paramref name="format"/> is a standard format (one letter and a number) whose precision is larger than
    /// <paramref name="maxPrecision"/>, or too large to read as a number. Custom formats such as <c>0.00</c> and formats
    /// without a precision are never refused: what they write grows with the format's own length, not with a number in it.
    /// </summary>
    /// <param name="format">The format, such as <c>D6</c>, <c>N2</c> or <c>dd/MM/yyyy</c>.</param>
    /// <param name="maxPrecision">The largest precision allowed.</param>
    /// <param name="precision">The precision as written in the format, when it is a standard format; otherwise empty.</param>
    public static bool ExceedsMaxPrecision(string format, int maxPrecision, out string precision)
    {
        var match = StandardFormatPrecision.Match(format);
        precision = match.Success ? match.Groups[1].Value : string.Empty;
        return match.Success && (!int.TryParse(precision, out var digits) || digits > maxPrecision);
    }

    // a standard format: one letter and a precision, such as D6 or N2
    private static readonly Regex StandardFormatPrecision = new(@"^[A-Za-z](\d+)$", RegexOptions.Compiled);
}

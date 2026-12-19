namespace Regira.Invoicing.Billit.Services;

internal static class BillitUrl
{
    /// <summary>
    /// <paramref name="value"/> as one escaped path segment: a <c>/</c>, <c>?</c> or <c>#</c> in it stays part of the
    /// value. Refuses a value a URL reads as a step (<c>.</c>, <c>..</c>) or that is empty.
    /// </summary>
    public static string Segment(string value)
        => string.IsNullOrEmpty(value) || value is "." or ".."
            ? throw new ArgumentException($"'{value}' is not an identifier.", nameof(value))
            : Uri.EscapeDataString(value);
}

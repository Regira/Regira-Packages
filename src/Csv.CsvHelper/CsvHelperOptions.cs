using Regira.Office.Csv.Models;

namespace Regira.Office.Csv.CsvHelper;

public class CsvHelperOptions : CsvOptions
{
    public bool IgnoreBadData = false;
    public bool PreserveWhitespace = false;
    /// <summary>
    /// Writes a text cell that starts with <c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>, a tab or a carriage return with a
    /// leading <c>'</c>, so a spreadsheet opening the file shows it as text instead of running it as a formula. A cell
    /// that reads as a number in the file's culture (<c>-5</c>, <c>+3</c>, <c>-1234.5</c>) is written as it is.
    /// On by default; the <c>'</c> stays in the text when the file is read back.
    /// </summary>
    public bool EscapeFormulas = true;
}

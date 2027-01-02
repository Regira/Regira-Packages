using Regira.IO.Extensions;
using Regira.Office.Models;
using Regira.Office.PDF.Abstractions;
using Regira.Office.PDF.Printer;
using Spire.Pdf;
using Spire.Pdf.Print;
using System.Drawing.Printing;

namespace Regira.Office.PDF.Spire;

public class PdfPrinter : IPdfPrinter
{
    public string DefaultPrinter => new PrinterSettings().PrinterName;

    public Task<IList<string>> List(CancellationToken token = default)
    {
        var items = PrinterSettings.InstalledPrinters.ToList();
        return Task.FromResult<IList<string>>(items);
    }
    public Task Print(PdfPrinterInput input, CancellationToken token = default)
    {
        var printerName = input.PrinterName;

        using var pdfStream = input.PdfFile.GetStream()!;
        using var doc = new PdfDocument(pdfStream);
        if (!string.IsNullOrWhiteSpace(printerName))
        {
            doc.PrintSettings.PrinterName = printerName;
        }
        Configure(doc.PrintSettings, input);
        doc.Print();

        return Task.CompletedTask;
    }

    /// <summary>
    /// Applies the paper size and orientation of <paramref name="input"/>. The paper sizes come from the printer that
    /// <paramref name="settings"/> names, so its name is set first.
    /// </summary>
    internal static void Configure(PdfPrintSettings settings, PdfPrinterInput input)
    {
        // With auto-rotation on, Spire turns the paper to fit each page and ignores Landscape.
        var landscape = input.PageOrientation == PageOrientation.Landscape;
        settings.SelectSinglePageLayout(PdfSinglePageScalingMode.FitSize, !landscape);
        settings.Landscape = landscape;

        var printer = new PrinterSettings { PrinterName = settings.PrinterName };
        var paperSize = SelectPaperSize(printer.PaperSizes.Cast<PaperSize>(), input.PageSize);
        if (paperSize != null)
        {
            settings.PaperSize = paperSize;
        }
    }

    /// <summary>
    /// The printer's paper of the requested size, or <c>null</c> when it has none. Windows has no
    /// <see cref="PaperKind"/> for some sizes (A0, A1, A7 and smaller), so those are found by their measurements.
    /// </summary>
    internal static PaperSize? SelectPaperSize(IEnumerable<PaperSize> paperSizes, PageSize size)
    {
        // hundredths of an inch, as PaperSize measures; drivers round differently
        const float tolerance = 3;
        var requested = PageSizes.Inches[size];
        var matches = paperSizes
            .Where(p => Math.Abs(p.Width - requested.Width * 100) <= tolerance && Math.Abs(p.Height - requested.Height * 100) <= tolerance)
            .ToList();

        // several papers can share the measurements, such as A4 and A4 Small
        return matches.FirstOrDefault(p => p.Kind.ToString() == size.ToString()) ?? matches.FirstOrDefault();
    }
}

using System.Drawing;
using System.Drawing.Printing;
using System.Runtime.Versioning;
using Regira.Office.Models;
using Regira.Office.PDF.Printer;
using Regira.Office.PDF.Spire;
using Spire.Pdf;

namespace Office.PDF.Testing;

/// <summary>
/// The paper <see cref="PdfPrinter"/> prints on. Nothing reaches a printer: the pages go to a
/// <see cref="PreviewPrintController"/>, and the printer only supplies its paper sizes.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
public class SpirePrinterTests
{
    private const string PrinterName = "Microsoft Print to PDF";

    private static readonly PaperSize[] Papers =
    [
        new("Letter", 850, 1100) { RawKind = (int)PaperKind.Letter },
        new("A4 Small", 827, 1169) { RawKind = (int)PaperKind.A4Small },
        new("A4 Rotated", 1169, 827) { RawKind = (int)PaperKind.A4Rotated },
        new("A4", 827, 1169) { RawKind = (int)PaperKind.A4 },
        new("A5", 583, 827) { RawKind = (int)PaperKind.A5 },
        new("ISOA1", 2339, 3311)
    ];

    [TestCase(PageSize.A4, "A4")]
    [TestCase(PageSize.A5, "A5")]
    [TestCase(PageSize.A1, "ISOA1")]
    [TestCase(PageSize.A3, null)]
    public void Selects_The_Paper_Of_The_Requested_Size(PageSize size, string? expected)
    {
        var paper = PdfPrinter.SelectPaperSize(Papers, size);

        Assert.That(paper?.PaperName, Is.EqualTo(expected));
    }

    // a portrait page, then a landscape one
    [TestCase(PageSize.A4, PageOrientation.Portrait, "827x1169", "1169x827")]
    [TestCase(PageSize.A5, PageOrientation.Portrait, "583x827", "827x583")]
    [TestCase(PageSize.A3, PageOrientation.Portrait, "1169x1654", "1654x1169")]
    [TestCase(PageSize.A5, PageOrientation.Landscape, "827x583", "827x583")]
    public void Prints_On_The_Requested_Paper(PageSize size, PageOrientation orientation, string first, string second)
    {
        if (!PrinterSettings.InstalledPrinters.Cast<string>().Contains(PrinterName))
        {
            Assert.Ignore($"Needs the printer '{PrinterName}'");
        }
        using var pdf = CreatePdf();
        using var doc = new PdfDocument(pdf);
        doc.PrintSettings.PrinterName = PrinterName;
        doc.PrintSettings.PrintController = new PreviewPrintController();
        var pages = new List<string>();
        doc.PrintSettings.PrintPage += (_, e) => pages.Add($"{e.PageBounds.Width}x{e.PageBounds.Height}");

        PdfPrinter.Configure(doc.PrintSettings, new PdfPrinterInput { PageSize = size, PageOrientation = orientation });
        doc.Print();

        Assert.That(pages, Is.EqualTo(new[] { first, second }));
    }

    private static MemoryStream CreatePdf()
    {
        using var doc = new PdfDocument();
        doc.Pages.Add(PdfPageSize.A4);
        var landscape = doc.Sections.Add();
        landscape.PageSettings.Size = PdfPageSize.A4;
        landscape.PageSettings.Orientation = PdfPageOrientation.Landscape;
        landscape.Pages.Add();

        var stream = new MemoryStream();
        doc.SaveToStream(stream);
        stream.Position = 0;
        return stream;
    }
}

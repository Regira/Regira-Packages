using System.Runtime.Versioning;
using Office.PDF.Testing.Abstractions;
using Regira.Drawing.SkiaSharp.Services;
using Regira.IO.Extensions;
using Regira.Media.Drawing.Dimensions;
using Regira.Office.PDF.Models;

namespace Office.PDF.Testing;

/// <summary>
/// PdfPig renders through PDFtoImage and DocNET through Docnet.Core: both call the one copy of PDFium a process loads,
/// which is not thread-safe. Without a lock shared by both, this ends the test host with an access violation.
/// </summary>
[TestFixture]
[NonParallelizable]
[SupportedOSPlatform("windows")]
public class PdfiumConcurrencyTests
{
    [Test]
    public async Task PdfPig_And_DocNET_Render_At_Once()
    {
        var pdf = await File.ReadAllBytesAsync(Path.Combine(PdfAssetsTestsBase.InputDirectory, "sample.pdf"));
        var images = new ImageService();
        var pig = new Regira.Office.PDF.PdfPig.PdfService(images);
        var docnet = new Regira.Office.PDF.DocNET.PdfManager(images);

        var workers = Enumerable.Range(0, 8).Select(worker => Task.Run(async () =>
        {
            var rendered = 0;
            for (var round = 0; round < 12; round++)
            {
                var options = new PdfToImagesOptions { Size = round % 2 == 0 ? new ImageSize(480, 600) : new ImageSize(600, 480) };
                var pages = worker % 2 == 0
                    ? await pig.ToImages(pdf.ToMemoryFile(), options)
                    : await docnet.ToImages(pdf.ToMemoryFile(), options);
                // text extraction goes through PDFium too, with DocNET
                if (worker % 4 == 1)
                {
                    await docnet.GetPageCount(pdf.ToMemoryFile());
                }
                rendered += pages.Count;
                foreach (var page in pages)
                {
                    page.Dispose();
                }
            }
            return rendered;
        })).ToArray();

        var counts = await Task.WhenAll(workers);

        Assert.That(counts, Is.All.EqualTo(24));
    }
}

using System.IO.Compression;
using System.Runtime.Versioning;
using Office.PDF.Testing.Abstractions;
using Regira.IO.Compression;
using Regira.IO.Extensions;
using Regira.Media.Drawing.Utilities;
using Regira.Office.Models;
using Regira.Office.PDF.Abstractions;
using Regira.Office.PDF.Models;

namespace Office.PDF.Testing;

/// <summary>
/// Rendering a page sizes a bitmap from the requested size: held to <see cref="ImageLimits.MaxPixels"/> before a
/// page is rendered. An Office package is an archive, held to <see cref="ArchiveLimits"/> before MiniPdf reads it.
/// </summary>
[TestFixture]
[NonParallelizable]
[SupportedOSPlatform("windows")]
public class PdfImageLimitTests() : PdfAssetsTestsBase("Limits")
{
    public static IEnumerable<TestCaseData> Renderers()
    {
        yield return new TestCaseData(new Regira.Office.PDF.DocNET.PdfManager(new Regira.Drawing.SkiaSharp.Services.ImageService())).SetArgDisplayNames("DocNET");
        yield return new TestCaseData(new Regira.Office.PDF.PdfPig.PdfService(new Regira.Drawing.SkiaSharp.Services.ImageService())).SetArgDisplayNames("PdfPig");
        yield return new TestCaseData(new Regira.Office.PDF.Spire.PdfManager()).SetArgDisplayNames("Spire");
    }

    [TestCaseSource(nameof(Renderers))]
    public async Task ToImages_Refuses_A_Size_Past_The_Limit_Before_Rendering(IPdfToImageService service)
    {
        var saved = ImageLimits.MaxPixels;
        ImageLimits.MaxPixels = 1_000_000;
        try
        {
            var pdf = ReadAsset("lorem-24-pages.pdf");
            var ex = await Assert.ThrowsAsync<ArgumentException>(() => service.ToImages(pdf, new PdfToImagesOptions { Size = new[] { 1001, 1000 } }));
            Assert.That(ex!.Message, Does.Contain("ImageLimits.MaxPixels"));
        }
        finally
        {
            ImageLimits.MaxPixels = saved;
        }
    }

    [Test]
    public async Task MiniPdf_Refuses_A_Package_Past_The_Archive_Limits()
    {
        var docx = File.ReadAllBytes(InputPath("lorem-ipsum.docx"));
        var ms = new MemoryStream();
        ms.Write(docx);
        using (var package = new ZipArchive(ms, ZipArchiveMode.Update, true))
        {
            using var stream = package.CreateEntry("customXml/zeros.bin", CompressionLevel.SmallestSize).Open();
            stream.Write(new byte[8 << 20]);
        }

        var service = new Regira.Office.PDF.MiniPdf.PdfService();
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => service.Create(new DocumentInput { Document = ms.ToArray().ToMemoryFile() }));
        Assert.That(ex!.Message, Does.Contain("ArchiveLimits.MaxCompressionRatio"));

        var raised = new Regira.Office.PDF.MiniPdf.PdfService(new ArchiveLimits { MaxCompressionRatio = 2000 });
        using var pdf = await raised.Create(new DocumentInput { Document = ms.ToArray().ToMemoryFile() });
        Assert.That(pdf.GetBytes(), Is.Not.Empty);
    }
}

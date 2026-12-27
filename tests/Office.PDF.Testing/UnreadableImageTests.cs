using Regira.Drawing.SkiaSharp.Services;
using Regira.Office.PDF.Abstractions;
using Regira.Office.PDF.Models;

namespace Office.PDF.Testing;

/// <summary>A file that is not an image is refused with <see cref="ArgumentException"/> instead of becoming a page.</summary>
public class UnreadableImageTests
{
    private static IEnumerable<TestCaseData> Backends()
    {
        yield return new TestCaseData(new Regira.Office.PDF.DocNET.PdfManager(new ImageService())).SetArgDisplayNames("DocNET");
        yield return new TestCaseData(new Regira.Office.PDF.PdfPig.PdfService(new ImageService())).SetArgDisplayNames("PdfPig");
    }

    [TestCaseSource(nameof(Backends))]
    public async Task ImagesToPdf_Refuses_With_ArgumentException(IImagesToPdfService service)
        => await Assert.ThrowsAsync<ArgumentException>(() => service.ImagesToPdf(new ImagesInput { Images = ["not an image"u8.ToArray()] }));
}

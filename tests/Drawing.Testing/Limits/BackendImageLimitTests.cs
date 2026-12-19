using Regira.Media.Drawing.Dimensions;
using Regira.Media.Drawing.Enums;
using Regira.Media.Drawing.Utilities;

namespace Drawing.Testing.Limits;

public class GdiImageLimitTests() : ImageLimitTestsBase(new Regira.Drawing.GDI.Services.ImageService());

public class SkiaImageLimitTests() : ImageLimitTestsBase(new Regira.Drawing.SkiaSharp.Services.ImageService())
{
    // a size the cap allows and the format does not: JPEG takes at most 65,500 pixels a side
    [TestCase(65_500, true)]
    [TestCase(65_501, false)]
    public async Task Parse_Raw_Pixels_The_Format_Cannot_Hold_Throws_ArgumentException(int width, bool encodes)
    {
        var service = new Regira.Drawing.SkiaSharp.Services.ImageService();
        if (encodes)
        {
            Assert.That(await service.Parse(new byte[width * 4], new ImageSize(width, 1), ImageFormat.Jpeg), Is.Not.Null);
            return;
        }
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => service.Parse(new byte[width * 4], new ImageSize(width, 1), ImageFormat.Jpeg));
        Assert.That(ex!.Message, Does.Contain("cannot be encoded as Jpeg").And.Contain("65,500"));
    }

    [Test]
    public void Encode_Of_A_Format_SkiaSharp_Has_No_Encoder_For_Says_So()
    {
        using var bitmap = new SkiaSharp.SKBitmap(10, 10);
        var ex = Assert.Throws<ArgumentException>(() => Regira.Drawing.SkiaSharp.Utilities.SkiaUtility.Encode(bitmap, SkiaSharp.SKEncodedImageFormat.Gif, 90));
        Assert.That(ex!.Message, Does.Contain("cannot encode Gif, at any size"));
    }
}

[TestFixture]
[NonParallelizable]
public class GdiPrintImageLimitTests
{
    // the image is loaded before a printer is looked up, so no printer is needed to reach the refusal
    [Test]
    public void Print_Refuses_An_Image_Past_The_Limit_Before_Decoding()
    {
        var input = new Regira.Office.Printing.Models.ImagePrintInputModel
        {
            Image = new Regira.Media.Drawing.Models.ImageFile { Bytes = TestImages.BlackPng(20_000, 20_000, truncated: true) },
            PrinterName = "none"
        };
        var ex = Assert.Throws<ArgumentException>(() => new Regira.Printing.GDI.PrintService().Print(input));
        Assert.That(ex!.Message, Does.Contain("ImageLimits.MaxPixels"));
    }
}

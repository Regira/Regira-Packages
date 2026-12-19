using System.Buffers.Binary;
using System.IO.Compression;
using Regira.IO.Extensions;

namespace Office.OCR.Testing;

/// <summary>
/// Leptonica and OpenCV size their buffer from an image's header: the declared size is held to
/// <c>ImageLimits.MaxPixels</c> (256 megapixels by default) before either decodes. The image here declares
/// 20,000 × 20,000 (400 megapixels) and holds four rows.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class OcrImageLimitTests
{
    [Test]
    public async Task Tesseract_Refuses_An_Image_Past_The_Limit_Before_Decoding()
    {
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => new Regira.Office.OCR.Tesseract.OcrManager().Read(Bomb().ToMemoryFile()));
        Assert.That(ex!.Message, Does.Contain("ImageLimits.MaxPixels"));
    }

    [Test]
    public async Task PaddleOCR_Refuses_An_Image_Past_The_Limit_Before_Decoding()
    {
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => new Regira.Office.OCR.PaddleOCR.OcrManager().Read(Bomb().ToMemoryFile()));
        Assert.That(ex!.Message, Does.Contain("ImageLimits.MaxPixels"));
    }

    public static IEnumerable<TestCaseData> Unchecked()
    {
        // a GIF whose logical screen is 1 × 1 and whose one frame declares 30,000 × 30,000: giflib allocates the frame
        byte[] gif = [.. "GIF89a"u8, 1, 0, 1, 0, 0, 0, 0, 0x2C, 0, 0, 0, 0, 0x30, 0x75, 0x30, 0x75, 0, 2, 2, 0x4C, 0x01, 0, 0x3B];
        yield return new TestCaseData(gif, "ImageLimits.MaxPixels").SetArgDisplayNames("gif-frame");
        // a PGM header of 20,000 × 20,000, a few bytes of pixels
        byte[] pnm = [.. System.Text.Encoding.ASCII.GetBytes("P5\n20000 20000\n255\n"), .. new byte[64]];
        yield return new TestCaseData(pnm, "ImageLimits.MaxPixels").SetArgDisplayNames("pnm");
        // a JPEG 2000 signature box: a size the header reader does not read is refused, not passed on
        byte[] jp2 = [0, 0, 0, 0x0C, 0x6A, 0x50, 0x20, 0x20, 0x0D, 0x0A, 0x87, 0x0A, 0, 0, 0, 0];
        yield return new TestCaseData(jp2, "ImageLimits.AllowUnsizedImages").SetArgDisplayNames("jp2");
    }

    [TestCaseSource(nameof(Unchecked))]
    public async Task Tesseract_Refuses_What_The_Header_Check_Used_To_Pass(byte[] image, string named)
    {
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => new Regira.Office.OCR.Tesseract.OcrManager().Read(image.ToMemoryFile()));
        Assert.That(ex!.Message, Does.Contain(named));
    }

    [TestCaseSource(nameof(Unchecked))]
    public async Task PaddleOCR_Refuses_What_The_Header_Check_Used_To_Pass(byte[] image, string named)
    {
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => new Regira.Office.OCR.PaddleOCR.OcrManager().Read(image.ToMemoryFile()));
        Assert.That(ex!.Message, Does.Contain(named));
    }

    private static byte[] Bomb()
    {
        const int size = 20_000;
        var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, size);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), size);
        ihdr[8] = 8;
        Chunk(ms, "IHDR", ihdr);
        var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.SmallestSize, true))
        {
            for (var y = 0; y < 4; y++) z.Write(new byte[size + 1]);
        }
        Chunk(ms, "IDAT", raw.ToArray());
        return ms.ToArray();
    }

    // the CRC is not checked before the size: zeros will do
    private static void Chunk(Stream s, string type, byte[] data)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        s.Write(length);
        s.Write(System.Text.Encoding.ASCII.GetBytes(type));
        s.Write(data);
        s.Write(new byte[4]);
    }
}

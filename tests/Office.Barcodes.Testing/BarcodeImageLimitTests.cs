using System.Buffers.Binary;
using System.IO.Compression;
using Regira.Media.Drawing.Models;
using Regira.Media.Drawing.Utilities;
using Regira.Office.Barcodes.Models;

namespace Office.Barcodes.Testing;

/// <summary>
/// Every barcode library sizes a bitmap from the input: the requested size of a code to create, the header of an image
/// to read. Both are held to <see cref="ImageLimits.MaxPixels"/>, lowered here to one megapixel; the limit is
/// process-wide, so this fixture runs alone.
/// </summary>
[TestFixture]
[NonParallelizable]
public class BarcodeImageLimitTests
{
    private long _saved;

    [SetUp]
    public void LowerTheLimit()
    {
        _saved = ImageLimits.MaxPixels;
        ImageLimits.MaxPixels = 1_000_000;
    }
    [TearDown]
    public void RestoreTheLimit() => ImageLimits.MaxPixels = _saved;

    private static void AssertRefused(Exception? ex)
        => Assert.That(ex, Is.InstanceOf<ArgumentException>().With.Message.Contains("ImageLimits.MaxPixels"));

    [Test]
    public async Task ZXing_Create_Refuses_A_Size_Past_The_Limit()
        => AssertRefused(await Assert.CatchAsync(() => new Regira.Office.Barcodes.ZXing.BarcodeService().Create(new BarcodeInput { Content = "x", Size = new[] { 2000, 1000 } })));

    [Test]
    public async Task QRCoder_Create_Refuses_A_Size_Past_The_Limit()
        => AssertRefused(await Assert.CatchAsync(() => new Regira.Office.Barcodes.QRCoder.QRCodeWriter().Create(new QRCodeInput { Content = "x", Size = 1001 })));

    [Test]
    public async Task UziGranot_Create_Refuses_A_Size_Past_The_Limit()
        => AssertRefused(await Assert.CatchAsync(() => new Regira.Office.Barcodes.UziGranot.QRCodeService().Create(new QRCodeInput { Content = "x", Size = 1001 })));

    [Test]
    public async Task Spire_Create_Refuses_A_Size_Past_The_Limit()
        => AssertRefused(await Assert.CatchAsync(() => new Regira.Office.Barcodes.Spire.BarcodeService().Create(new BarcodeInput { Content = "x", Size = new[] { 2000, 1000 } })));

    [Test]
    public async Task ZXing_Read_Refuses_An_Image_Past_The_Limit()
        => AssertRefused(await Assert.CatchAsync(() => new Regira.Office.Barcodes.ZXing.BarcodeService().Read(Bomb())));

    [Test]
    public async Task UziGranot_Read_Refuses_An_Image_Past_The_Limit()
        => AssertRefused(await Assert.CatchAsync(() => new Regira.Office.Barcodes.UziGranot.QRCodeService().Read(Bomb())));

    [Test]
    public async Task Spire_Read_Refuses_An_Image_Past_The_Limit()
        => AssertRefused(await Assert.CatchAsync(() => new Regira.Office.Barcodes.Spire.BarcodeService().Read(Bomb())));

    [Test]
    public async Task A_Code_Within_The_Limit_Is_Created_And_Read()
    {
        var service = new Regira.Office.Barcodes.ZXing.QRCodeService();
        var code = await service.Create(new QRCodeInput { Content = "within", Size = 1000 });
        Assert.That((await service.Read(code))!.Contents, Does.Contain("within"));
    }

    // a grey-scale PNG whose header declares 20,000 × 20,000 and whose data holds four rows
    private static ImageFile Bomb()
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
        return new ImageFile { Bytes = ms.ToArray() };
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        s.Write(length);
        var typed = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(typed);
        var crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typed));
        s.Write(crc);
    }

    private static uint Crc32(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }
}

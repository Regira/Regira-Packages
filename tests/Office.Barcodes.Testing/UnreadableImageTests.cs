using Regira.Media.Drawing.Models;

namespace Office.Barcodes.Testing;

/// <summary>A file that is not an image is refused with <see cref="ArgumentException"/>, not read as an image without a code.</summary>
public class UnreadableImageTests
{
    private static IEnumerable<TestCaseData> Readers()
    {
        (string Name, Func<ImageFile, Task> Read)[] readers =
        [
            ("ZXing barcode", f => new Regira.Office.Barcodes.ZXing.BarcodeService().Read(f)),
            ("ZXing QR code", f => new Regira.Office.Barcodes.ZXing.QRCodeService().Read(f)),
            ("UziGranot QR code", f => new Regira.Office.Barcodes.UziGranot.QRCodeService().Read(f)),
            ("Spire barcode", f => new Regira.Office.Barcodes.Spire.BarcodeService().Read(f))
        ];
        foreach (var (name, read) in readers)
        {
            yield return new TestCaseData(read, "not an image"u8.ToArray()).SetArgDisplayNames(name, "text");
            yield return new TestCaseData(read, Array.Empty<byte>()).SetArgDisplayNames(name, "empty");
        }
    }

    [TestCaseSource(nameof(Readers))]
    public async Task Read_Refuses_With_ArgumentException(Func<ImageFile, Task> read, byte[] content)
        => await Assert.ThrowsAsync<ArgumentException>(() => read(new ImageFile { Bytes = content }));

    // a caller may try one reader after another on the same file
    [Test]
    public async Task ZXing_Read_Leaves_The_Stream_Open()
    {
        var service = new Regira.Office.Barcodes.ZXing.QRCodeService();
        var code = await service.Create(new Regira.Office.Barcodes.Models.QRCodeInput { Content = "twice", Size = 200 });
        using var stream = new MemoryStream(code.Bytes!);
        var file = new ImageFile { Stream = stream };

        for (var i = 0; i < 2; i++)
        {
            Assert.That((await service.Read(file))!.Contents, Does.Contain("twice"));
        }
    }
}

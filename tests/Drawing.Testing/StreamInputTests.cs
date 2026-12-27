using Drawing.Testing.Limits;
using Regira.Media.Drawing.Dimensions;
using Regira.Media.Drawing.Enums;
using Regira.Media.Drawing.Models;
using Regira.Media.Drawing.Services.Abstractions;

namespace Drawing.Testing;

/// <summary>
/// A stream handed to an operation stays the caller's: it is left open, and every later read gives the same image.
/// </summary>
[TestFixtureSource(nameof(Backends))]
public class StreamInputTests(IImageService service)
{
    private static readonly IImageService[] Backends =
    [
        new Regira.Drawing.SkiaSharp.Services.ImageService(),
        new Regira.Drawing.GDI.Services.ImageService()
    ];

    private static readonly byte[] Png = TestImages.BlackPng(40, 20);

    /// <summary>A stream that can only be read forward, such as an unbuffered request body or a network response.</summary>
    private sealed class ForwardOnlyStream(byte[] content) : MemoryStream(content)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();
    }

    private static IEnumerable<TestCaseData> Operations()
    {
        (string Name, Func<IImageService, ImageFile, Task> Run)[] operations =
        [
            ("Parse", async (s, f) => Assert.That(await s.Parse(f), Is.Not.Null)),
            ("GetFormat", async (s, f) => Assert.That(await s.GetFormat(f), Is.EqualTo(ImageFormat.Png))),
            ("ChangeFormat", (s, f) => s.ChangeFormat(f, ImageFormat.Jpeg)),
            ("GetDimensions", async (s, f) => Assert.That(await s.GetDimensions(f), Is.EqualTo(new ImageSize(40, 20)))),
            ("Resize", (s, f) => s.Resize(f, new ImageSize(10, 10))),
            ("ResizeFixed", (s, f) => s.ResizeFixed(f, new ImageSize(10, 10))),
            ("CropRectangle", (s, f) => s.CropRectangle(f, new ImageEdgeOffset(1, 1, 1, 1))),
            ("Rotate", (s, f) => s.Rotate(f, 90)),
            ("FlipHorizontal", (s, f) => s.FlipHorizontal(f)),
            ("FlipVertical", (s, f) => s.FlipVertical(f)),
            ("GetPixelColor", (s, f) => s.GetPixelColor(f, 0, 0)),
            ("MakeTransparent", (s, f) => s.MakeTransparent(f)),
            ("MakeOpaque", (s, f) => s.MakeOpaque(f)),
            ("Draw", (s, f) => s.Draw([new ImageLayer { Source = f, Options = new ImageLayerOptions { Size = new ImageSize(10, 10) } }]))
        ];
        return operations.Select(o => new TestCaseData(o.Run).SetArgDisplayNames(o.Name));
    }

    [TestCaseSource(nameof(Operations))]
    public async Task Operation_Can_Be_Repeated_On_The_Same_Stream(Func<IImageService, ImageFile, Task> run)
    {
        if (service is Regira.Drawing.GDI.Services.ImageService && TestContext.CurrentContext.Test.Name.Contains("Flip"))
        {
            Assert.Ignore("GDI+ drops the raw format of an image it flips in place, so the flipped image has no encoder, whatever the input.");
        }

        using var stream = new MemoryStream(Png);
        var file = new ImageFile { Stream = stream };

        await run(service, file);
        await run(service, file);

        Assert.That(stream.CanRead, Is.True);
        Assert.That(stream.ToArray(), Is.EqualTo(Png));
    }

    [Test]
    public async Task Parsed_Stream_Can_Be_Resized()
    {
        using var stream = new MemoryStream(Png);
        var image = await service.Parse(stream);
        var resized = await service.Resize(image!, new ImageSize(10, 10));

        Assert.That(resized.Size, Is.EqualTo(new ImageSize(10, 5)));
        Assert.That(stream.CanRead, Is.True);
    }

    [Test]
    public async Task Parsed_Forward_Only_Stream_Can_Be_Resized()
    {
        using var stream = new ForwardOnlyStream(Png);
        var image = await service.Parse(stream);
        var resized = await service.Resize(image!, new ImageSize(10, 10));

        Assert.That(resized.Size, Is.EqualTo(new ImageSize(10, 5)));
        Assert.That(stream.CanRead, Is.True);
    }

    [Test]
    public async Task Refused_Image_Leaves_The_Stream_Open()
    {
        using var stream = new MemoryStream(TestImages.BlackPng(20_000, 20_000, truncated: true));

        for (var i = 0; i < 2; i++)
        {
            var ex = await Assert.ThrowsAsync<ArgumentException>(() => service.Parse(stream));
            Assert.That(ex!.Message, Does.Contain("ImageLimits.MaxPixels"));
            stream.Position = 0;
        }
    }
}

/// <summary>Where the SkiaSharp backend leaves a stream it has read.</summary>
public class SkiaStreamPositionTests
{
    private static readonly byte[] Png = TestImages.BlackPng(40, 20);

    [TestCase(0)]
    [TestCase(7)]
    public void Reads_From_The_Position_And_Returns_To_It(int offset)
    {
        using var stream = new MemoryStream([.. new byte[offset], .. Png]);
        stream.Position = offset;

        for (var i = 0; i < 2; i++)
        {
            Assert.That(Regira.Drawing.SkiaSharp.Utilities.ConversionUtility.GetFormat(stream), Is.EqualTo(SkiaSharp.SKEncodedImageFormat.Png));
            Assert.That(stream.Position, Is.EqualTo(offset));
            using var bitmap = Regira.Drawing.SkiaSharp.Utilities.SkiaUtility.Decode(stream);
            Assert.That(bitmap?.Width, Is.EqualTo(40));
            Assert.That(stream.Position, Is.EqualTo(offset));
        }
    }

    [Test]
    public void Unreadable_Or_Refused_Content_Returns_To_The_Position_Too()
    {
        using var text = new MemoryStream("not an image"u8.ToArray());
        Assert.That(Regira.Drawing.SkiaSharp.Utilities.SkiaUtility.Decode(text), Is.Null);
        Assert.That(text.Position, Is.Zero);
        text.Position = 4;
        Assert.Throws<ArgumentException>(() => Regira.Drawing.SkiaSharp.Utilities.ConversionUtility.GetFormat(text));
        Assert.That(text.Position, Is.EqualTo(4));

        using var large = new MemoryStream(TestImages.BlackPng(20_000, 20_000, truncated: true));
        Assert.Throws<ArgumentException>(() => Regira.Drawing.SkiaSharp.Utilities.SkiaUtility.Decode(large));
        Assert.That(large.Position, Is.Zero);
    }
}

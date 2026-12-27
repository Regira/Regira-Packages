using Regira.Media.Drawing.Dimensions;
using Regira.Media.Drawing.Enums;
using Regira.Media.Drawing.Models;
using Regira.Media.Drawing.Services.Abstractions;

namespace Drawing.Testing;

/// <summary>
/// A file that is not an image, such as an upload under an image's name, is refused with
/// <see cref="ArgumentException"/> by everything that reads its pixels or its format.
/// </summary>
[TestFixtureSource(nameof(Backends))]
public class UnreadableImageTests(IImageService service)
{
    private static readonly IImageService[] Backends =
    [
        new Regira.Drawing.SkiaSharp.Services.ImageService(),
        new Regira.Drawing.GDI.Services.ImageService()
    ];

    private static readonly byte[] Text = "not an image"u8.ToArray();

    private static IEnumerable<TestCaseData> Operations()
    {
        (string Name, Func<IImageService, ImageFile, Task> Run)[] operations =
        [
            ("GetFormat", (s, f) => s.GetFormat(f)),
            ("ChangeFormat", (s, f) => s.ChangeFormat(f, ImageFormat.Png)),
            ("GetDimensions", (s, f) => s.GetDimensions(f)),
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
        foreach (var (name, run) in operations)
        {
            yield return new TestCaseData(run, Text, false).SetArgDisplayNames(name, "text", "bytes");
            yield return new TestCaseData(run, Text, true).SetArgDisplayNames(name, "text", "stream");
            yield return new TestCaseData(run, Array.Empty<byte>(), false).SetArgDisplayNames(name, "empty", "bytes");
            yield return new TestCaseData(run, Array.Empty<byte>(), true).SetArgDisplayNames(name, "empty", "stream");
            yield return new TestCaseData(run, null, false).SetArgDisplayNames(name, "no content");
        }
    }

    [TestCaseSource(nameof(Operations))]
    public async Task Is_Refused_With_ArgumentException(Func<IImageService, ImageFile, Task> run, byte[]? content, bool asStream)
    {
        var file = asStream ? new ImageFile { Stream = new MemoryStream(content!) } : new ImageFile { Bytes = content };
        await Assert.ThrowsAsync<ArgumentException>(() => run(service, file));
    }
}

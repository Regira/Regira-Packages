using Drawing.Testing.Abstractions;
using Regira.Drawing.SkiaSharp.Services;

namespace Drawing.Testing.Skia;

public class SkiaImageTests() : ImageTestsBase(new ImageService())
{
    // read as premultiplied and drawn onto white, so opaque: 40 + (255 - 128) = 167, and 200 + 127 clips to 255
    protected override byte[][] SemiTransparentReadBack => [[167, 207, 247, 255], [255, 227, 177, 255], [255, 255, 255, 255]];
}

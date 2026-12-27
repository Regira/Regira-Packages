using Regira.Media.Drawing.Dimensions;
using Regira.Media.Drawing.Enums;
using Regira.Media.Drawing.Services.Abstractions;

namespace Drawing.Testing.Abstractions;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public abstract class ImageTestsBase(IImageService imageService)
{
    [TestCase("img-1-480.jpg")]
    [TestCase("img-2-480.jpg")]
    [TestCase("img-3-480.jpg")]
    [TestCase("img-4-480.jpg")]
    public Task To_Png(string filename) => imageService.Test_To_Png(filename);

    [TestCase("img-5.png")]
    [TestCase("img-6.png")]
    public Task To_Jpeg(string filename) => imageService.Test_To_Jpeg(filename);

    [TestCase("img-1-480.jpg")]
    [TestCase("img-2-480.jpg")]
    [TestCase("img-3-480.jpg")]
    [TestCase("img-4-480.jpg")]
    public Task Resize(string filename) => imageService.Test_Resize(filename);

    [TestCase("img-1-480.jpg")]
    [TestCase("img-2-480.jpg")]
    [TestCase("img-3-480.jpg")]
    [TestCase("img-4-480.jpg")]
    public Task ResizeFixed(string filename) => imageService.Test_ResizeFixed(filename);

    [Test]
    public Task RotateImage90Right() => imageService.Test_RotateImage90Right();
    [Test]
    public Task RotateImage90Left() => imageService.Test_RotateImage90Left();
    [Test]
    public Task RotateImage45() => imageService.Test_RotateImage45();

    [TestCase(true)]
    [TestCase(false)]
    public Task Flip_Mirrors_The_Quadrants(bool horizontal) => imageService.Test_Flip_Mirrors_The_Quadrants(horizontal);
    [TestCase(true)]
    [TestCase(false)]
    public Task Flip_Keeps_The_Format(bool horizontal) => imageService.Test_Flip_Keeps_The_Format(horizontal);

    [TestCase("img-1-480.jpg")]
    [TestCase("img-2-480.jpg")]
    [TestCase("img-3-480.jpg")]
    [TestCase("img-4-480.jpg")]
    public Task CropRect(string filename) => imageService.Test_CropRect(filename);
    [Test]
    public Task CropRect_Keeps_The_Pixels_Of_Each_Quadrant() => imageService.Test_CropRect_Keeps_The_Pixels_Of_Each_Quadrant();

    [TestCase("img-1-480.jpg")]
    [TestCase("img-2-480.jpg")]
    [TestCase("img-3-480.jpg")]
    [TestCase("img-4-480.jpg")]
    [TestCase("img-5.png")]
    [TestCase("img-6.png")]
    [TestCase("thumbs-up.jpg")]
    public Task MakeTransparent(string filename) => imageService.Test_MakeTransparent(filename);
    [Test]
    public virtual Task MakeTransparent_Clears_The_Key_Colour_Only() => imageService.Test_MakeTransparent_Clears_The_Key_Colour_Only();

    [TestCase("img-1-480.jpg")]
    [TestCase("img-2-480.jpg")]
    [TestCase("img-3-480.jpg")]
    [TestCase("img-4-480.jpg")]
    [TestCase("img-5.png")]
    [TestCase("img-6.png")]
    [TestCase("thumbs-up.jpg")]
    public Task Test_MakeOpaque(string filename) => imageService.Test_MakeOpaque(filename);
    [Test]
    public virtual Task MakeOpaque_Leaves_No_Alpha() => imageService.Test_MakeOpaque_Leaves_No_Alpha();

    // raw pixels: 4 bytes per pixel in B, G, R, A order, rows top to bottom with no padding, width × height × 4 bytes
    private static readonly byte[][] RawPixels =
    [
        [10, 20, 30, 255], [200, 100, 50, 255], [0, 0, 255, 255],
        [255, 0, 0, 255], [0, 255, 0, 255], [1, 2, 3, 255]
    ];
    private static byte[] Raw(int pixels = 6) => RawPixels.Take(pixels).SelectMany(p => p).ToArray();

    [Test]
    public async Task Parse_Raw_Pixels_Gives_The_Image_They_Describe()
    {
        using var image = (await imageService.Parse(Raw(), new ImageSize(3, 2), ImageFormat.Png))!;
        using var bitmap = ImageReadBack.Decode(image);

        Assert.That((bitmap.Width, bitmap.Height), Is.EqualTo((3, 2)));
        var read = Enumerable.Range(0, 6).Select(i => bitmap.GetPixel(i % 3, i / 3)).Select(c => new byte[] { c.Blue, c.Green, c.Red, c.Alpha }).ToArray();
        Assert.That(read, Is.EqualTo(RawPixels));
    }

    // a length other than width × height × 4 is refused before a byte is read or written, both numbers named
    [TestCase(6 * 4 + 4, TestName = "{m}(One pixel too many)")]
    [TestCase(6 * 4 + 4 * 1024 * 1024, TestName = "{m}(Far too many)")]
    [TestCase(6 * 4 - 1, TestName = "{m}(One byte short)")]
    [TestCase(4, TestName = "{m}(One pixel)")]
    [TestCase(0, TestName = "{m}(Empty)")]
    public async Task Parse_Raw_Pixels_Of_Another_Length_Is_Refused(int length)
    {
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => imageService.Parse(new byte[length], new ImageSize(3, 2), ImageFormat.Png));
        Assert.Multiple(() =>
        {
            Assert.That(ex!.ParamName, Is.EqualTo("rawBytes"));
            Assert.That(ex.Message, Does.Contain("24 bytes").And.Contain(length.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " were given"));
        });
    }

    [TestCase(0, 0)]
    [TestCase(0, 2)]
    [TestCase(3, 0)]
    [TestCase(-1, 2)]
    [TestCase(3, -2)]
    [TestCase(int.MinValue, int.MinValue)]
    public async Task Parse_Raw_Pixels_With_A_Size_That_Is_Not_Positive_Is_Refused(int width, int height)
    {
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => imageService.Parse(Raw(), new ImageSize(width, height), ImageFormat.Png));
        Assert.That(ex!.ParamName, Is.EqualTo("size"));
    }

    // width × height × 4 past an int: computed as a long, refused rather than wrapped around to a small number
    [TestCase(65536, 65536)]
    [TestCase(int.MaxValue, 1)]
    [TestCase(46341, 46341)]
    [TestCase(int.MaxValue, int.MaxValue)]
    public async Task Parse_Raw_Pixels_With_A_Size_Too_Large_For_An_Array_Is_Refused(int width, int height)
    {
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => imageService.Parse(Raw(), new ImageSize(width, height), ImageFormat.Png));
        Assert.Multiple(() =>
        {
            Assert.That(ex!.ParamName, Is.EqualTo("size"));
            Assert.That(ex.Message, Does.Contain("more than an array holds"));
        });
    }

    [Test]
    public async Task Parse_Raw_Pixels_Without_A_Buffer_Is_Refused()
        => await Assert.ThrowsAsync<ArgumentNullException>(() => imageService.Parse(null!, new ImageSize(3, 2), ImageFormat.Png));

    // what this backend makes of semi-transparent BGRA pixels, read back as B, G, R, A: pinned, so a change to how a
    // backend reads alpha shows up as a deliberate edit here
    protected abstract byte[][] SemiTransparentReadBack { get; }

    [Test]
    public async Task Parse_Raw_Pixels_With_Alpha_Gives_This_Backends_Image()
    {
        // a pixel valid as either straight or premultiplied alpha, one whose colour is larger than its alpha (only
        // straight, as Docnet renders anti-aliased coloured text), and a nearly transparent white
        byte[] raw = [40, 80, 120, 128, 200, 100, 50, 128, 255, 255, 255, 1];
        using var image = (await imageService.Parse(raw, new ImageSize(3, 1), ImageFormat.Png))!;
        using var bitmap = ImageReadBack.Decode(image);

        var read = Enumerable.Range(0, 3).Select(i => bitmap.GetPixel(i, 0)).Select(c => new[] { c.Blue, c.Green, c.Red, c.Alpha }).ToArray();
        Assert.That(read, Is.EqualTo(SemiTransparentReadBack));
    }

    [TestCase(1, 1)]
    [TestCase(7, 3)]
    [TestCase(71, 2)]
    public async Task Parse_Raw_Opaque_Pixels_Of_Any_Width_Give_The_Same_Image(int width, int height)
    {
        var pixels = Enumerable.Range(0, width * height).Select(i => new[] { (byte)(i * 7), (byte)(i * 13), (byte)(i * 29), (byte)255 }).ToArray();
        using var image = (await imageService.Parse(pixels.SelectMany(p => p).ToArray(), new ImageSize(width, height), ImageFormat.Png))!;
        using var bitmap = ImageReadBack.Decode(image);

        Assert.That((bitmap.Width, bitmap.Height), Is.EqualTo((width, height)));
        var read = Enumerable.Range(0, width * height).Select(i => bitmap.GetPixel(i % width, i / width)).Select(c => new[] { c.Blue, c.Green, c.Red, c.Alpha }).ToArray();
        Assert.That(read, Is.EqualTo(pixels));
    }
}

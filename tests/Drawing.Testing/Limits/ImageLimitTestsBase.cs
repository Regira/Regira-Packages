using Regira.IO.Extensions;
using Regira.Media.Drawing.Dimensions;
using Regira.Media.Drawing.Enums;
using Regira.Media.Drawing.Models;
using Regira.Media.Drawing.Services.Abstractions;
using Regira.Media.Drawing.Utilities;

namespace Drawing.Testing.Limits;

/// <summary>
/// Every way a backend takes an image's size from its input is held to <see cref="ImageLimits.MaxPixels"/>, lowered
/// here to one megapixel so the images stay small: the limit is process-wide, so these fixtures run alone.
/// </summary>
[TestFixture]
[NonParallelizable]
public abstract class ImageLimitTestsBase(IImageService imageService)
{
    private const long Max = 1_000_000;
    private long _saved;

    [SetUp]
    public void LowerTheLimit()
    {
        _saved = ImageLimits.MaxPixels;
        ImageLimits.MaxPixels = Max;
    }
    [TearDown]
    public void RestoreTheLimit() => ImageLimits.MaxPixels = _saved;

    private static void AssertRefused(ArgumentException? ex)
        => Assert.That(ex!.Message, Does.Contain("ImageLimits.MaxPixels"));

    private async Task<ImageFile> Small()
        => (ImageFile)(await imageService.Parse(TestImages.BlackPng(100, 100)))!;

    [Test]
    public async Task Parse_Takes_An_Image_At_The_Limit()
        => Assert.That((await imageService.Parse(TestImages.BlackPng(1000, 1000)))!.Size, Is.EqualTo(new ImageSize(1000, 1000)));

    [Test]
    public async Task Parse_Refuses_An_Image_Past_The_Limit()
        => AssertRefused(await Assert.ThrowsAsync<ArgumentException>(() => imageService.Parse(TestImages.BlackPng(1001, 1000))));

    // 400 megapixels declared, four rows given: refused by the header's size, before a buffer of that size is made
    [Test]
    public async Task Parse_Refuses_By_The_Header_Before_Decoding()
        => AssertRefused(await Assert.ThrowsAsync<ArgumentException>(() => imageService.Parse(TestImages.BlackPng(20_000, 20_000, truncated: true))));

    [Test]
    public async Task A_Transform_Refuses_An_Input_Past_The_Limit()
    {
        var input = new ImageFile { Bytes = TestImages.BlackPng(1001, 1000) };
        AssertRefused(await Assert.ThrowsAsync<ArgumentException>(() => imageService.FlipHorizontal(input)));
    }

    [Test]
    public async Task Create_Refuses_A_Size_Past_The_Limit()
    {
        AssertRefused(await Assert.ThrowsAsync<ArgumentException>(() => imageService.Create(new ImageSize(1001, 1000))));
        Assert.That((await imageService.Create(new ImageSize(1000, 1000), format: ImageFormat.Png)).GetBytes(), Is.Not.Empty);
    }

    [Test]
    public async Task ResizeFixed_Refuses_A_Size_Past_The_Limit()
        => AssertRefused(await Assert.ThrowsAsync<ArgumentException>(async () => await imageService.ResizeFixed(await Small(), new ImageSize(2000, 2000))));

    // one side given, the other follows the aspect ratio: a 1 × 100 strip scaled to 20,000 wide is 2 million tall
    [Test]
    public async Task Resize_Refuses_A_Size_The_Aspect_Ratio_Makes_Past_The_Limit()
    {
        var strip = (await imageService.Parse(TestImages.BlackPng(100, 1)))!;
        AssertRefused(await Assert.ThrowsAsync<ArgumentException>(() => imageService.Resize(strip, new ImageSize(100_000, 0))));
    }

    [Test]
    public async Task Rotate_Refuses_A_Bounding_Box_Past_The_Limit()
    {
        var square = (await imageService.Parse(TestImages.BlackPng(900, 900)))!;
        AssertRefused(await Assert.ThrowsAsync<ArgumentException>(() => imageService.Rotate(square, 45)));
    }

    [Test]
    public async Task Parse_Raw_Pixels_Refuses_A_Size_Past_The_Limit()
    {
        var ex = await Assert.ThrowsAsync<ArgumentException>(() => imageService.Parse(new byte[1001 * 1000 * 4], new ImageSize(1001, 1000), ImageFormat.Png));
        AssertRefused(ex);
        Assert.That(ex!.ParamName, Is.EqualTo("size"));
    }

    [Test]
    public async Task A_Text_Image_Past_The_Limit_Is_Refused()
        => AssertRefused(await Assert.ThrowsAsync<ArgumentException>(() => imageService.CreateTextImage(new LabelImageOptions { Text = "x", FontSize = 2000, Padding = 400 })));
}

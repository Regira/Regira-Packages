using System.Drawing;
using System.Drawing.Imaging;
using Regira.Media.Drawing.Dimensions;
using Regira.Media.Drawing.Utilities;
using SkiaSharp;

namespace Drawing.Testing.Limits;

/// <summary>The size each format's header declares, read from files GDI+ and SkiaSharp write.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class ImageHeaderUtilityTests
{
    private static byte[] Gdi(ImageFormat format)
    {
        using var bitmap = new Bitmap(37, 23);
        using var ms = new MemoryStream();
        bitmap.Save(ms, format);
        return ms.ToArray();
    }

    private static byte[] Skia(SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(37, 23);
        bitmap.Erase(SKColors.Coral);
        using var data = bitmap.Encode(format, 90);
        return data.ToArray();
    }

    public static IEnumerable<TestCaseData> Files()
    {
        yield return new TestCaseData(Gdi(ImageFormat.Png)).SetArgDisplayNames("png");
        yield return new TestCaseData(Gdi(ImageFormat.Gif)).SetArgDisplayNames("gif");
        yield return new TestCaseData(Gdi(ImageFormat.Bmp)).SetArgDisplayNames("bmp");
        yield return new TestCaseData(Gdi(ImageFormat.Jpeg)).SetArgDisplayNames("jpeg");
        yield return new TestCaseData(Gdi(ImageFormat.Tiff)).SetArgDisplayNames("tiff");
        yield return new TestCaseData(Skia(SKEncodedImageFormat.Webp)).SetArgDisplayNames("webp-lossy");
        yield return new TestCaseData(Skia(SKEncodedImageFormat.Png)).SetArgDisplayNames("png-skia");
        yield return new TestCaseData(Skia(SKEncodedImageFormat.Jpeg)).SetArgDisplayNames("jpeg-skia");
    }

    [TestCaseSource(nameof(Files))]
    public void Reads_The_Declared_Size(byte[] file)
        => Assert.That(ImageHeaderUtility.GetDeclaredSize(file), Is.EqualTo(new ImageSize(37, 23)));

    [Test]
    public void Reads_A_Lossless_WebP()
    {
        using var bitmap = new SKBitmap(37, 23);
        using var pixmap = bitmap.PeekPixels();
        using var data = pixmap.Encode(new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 100));
        Assert.That(ImageHeaderUtility.GetDeclaredSize(data.ToArray()), Is.EqualTo(new ImageSize(37, 23)));
    }

    // a JPEG 2000 codestream: SOC, then SIZ with the reference grid and the image offset
    private static byte[] J2k(uint width, uint height, uint xOffset = 0, uint yOffset = 0)
    {
        var siz = new byte[2 + 2 + 2 + 4 * 8 + 2 + 3];
        siz[0] = 0xFF; siz[1] = 0x51;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(siz.AsSpan(2), (ushort)(siz.Length - 2));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(siz.AsSpan(6), width + xOffset);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(siz.AsSpan(10), height + yOffset);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(siz.AsSpan(14), xOffset);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(siz.AsSpan(18), yOffset);
        return [0xFF, 0x4F, .. siz, 0xFF, 0xD9];
    }

    private static byte[] Box(string type, byte[] content)
    {
        var box = new byte[8 + content.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        System.Text.Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        content.CopyTo(box, 8);
        return box;
    }

    // a JP2 file: signature, file type, the header box with its image header (height first), the codestream
    private static byte[] Jp2(uint headerWidth, uint headerHeight, byte[] codestream)
    {
        var ihdr = new byte[14];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(ihdr, headerHeight);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), headerWidth);
        return [.. Box("jP  ", [0x0D, 0x0A, 0x87, 0x0A]), .. Box("ftyp", "jp2 \0\0\0\0jp2 "u8.ToArray()), .. Box("jp2h", Box("ihdr", ihdr)), .. Box("jp2c", codestream)];
    }

    [Test]
    public void Reads_A_Jpeg2000_Codestream()
    {
        Assert.That(ImageHeaderUtility.GetDeclaredSize(J2k(37, 23)), Is.EqualTo(new ImageSize(37, 23)));
        Assert.That(ImageHeaderUtility.GetDeclaredSize(J2k(37, 23, 100, 50)), Is.EqualTo(new ImageSize(37, 23)));
    }

    [Test]
    public void Reads_A_Jp2_File_At_The_Larger_Of_Its_Image_Header_And_Codestream()
    {
        Assert.That(ImageHeaderUtility.GetDeclaredSize(Jp2(37, 23, J2k(37, 23))), Is.EqualTo(new ImageSize(37, 23)));
        Assert.That(ImageHeaderUtility.GetDeclaredSize(Jp2(37, 23, J2k(3000, 3000))), Is.EqualTo(new ImageSize(3000, 3000)));
        Assert.That(ImageHeaderUtility.GetDeclaredSize(Jp2(3000, 3000, J2k(37, 23))), Is.EqualTo(new ImageSize(3000, 3000)));
    }

    // a 49-byte codestream whose image offset (20, 20) lies past its reference grid (10, 10): no image area
    [Test]
    [NonParallelizable]
    public void A_Codestream_Whose_Offset_Is_Past_Its_Grid_Has_No_Size()
    {
        var codestream = new byte[49];
        J2k(1, 1).AsSpan(0, 45).CopyTo(codestream);
        foreach (var (at, value) in new[] { (8, 10u), (12, 10u), (16, 20u), (20, 20u) })
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(codestream.AsSpan(at), value);
        }

        Assert.Multiple(() =>
        {
            Assert.That(ImageHeaderUtility.GetDeclaredSize(codestream), Is.Null);
            Assert.That(ImageHeaderUtility.GetDeclaredSize(Jp2(0, 0, codestream)), Is.EqualTo(new ImageSize(0, 0)), "in a JP2 file");
            Assert.Throws<ArgumentException>(() => ImageHeaderUtility.EnsureWithinLimit(codestream, "input"));
        });
    }

    // a box cut short after the header box: the size read before it is kept
    [Test]
    public void A_Cut_Short_Box_Keeps_The_Size_Read_Before_It()
    {
        byte[] cutXlBox = [.. Jp2(3000, 3000, J2k(37, 23)), 0, 0, 0, 1, (byte)'j', (byte)'u', (byte)'n', (byte)'k', 0, 0];
        var cutCodestream = Jp2(3000, 3000, J2k(37, 23)[..22]);
        byte[] hugeXlBox = [.. Jp2(3000, 3000, J2k(37, 23)), 0, 0, 0, 1, (byte)'j', (byte)'u', (byte)'n', (byte)'k', 0x7F, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xF0];

        Assert.Multiple(() =>
        {
            Assert.That(ImageHeaderUtility.GetDeclaredSize(cutXlBox), Is.EqualTo(new ImageSize(3000, 3000)), "an XLBox length cut short");
            Assert.That(ImageHeaderUtility.GetDeclaredSize(cutCodestream), Is.EqualTo(new ImageSize(3000, 3000)), "a codestream of 22 bytes");
            Assert.That(ImageHeaderUtility.GetDeclaredSize(hugeXlBox), Is.EqualTo(new ImageSize(3000, 3000)), "an XLBox length near 2^63");
        });
    }

    // components past four count against MaxPixels: a decoder holds each one
    [Test]
    [NonParallelizable]
    public void A_Codestream_With_Many_Components_Counts_Each_Group_Of_Four()
    {
        static byte[] WithComponents(byte[] codestream, ushort components)
        {
            var copy = (byte[])codestream.Clone();
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(copy.AsSpan(40), components);
            return copy;
        }
        var max = ImageLimits.MaxPixels;
        try
        {
            ImageLimits.MaxPixels = 1_000_000;
            Assert.Multiple(() =>
            {
                Assert.DoesNotThrow(() => ImageHeaderUtility.EnsureWithinLimit(WithComponents(J2k(900, 900), 4), "input"), "four components");
                Assert.Throws<ArgumentException>(() => ImageHeaderUtility.EnsureWithinLimit(WithComponents(J2k(100, 100), 16_384), "input"), "16,384 components");
                Assert.Throws<ArgumentException>(() => ImageHeaderUtility.EnsureWithinLimit(Jp2(100, 100, WithComponents(J2k(100, 100), 16_384)), "input"), "in a JP2 file");
            });
        }
        finally
        {
            ImageLimits.MaxPixels = max;
        }
    }

    [TestCase(new byte[0])]
    [TestCase(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 })]
    public void Is_Null_For_Data_That_Is_No_Known_Image(byte[] data)
        => Assert.That(ImageHeaderUtility.GetDeclaredSize(data), Is.Null);

    [Test]
    public void Is_Null_For_A_Header_Cut_Short()
        => Assert.That(ImageHeaderUtility.GetDeclaredSize(Gdi(ImageFormat.Png).AsSpan(0, 20)), Is.Null);

    [Test]
    [NonParallelizable]
    public void EnsureWithinLimit_Refuses_A_Declared_Size_Past_The_Limit()
    {
        var bomb = TestImages.BlackPng(20_000, 20_000, truncated: true);
        Assert.Multiple(() =>
        {
            Assert.That(ImageHeaderUtility.GetDeclaredSize(bomb), Is.EqualTo(new ImageSize(20_000, 20_000)));
            var ex = Assert.Throws<ArgumentException>(() => ImageHeaderUtility.EnsureWithinLimit(bomb, "input"));
            Assert.That(ex!.Message, Does.Contain("ImageLimits.MaxPixels"));
            Assert.DoesNotThrow(() => ImageHeaderUtility.EnsureWithinLimit(Gdi(ImageFormat.Png), "input"));
        });
    }

    // --- sizes past the first header: frames, directories, other frame headers ------------------------------------

    /// <summary>A white GIF of 3000 × 3000 as GDI+ writes it, its logical screen patched to 1 × 1.</summary>
    internal static byte[] GifWithLargerFrame()
    {
        using var bitmap = new Bitmap(3000, 3000);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.White);
        }
        using var ms = new MemoryStream();
        bitmap.Save(ms, ImageFormat.Gif);
        var gif = ms.ToArray();
        BitConverter.TryWriteBytes(gif.AsSpan(6, 2), (ushort)1);
        BitConverter.TryWriteBytes(gif.AsSpan(8, 2), (ushort)1);
        return gif;
    }

    // a GIF of a 100 × 100 screen holding `frames` frames of 100 × 100 each, their data a single empty sub-block
    private static byte[] GifWithFrames(int frames)
    {
        var bytes = new List<byte>();
        bytes.AddRange("GIF89a"u8.ToArray());
        bytes.AddRange([100, 0, 100, 0, 0, 0, 0]);
        for (var i = 0; i < frames; i++)
        {
            bytes.AddRange([0x21, 0xF9, 4, 0, 0, 0, 0, 0]);
            bytes.AddRange([0x2C, 0, 0, 0, 0, 100, 0, 100, 0, 0, 2, 2, 0x4C, 0x01, 0]);
        }
        bytes.Add(0x3B);
        return [.. bytes];
    }

    [Test]
    public void Reads_A_GIF_Frame_Larger_Than_Its_Screen()
        => Assert.That(ImageHeaderUtility.GetDeclaredSize(GifWithLargerFrame()), Is.EqualTo(new ImageSize(3000, 3000)));

    [Test]
    public void Reads_A_PNG_Animation_Frame_Larger_Than_Its_Canvas()
    {
        var png = Gdi(ImageFormat.Png);
        // an fcTL chunk after IHDR: sequence, width, height, offsets, delay, dispose, blend
        var fctl = new List<byte>();
        fctl.AddRange(BigEndian(26));
        fctl.AddRange("fcTL"u8.ToArray());
        fctl.AddRange(BigEndian(0));
        fctl.AddRange(BigEndian(4000));
        fctl.AddRange(BigEndian(5000));
        fctl.AddRange(new byte[14]);
        fctl.AddRange(new byte[4]);
        var apng = png[..33].Concat(fctl).Concat(png[33..]).ToArray();
        Assert.That(ImageHeaderUtility.GetDeclaredSize(apng), Is.EqualTo(new ImageSize(4000, 5000)));

        static byte[] BigEndian(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
    }

    [Test]
    public void Reads_Every_JPEG_Frame_Header_Before_The_Scan_And_Skips_Stray_Bytes()
    {
        var jpeg = Gdi(ImageFormat.Jpeg);
        byte[] sof = [0xFF, 0xC0, 0, 11, 8, 0x0B, 0xB8, 0x0F, 0xA0, 1, 1, 0x11, 0];
        var withSecondFrame = jpeg[..2].Concat(sof).Concat(jpeg[2..]).ToArray();
        var withStrayByte = jpeg[..2].Concat(new byte[] { 0x00 }).Concat(jpeg[2..]).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(ImageHeaderUtility.GetDeclaredSize(withSecondFrame), Is.EqualTo(new ImageSize(4000, 3000)));
            Assert.That(ImageHeaderUtility.GetDeclaredSize(withStrayByte), Is.EqualTo(new ImageSize(37, 23)));
        });
    }

    [Test]
    public void Reads_Every_TIFF_Directory()
    {
        var tiff = new List<byte>("II"u8.ToArray()) { 42, 0, 8, 0, 0, 0 };
        // directory 1 at 8: 37 × 23 (SHORT), then the offset of directory 2 at 8 + 2 + 24 + 4 = 38
        tiff.AddRange([2, 0, 0, 1, 3, 0, 1, 0, 0, 0, 37, 0, 0, 0, 1, 1, 3, 0, 1, 0, 0, 0, 23, 0, 0, 0, 38, 0, 0, 0]);
        // directory 2: 300 × 2000 (LONG), the last
        tiff.AddRange([2, 0, 0, 1, 4, 0, 1, 0, 0, 0, 0x2C, 1, 0, 0, 1, 1, 4, 0, 1, 0, 0, 0, 0xD0, 7, 0, 0, 0, 0, 0, 0]);
        Assert.That(ImageHeaderUtility.GetDeclaredSize(tiff.ToArray()), Is.EqualTo(new ImageSize(300, 2000)));
    }

    [Test]
    public void Reads_A_BigTIFF()
    {
        var tiff = new List<byte>("II"u8.ToArray()) { 43, 0, 8, 0, 0, 0, 16, 0, 0, 0, 0, 0, 0, 0 };
        tiff.AddRange([2, 0, 0, 0, 0, 0, 0, 0]);
        tiff.AddRange([0, 1, 16, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0x50, 0xC3, 0, 0, 0, 0, 0, 0]);
        tiff.AddRange([1, 1, 4, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0x40, 0x9C, 0, 0, 0, 0, 0, 0]);
        tiff.AddRange(new byte[8]);
        Assert.That(ImageHeaderUtility.GetDeclaredSize(tiff.ToArray()), Is.EqualTo(new ImageSize(50_000, 40_000)));
    }

    [TestCase("P5\n# a comment\n3000 2000\n255\n", 3000, 2000)]
    [TestCase("P4 12 7 ", 12, 7)]
    [TestCase("P7\nWIDTH 640\nHEIGHT 480\nDEPTH 3\nMAXVAL 255\nTUPLTYPE RGB\nENDHDR\n", 640, 480)]
    public void Reads_A_PNM(string header, int width, int height)
        => Assert.That(ImageHeaderUtility.GetDeclaredSize(System.Text.Encoding.ASCII.GetBytes(header).Concat(new byte[16]).ToArray()), Is.EqualTo(new ImageSize(width, height)));

    [Test]
    public void Reads_An_Animated_WebP_Frame()
    {
        var webp = new List<byte>();
        webp.AddRange("RIFF"u8.ToArray());
        webp.AddRange([0, 0, 0, 0]);
        webp.AddRange("WEBP"u8.ToArray());
        // VP8X: flags, canvas 10 × 10 (stored minus one)
        webp.AddRange("VP8X"u8.ToArray());
        webp.AddRange([10, 0, 0, 0, 0x12, 0, 0, 0, 9, 0, 0, 9, 0, 0]);
        // ANMF: offset 0,0, frame 3000 × 3000, duration, flags
        webp.AddRange("ANMF"u8.ToArray());
        webp.AddRange([16, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xB7, 0x0B, 0, 0xB7, 0x0B, 0, 0, 0, 0, 0]);
        Assert.That(ImageHeaderUtility.GetDeclaredSize(webp.ToArray()), Is.EqualTo(new ImageSize(3000, 3000)));
    }

    [Test]
    [NonParallelizable]
    public void EnsureWithinLimit_Refuses_By_The_Largest_Frame_And_By_The_Frames_Together()
    {
        var max = ImageLimits.MaxPixels;
        try
        {
            ImageLimits.MaxPixels = 1_000_000;
            Assert.Multiple(() =>
            {
                Assert.Throws<ArgumentException>(() => ImageHeaderUtility.EnsureWithinLimit(GifWithLargerFrame(), "input"));
                Assert.DoesNotThrow(() => ImageHeaderUtility.EnsureWithinLimit(GifWithFrames(90), "input"));
                var ex = Assert.Throws<ArgumentException>(() => ImageHeaderUtility.EnsureWithinLimit(GifWithFrames(101), "input"));
                Assert.That(ex!.Message, Does.Contain("frames"));
            });
        }
        finally
        {
            ImageLimits.MaxPixels = max;
        }
    }

    [Test]
    [NonParallelizable]
    public void EnsureWithinLimit_Refuses_A_File_It_Cannot_Size_Unless_Allowed()
    {
        byte[] jpeg2000 = [0, 0, 0, 0x0C, 0x6A, 0x50, 0x20, 0x20, 0x0D, 0x0A, 0x87, 0x0A, 0, 0, 0, 0];
        try
        {
            var ex = Assert.Throws<ArgumentException>(() => ImageHeaderUtility.EnsureWithinLimit(jpeg2000, "input"));
            Assert.That(ex!.Message, Does.Contain("ImageLimits.AllowUnsizedImages").And.Contain(ImageHeaderUtility.ReadFormats));
            ImageLimits.AllowUnsizedImages = true;
            Assert.DoesNotThrow(() => ImageHeaderUtility.EnsureWithinLimit(jpeg2000, "input"));
        }
        finally
        {
            ImageLimits.AllowUnsizedImages = false;
        }
    }

    [Test]
    [NonParallelizable]
    public void MaxPixels_Takes_A_Positive_Value_Only()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ImageLimits.DefaultMaxPixels, Is.EqualTo(16384L * 16384));
            Assert.Throws<ArgumentOutOfRangeException>(() => ImageLimits.MaxPixels = 0);
            Assert.Throws<ArgumentOutOfRangeException>(() => ImageLimits.MaxPixels = -1);
        });
    }
}

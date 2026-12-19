using System.Globalization;
using Regira.Media.Drawing.Dimensions;

namespace Regira.Media.Drawing.Utilities;

/// <summary>
/// The most pixels one image may have, for the whole process: decoding an image file, creating, resizing, cropping or
/// rotating one, drawing a canvas, a text image or a barcode, parsing raw pixels and rendering a PDF page are refused
/// past it with <see cref="ArgumentException"/>, before the image's memory is taken. A decoded file is checked by the
/// width and height its header declares, before its pixels are decoded.
/// </summary>
public static class ImageLimits
{
    /// <summary>
    /// The default of <see cref="MaxPixels"/>: 268,435,456 pixels (256 megapixels, 16,384 × 16,384), above the
    /// 200-megapixel sensors of current phones, 150-megapixel medium-format cameras and an A3 page scanned at 600 dpi
    /// (70 megapixels). An image this large takes 1 GiB at 4 bytes a pixel, and a transform holds two or three copies.
    /// </summary>
    public const long DefaultMaxPixels = 1L << 28;

    /// <summary>
    /// The most pixels (width × height) one image may have (default <see cref="DefaultMaxPixels"/>). Set it once at
    /// startup: lower it for a host with little memory, raise it for one that handles larger scans or panoramas.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A value that is not positive</exception>
    public static long MaxPixels
    {
        get => Interlocked.Read(ref _maxPixels);
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            Interlocked.Exchange(ref _maxPixels, value);
        }
    }
    private static long _maxPixels = DefaultMaxPixels;

    /// <summary>
    /// Whether an image file whose size <see cref="ImageHeaderUtility"/> cannot read from its header (a format it does
    /// not read, such as JPEG 2000, EMF or ICO, or a header cut short) passes on to the decoder unchecked (default
    /// <c>false</c>: it is refused with <see cref="ArgumentException"/>). It concerns the readers that check a file
    /// with <see cref="ImageHeaderUtility.EnsureWithinLimit"/> because their decoder cannot be asked first: OCR with
    /// Tesseract or PaddleOCR, and barcode reading with Spire. The Skia and GDI+ decoders read the size themselves.
    /// Set it once at startup.
    /// </summary>
    public static bool AllowUnsizedImages
    {
        get => Volatile.Read(ref _allowUnsizedImages);
        set => Volatile.Write(ref _allowUnsizedImages, value);
    }
    private static bool _allowUnsizedImages;

    /// <summary>Whether an image of this width and height stays within <see cref="MaxPixels"/>.</summary>
    public static bool IsWithinLimit(long width, long height)
        // width × height ≤ max, without the product that could overflow; an empty size has no pixels
        => width <= 0 || height <= 0 || height <= MaxPixels / width;

    /// <summary>Refuses an image of this width and height past <see cref="MaxPixels"/>.</summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="paramName">The argument the size comes from, named in the exception.</param>
    /// <exception cref="ArgumentException">More pixels than <see cref="MaxPixels"/>, with both numbers named</exception>
    public static void EnsureWithinLimit(long width, long height, string? paramName = null)
    {
        if (!IsWithinLimit(width, height))
        {
            throw new ArgumentException(
                string.Create(CultureInfo.InvariantCulture,
                    $"An image of {width:N0} × {height:N0} pixels is larger than the {MaxPixels:N0} pixels allowed ({nameof(ImageLimits)}.{nameof(MaxPixels)})."),
                paramName);
        }
    }

    /// <inheritdoc cref="EnsureWithinLimit(long, long, string)"/>
    public static void EnsureWithinLimit(ImageSize size, string? paramName = null) => EnsureWithinLimit(size.Width, size.Height, paramName);
}

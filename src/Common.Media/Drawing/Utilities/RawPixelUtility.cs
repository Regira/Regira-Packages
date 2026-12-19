using System.Globalization;
using Regira.Media.Drawing.Dimensions;

namespace Regira.Media.Drawing.Utilities;

/// <summary>
/// The raw pixels <c>IImageParsingService.Parse(rawBytes, size, …)</c> takes: 4 bytes per pixel in B, G, R, A order,
/// rows from top to bottom with no padding between them, so exactly <c>width × height × 4</c> bytes.
/// </summary>
public static class RawPixelUtility
{
    /// <summary>The bytes of one pixel: B, G, R and A.</summary>
    public const int BytesPerPixel = 4;

    /// <summary>
    /// The bytes <paramref name="size"/> needs, <c>width × height × 4</c>, computed without overflow.
    /// </summary>
    /// <exception cref="ArgumentException">A width or height that is not positive, or more bytes than an array holds</exception>
    public static int RequiredLength(ImageSize size)
    {
        if (size.Width <= 0 || size.Height <= 0)
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"Raw pixels need a positive width and height; the size is {size.Width} × {size.Height}."), nameof(size));
        }
        // the pixel count fits a long for any two ints; times 4 it may not, so it is compared before multiplying
        var pixels = (long)size.Width * size.Height;
        if (pixels > Array.MaxLength / BytesPerPixel)
        {
            throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"A {size.Width} × {size.Height} image needs {pixels:N0} × {BytesPerPixel} bytes of raw pixels, more than an array holds."), nameof(size));
        }
        return (int)(pixels * BytesPerPixel);
    }

    /// <summary>
    /// Refuses raw pixels whose length is not what <paramref name="size"/> needs, before anything reads or writes them.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="rawBytes"/> is null</exception>
    /// <exception cref="ArgumentException">
    /// A size that is not positive or too large (see <see cref="RequiredLength"/>), more pixels than
    /// <see cref="ImageLimits.MaxPixels"/>, or a length other than <c>width × height × 4</c>, both numbers named
    /// </exception>
    public static void EnsureLength(byte[] rawBytes, ImageSize size)
    {
        ArgumentNullException.ThrowIfNull(rawBytes);
        var required = RequiredLength(size);
        ImageLimits.EnsureWithinLimit(size, nameof(size));
        if (rawBytes.Length != required)
        {
            throw new ArgumentException(
                string.Create(CultureInfo.InvariantCulture, $"A {size.Width} × {size.Height} image takes {required:N0} bytes of raw pixels (width × height × {BytesPerPixel}, BGRA, rows without padding); {rawBytes.Length:N0} were given."),
                nameof(rawBytes));
        }
    }
}

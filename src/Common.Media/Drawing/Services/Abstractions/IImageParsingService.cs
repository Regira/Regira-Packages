using Regira.IO.Abstractions;
using Regira.Media.Drawing.Dimensions;
using Regira.Media.Drawing.Enums;
using Regira.Media.Drawing.Models.Abstractions;

namespace Regira.Media.Drawing.Services.Abstractions;

/// <summary>
/// Provides methods for parsing images from various sources.
/// </summary>
public interface IImageParsingService
{
    /// <summary>
    /// Parses an image from a stream and returns an <see cref="IImageFile"/> representation.
    /// Returns null if the stream is null or cannot be decoded.
    /// </summary>
    /// <param name="stream">The input stream containing image data.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the operation.</param>
    /// <returns>The parsed image file, or null if parsing fails.</returns>
    Task<IImageFile?> Parse(Stream? stream, CancellationToken cancellationToken = default);
    /// <summary>
    /// Parses an image from a byte array and returns an <see cref="IImageFile"/> representation.
    /// Returns null if the byte array is null or cannot be decoded.
    /// </summary>
    /// <param name="bytes">The input byte array containing image data.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the operation.</param>
    /// <returns>The parsed image file, or null if parsing fails.</returns>
    Task<IImageFile?> Parse(byte[]? bytes, CancellationToken cancellationToken = default);
    /// <summary>
    /// Encodes raw pixels of the given size as an image file in <paramref name="format"/>.
    /// <para>
    /// <paramref name="rawBytes"/> holds 4 bytes per pixel in B, G, R, A order, rows from top to bottom with no padding
    /// between them: exactly <c>width × height × 4</c> bytes (<see cref="Utilities.RawPixelUtility"/>), with straight
    /// (not premultiplied) alpha, as Docnet's <c>GetImage()</c> renders a PDF page.
    /// </para>
    /// <para>
    /// Regira's implementations (GDI, SkiaSharp) check the length before they read a byte: another length, a width or
    /// height that is not positive, or a size whose bytes an array cannot hold throws <see cref="ArgumentException"/>, and
    /// a null buffer <see cref="ArgumentNullException"/>. An implementation of this interface calls
    /// <see cref="Utilities.RawPixelUtility.EnsureLength"/> before it copies the bytes anywhere.
    /// </para>
    /// <para>
    /// The two backends agree on opaque pixels only. GDI reads the alpha as straight and keeps it in a format that has
    /// one. SkiaSharp reads it as premultiplied and draws the pixels onto white, so its image is opaque and a
    /// semi-transparent pixel comes out lighter than it is, its colour clipped where it is larger than its alpha.
    /// </para>
    /// </summary>
    /// <param name="rawBytes">The raw pixels: BGRA, 4 bytes each, rows without padding.</param>
    /// <param name="size">The width and height in pixels, both positive.</param>
    /// <param name="format">The image format (optional, defaults to JPEG).</param>
    /// <param name="cancellationToken">A token that can be used to cancel the operation.</param>
    /// <returns>The encoded image file, or null if it cannot be built (SkiaSharp, when it makes no bitmap of the pixels).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rawBytes"/> is null</exception>
    /// <exception cref="ArgumentException">The length is not <c>width × height × 4</c>, or the size is not positive or too large</exception>
    Task<IImageFile?> Parse(byte[] rawBytes, ImageSize size, ImageFormat? format = null, CancellationToken cancellationToken = default);
    /// <summary>
    /// Parses an image from an <see cref="IMemoryFile"/> by using its stream or byte content.
    /// </summary>
    /// <param name="file">The memory file containing image data.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the operation.</param>
    /// <returns>The parsed image file, or null if parsing fails.</returns>
    Task<IImageFile?> Parse(IMemoryFile file, CancellationToken cancellationToken = default);
}

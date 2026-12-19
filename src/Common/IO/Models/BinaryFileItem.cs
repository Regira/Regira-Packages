using Regira.IO.Abstractions;
using System.Text.Json.Serialization;

namespace Regira.IO.Models;

/// <summary>
/// Represents a binary file item that provides support for both byte and stream representations,
/// along with additional metadata such as identifier, file name, prefix, content type, and path.
/// </summary>
public class BinaryFileItem : IBinaryFile
{
    /// <summary>
    /// Unique identifier within a given scope (e.g. base folder)
    /// </summary>
    public string? Identifier { get; set; }
    /// <summary>
    /// Filename without folder info
    /// </summary>
    public string? FileName { get; set; }
    /// <summary>
    /// Relative folders (base folder excluded)
    /// </summary>
    public string? Prefix { get; set; }
    public string? ContentType { get; set; }
    public long Length { get; set; }

    public Stream? Stream { get; set; }
    public byte[]? Bytes { get; set; }
    /// <summary>
    /// A file on this machine that holds the contents. Left out of JSON (System.Text.Json) both ways: a JSON request body
    /// cannot point a <see cref="BinaryFileItem"/> at a file on the server, and a JSON response does not show where a file
    /// is kept. Form and query binding, Newtonsoft.Json and <c>XmlSerializer</c> still fill it: bind a DTO of your own
    /// from those.
    /// </summary>
    [JsonIgnore]
    public string? Path { get; set; }

    public BinaryFileItem()
    {
    }
    public BinaryFileItem(string path)
    {
        Path = path;
        FileName = System.IO.Path.GetFileName(path);
    }


    public static implicit operator BinaryFileItem(Stream? stream)
        => new() { Stream = stream, Length = stream?.Length ?? 0 };
    public static implicit operator BinaryFileItem(byte[]? bytes)
        => new() { Bytes = bytes, Length = bytes?.Length ?? 0 };

    public void Dispose()
        => Stream?.Dispose();
}
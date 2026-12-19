namespace Regira.IO.Abstractions;

/// <summary>
/// Represents a storage file abstraction that extends the capabilities of a named file.
/// </summary>
public interface IStorageFile : INamedFile
{
    /// <summary>
    /// The folder structure, except the root folder
    /// </summary>
    string? Prefix { get; set; }
    /// <summary>
    /// Identifier in a specific context. Prefix + Filename
    /// </summary>
    string? Identifier { get; set; }

    /// <summary>
    /// The full path/Uri for this file. Left out of System.Text.Json both ways, as on <c>BinaryFileItem</c>, so a value
    /// typed as this interface (or <c>IBinaryFile</c>, <c>ITextFile</c>) does not show where a file is kept either.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    string? Path { get; set; }
}
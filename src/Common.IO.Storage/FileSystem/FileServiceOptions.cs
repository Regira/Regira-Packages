namespace Regira.IO.Storage.FileSystem;

public class FileSystemOptions
{
    /// <summary>
    /// The folder identifiers resolve against. While <see cref="Contained"/> is <c>true</c> (the default), a service
    /// with an empty root throws <see cref="InvalidOperationException"/> on its first use.
    /// </summary>
    public string RootFolder { get; set; } = string.Empty;
    /// <summary>
    /// Gets or sets a value indicating whether the item is contained within its root context.
    /// </summary>
    public bool Contained { get; set; } = true;
}

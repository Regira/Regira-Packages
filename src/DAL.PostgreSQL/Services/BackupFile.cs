using System.Runtime.Versioning;

namespace Regira.DAL.PostgreSQL.Services;

/// <summary>
/// The file a backup is written to before it replaces its target, so a backup that fails leaves an earlier one as it
/// was, and the finished backup is readable by no more accounts than the file it replaces.
/// </summary>
internal static class BackupFile
{
    /// <summary>
    /// Creates an empty file beside <paramref name="targetPath"/>, under a name no other process can predict, for the
    /// dump to be written into: exclusively, so a file or link already at that path is never written through or
    /// removed, and readable and writable by its owner alone on Linux and macOS. On Windows it takes the folder's
    /// inherited ACL.
    /// </summary>
    /// <exception cref="IOException">A file or link is already at that path</exception>
    public static string CreatePartial(string targetPath, Guid? id = null)
    {
        var full = Path.GetFullPath(targetPath);
        var partialPath = Path.Combine(Path.GetDirectoryName(full)!, $".{Path.GetFileName(full)}.{id ?? Guid.NewGuid():N}.partial");
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        using (new FileStream(partialPath, options))
        {
        }
        return partialPath;
    }

    /// <summary>
    /// Replaces <paramref name="targetPath"/> with the finished <paramref name="partialPath"/>. An existing target
    /// passes its permissions on: its mode on Linux and macOS, and on Windows its ACL and attributes, which the system's
    /// file replacement keeps. A target that is a symbolic link is replaced by the file itself.
    /// </summary>
    public static void Commit(string partialPath, string targetPath)
    {
        var target = new FileInfo(targetPath);
        var replacesFile = target.Exists && target.LinkTarget == null;
        if (replacesFile && OperatingSystem.IsWindows())
        {
            File.Replace(partialPath, targetPath, destinationBackupFileName: null);
            return;
        }
        if (replacesFile)
        {
            CopyMode(targetPath, partialPath);
        }
        File.Move(partialPath, targetPath, overwrite: true);
    }

    [UnsupportedOSPlatform("windows")]
    private static void CopyMode(string from, string to) => File.SetUnixFileMode(to, File.GetUnixFileMode(from));
}

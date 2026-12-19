using Regira.IO.Abstractions;
using Regira.IO.Extensions;
using Regira.System.Abstractions;

namespace Regira.System;

public static class ProcessHelperExtensions
{
    /// <summary>
    /// Opens an existing file with the application the operating system associates with its type, through the shell
    /// (<c>UseShellExecute</c>) on its full path; no command line is built. Never pass it a path that came from a
    /// request: whatever the path names, the OS opens, executables and scripts included.
    /// </summary>
    /// <exception cref="FileNotFoundException"><paramref name="path"/> is no existing file</exception>
    public static void OpenFileByOS(this IProcessHelper processHelper, string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("OpenFileByOS opens an existing file only.", fullPath);
        }
        using var _ = global::System.Diagnostics.Process.Start(new global::System.Diagnostics.ProcessStartInfo(fullPath) { UseShellExecute = true });
    }

    public static void OpenFileByOS(this IProcessHelper processHelper, IBinaryFile file)
    {
        var existedOnDisk = file.HasPath();
        var path = file.GetPath();
        OpenFileByOS(processHelper, path);
        if (!existedOnDisk && File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
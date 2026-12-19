using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging;

namespace Regira.System.Hosting.WindowsService;

public static class WindowsServiceHostExtensions
{
    /// <summary>
    /// Writes an install and an uninstall script (<see cref="WindowsServiceOptions.InstallFilename"/>,
    /// <see cref="WindowsServiceOptions.UninstallFilename"/>) next to the entry assembly, which register the program as a
    /// Windows service through <c>sc.exe</c> and remove it again. The service's image path is stored quoted, so a folder
    /// with a space in its name cannot be read as a shorter path; it runs as
    /// <see cref="WindowsServiceOptions.ServiceAccount"/>, LocalSystem when that is not set.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Nothing is written while the process runs as a Windows service, nor while the install script exists, unless it is
    /// the one an earlier version wrote for this service, unchanged: that one is replaced, with its uninstall script.
    /// </para>
    /// <para>
    /// Writing never stops the host: a value a script cannot carry, a folder the process may not write, or a script that
    /// is a link is logged as a warning, and nothing is written.
    /// </para>
    /// </remarks>
    public static IHost AddWindowsServiceInstaller(this IHost host, WindowsServiceOptions? options = null)
    {
        if (WindowsServiceHelpers.IsWindowsService())
        {
            return host;
        }

        var logger = host.Services.GetService<ILoggerFactory>()?.CreateLogger(typeof(WindowsServiceHostExtensions).FullName!);
        var appAssembly = Assembly.GetEntryAssembly()!;
        var dir = Path.GetDirectoryName(appAssembly.Location);
        if (string.IsNullOrEmpty(dir))
        {
            Warn(logger, "The Windows service scripts were not written: the entry assembly has no location (a single-file app).", null);
            return host;
        }
        TryWriteScripts(dir, Path.GetFileNameWithoutExtension(appAssembly.Location), appAssembly.GetName().Name, options ?? new WindowsServiceOptions(), logger);

        return host;
    }

    internal static bool TryWriteScripts(string dir, string executableName, string? assemblyName, WindowsServiceOptions options, ILogger? logger)
    {
        try
        {
            WriteScripts(dir, executableName, assemblyName, options);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            Warn(logger, $"The Windows service scripts were not written to '{dir}': {ex.Message}", ex);
            return false;
        }
    }
    private static void Warn(ILogger? logger, string message, Exception? ex)
    {
        if (logger != null)
        {
            logger.LogWarning(ex, "{Message}", message);
        }
        else
        {
            Trace.TraceWarning(message);
        }
    }

    /// <exception cref="ArgumentException">A value a script line cannot carry.</exception>
    /// <exception cref="IOException">A script is a link, or the folder cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The process may not write the folder or a script.</exception>
    internal static void WriteScripts(string dir, string executableName, string? assemblyName, WindowsServiceOptions options)
    {
        var serviceName = options.ServiceName ?? assemblyName?.Replace(".", "_");
        var installPath = Path.Combine(dir, options.InstallFilename);
        var uninstallPath = Path.Combine(dir, options.UninstallFilename);

        // a script of the user's own stays; one an earlier version generated, unchanged, is replaced
        if (File.Exists(installPath)
            && File.ReadAllText(installPath).ReplaceLineEndings() != LegacyInstallScript(serviceName, executableName).ReplaceLineEndings())
        {
            return;
        }

        // both texts first, so a refused value writes nothing
        var install = InstallScript(serviceName, executableName, options.ServiceAccount);
        var uninstall = UninstallScript(serviceName);
        Write(uninstallPath, uninstall);
        Write(installPath, install);
    }

    // written beside the target and moved into place: a link at the path is replaced, never written through, and two
    // processes starting at once each move a complete file
    private static void Write(string path, string contents)
    {
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, contents);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    private const string Sc = @"""%SystemRoot%\System32\sc.exe""";
    // without SystemRoot, "%SystemRoot%\System32\sc.exe" names \System32\sc.exe on the current drive: nothing runs
    private const string RequireSystemRoot = @"if not defined SystemRoot (echo SystemRoot is not set: run this script from a Windows command prompt. 1>&2& exit /b 1)";

    /// <summary>
    /// The install script. The executable's path is set while delayed expansion is off, inside quotes, so cmd takes the
    /// folder's characters as they are; <c>sc.exe</c> reads it through delayed expansion, which cmd does not parse again,
    /// as <c>binPath= "\"…\""</c>: a quoted path, stored with its quotes. A failed create ends the script with
    /// <c>sc.exe</c>'s exit code.
    /// </summary>
    internal static string InstallScript(string? serviceName, string executableName, string? serviceAccount = null)
    {
        var name = ServiceName(serviceName);
        var executable = ExecutableName(executableName);
        var account = serviceAccount != null ? $@" obj= ""{Account(serviceAccount)}""{PasswordFor(serviceAccount)}" : string.Empty;
        return Script(
            "@echo off",
            RequireSystemRoot,
            "setlocal DisableDelayedExpansion",
            $"set \"BIN=%~dp0{executable}.exe\"",
            "setlocal EnableDelayedExpansion",
            $@"{Sc} create ""{name}"" binPath= ""\""!BIN!\"""" start= auto{account}",
            // cmd reads this line once sc.exe has ended, so %errorlevel% is its exit code
            "if errorlevel 1 (echo The service was not created: see the message above. 1>&2& exit /b %errorlevel%)",
            $@"{Sc} failure ""{name}"" actions= restart/60000/restart/60000/restart/60000 reset= 86400",
            $@"{Sc} start ""{name}"""
        );
    }
    /// <summary>
    /// The uninstall script. It waits with <c>ping.exe</c>, which waits in a session without a console input as well,
    /// where <c>timeout.exe</c> ends at once.
    /// </summary>
    internal static string UninstallScript(string? serviceName)
    {
        var name = ServiceName(serviceName);
        return Script(
            "@echo off",
            RequireSystemRoot,
            $@"{Sc} stop ""{name}""",
            @"""%SystemRoot%\System32\ping.exe"" -n 6 127.0.0.1 > NUL",
            $@"{Sc} delete ""{name}"""
        );
    }
    // the line endings are the template's own: nothing normalises them once values are in
    private static string Script(params string[] lines) => string.Join("\r\n", lines) + "\r\n";

    // what 6.7.0 and earlier wrote, to recognise a script left as it was generated
    internal static string LegacyInstallScript(string? serviceName, string executableName)
        => $@"sc create ""{serviceName}"" binPath= ""%~dp0{executableName}.exe""
sc failure ""{serviceName}"" actions= restart/60000/restart/60000/restart/60000 reset= 86400
sc start ""{serviceName}""
sc config ""{serviceName}"" start=auto";

    // printable ASCII only: a batch file is read in the console's code page, so another character may arrive as a
    // different one, and .NET and cmd count characters as line breaks that are no ASCII control character (U+2028).
    // Inside quotes, cmd still reads " as the end of the value, % and ! as the start of a variable and ^ as an escape
    // (with delayed expansion on); sc.exe reads a \ before a " as an escape
    private const string NotInAScript = "\"%!^";

    // a service name holds no / or \ and is at most 256 characters (CreateService)
    private static string ServiceName(string? serviceName)
    {
        if (string.IsNullOrWhiteSpace(serviceName))
        {
            throw new ArgumentException("The Windows service needs a name: set WindowsServiceOptions.ServiceName.", nameof(serviceName));
        }
        if (serviceName.Length > 256)
        {
            throw new ArgumentException($"Service name '{serviceName}' is longer than the 256 characters Windows allows.", nameof(serviceName));
        }
        return Checked(serviceName, NotInAScript + "/\\", "Service name", nameof(WindowsServiceOptions.ServiceName));
    }
    // an account is NT AUTHORITY\LocalService, NT SERVICE\<name>, DOMAIN\account$, .\user or user@domain: at most one \,
    // between its parts
    private static string Account(string account)
    {
        if (string.IsNullOrWhiteSpace(account) || account.EndsWith('\\') || account.StartsWith('\\') || account.Count(c => c == '\\') > 1)
        {
            throw new ArgumentException($"Service account '{account}' is not an account name (DOMAIN\\name).", nameof(account));
        }
        return Checked(account, NotInAScript, "Service account", nameof(WindowsServiceOptions.ServiceAccount));
    }
    // LocalService and NetworkService take an empty password; a virtual or managed account takes none (CreateService)
    private static string PasswordFor(string account)
        => account.Equals(@"NT AUTHORITY\LocalService", StringComparison.OrdinalIgnoreCase)
           || account.Equals(@"NT AUTHORITY\NetworkService", StringComparison.OrdinalIgnoreCase)
            ? @" password= """""
            : string.Empty;
    // the executable's name goes into a quoted set while delayed expansion is off: only a % needs escaping there
    private static string ExecutableName(string executableName)
        => Checked(executableName, "\"", "Executable name", "the entry assembly's file name; rename the assembly").Replace("%", "%%");

    private static string Checked(string value, string forbidden, string what, string source)
    {
        // by position, not by value: U+0000 is itself a character to refuse, and cmd.exe drops the rest of a line after one
        var at = -1;
        for (var i = 0; i < value.Length && at < 0; i++)
        {
            if (value[i] < ' ' || value[i] > '~' || forbidden.Contains(value[i]))
            {
                at = i;
            }
        }
        if (at >= 0)
        {
            var bad = value[at];
            var shown = bad is < ' ' or > '~' ? $"U+{(int)bad:X4}" : $"'{bad}'";
            throw new ArgumentException(
                $"{what} ({source}) holds {shown}, which an install script line cannot carry: only printable ASCII is written, without {string.Join(" ", forbidden.ToCharArray())}.",
                source);
        }
        return value;
    }
}

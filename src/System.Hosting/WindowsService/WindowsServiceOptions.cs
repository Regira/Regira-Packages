namespace Regira.System.Hosting.WindowsService;

public class WindowsServiceOptions
{
    /// <summary>The service's name; the entry assembly's name, its dots as underscores, when not set.</summary>
    public string? ServiceName { get; set; }
    /// <summary>
    /// The account the service runs as: <c>NT AUTHORITY\LocalService</c>, <c>NT AUTHORITY\NetworkService</c>, a virtual
    /// account <c>NT SERVICE\{ServiceName}</c>, or a managed service account <c>DOMAIN\name$</c>. Not set (default), the
    /// service runs as LocalSystem, which has full control of the machine. The script carries no password, so an
    /// account that needs one is set after the install (<c>sc.exe config … obj= … password= …</c>).
    /// </summary>
    public string? ServiceAccount { get; set; }
    public string InstallFilename { get; set; } = "install.bat";
    public string UninstallFilename { get; set; } = "uninstall.bat";
}
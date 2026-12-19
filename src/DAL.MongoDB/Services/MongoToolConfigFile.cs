using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Regira.DAL.MongoDB.Core;

namespace Regira.DAL.MongoDB.Services;

/// <summary>
/// The connection mongodump and mongorestore use — the URI and the password — written to the YAML file the tools read
/// through <c>--config</c>, and deleted again when the tool has run.
/// </summary>
/// <remarks>
/// The tools take both on the command line as well, but a command line is readable by every process on the machine
/// and is picked up by process monitoring, for as long as the dump runs — and a URI carries secrets of its own
/// (<c>tlsCertificateKeyFilePassword</c>, an <c>AWS_SESSION_TOKEN</c> in <c>authMechanismProperties</c>). Nothing
/// else reaches them: unlike <c>pg_dump</c> they read no environment variable, and their interactive prompt reads the
/// console directly, so a redirected stdin cannot answer it. That leaves a file only this process can read as the
/// narrowest channel. <c>--config</c> needs MongoDB Database Tools 100.3.0 or later.
/// <para>
/// The file gets a random name in the temporary folder and is created new (an existing file, or a link, at that path
/// fails the backup rather than being written through), readable by this account only from the moment it exists: on
/// Linux and macOS with mode 0600 given to the call that creates it, on Windows with an access list that names this
/// account alone and inherits nothing from the folder. Administrators, and root, can still read it.
/// </para>
/// </remarks>
internal sealed class MongoToolConfigFile : IDisposable
{
    /// <summary>
    /// The mechanisms that authenticate without a password, so a username alone is complete.
    /// </summary>
    private static readonly HashSet<string> PasswordlessMechanisms = new(StringComparer.OrdinalIgnoreCase)
    {
        "MONGODB-X509", "MONGODB-AWS", "GSSAPI", "MONGODB-OIDC"
    };

    private MongoToolConfigFile(string filePath)
    {
        FilePath = filePath;
    }

    public string FilePath { get; }

    /// <summary>
    /// Writes the connection of <paramref name="settings"/> to a temporary file.
    /// </summary>
    /// <exception cref="ArgumentException">A password without a username, which cannot authenticate anything; or a
    /// username without a password for a mechanism that needs one, which would leave the tool waiting at its prompt</exception>
    public static MongoToolConfigFile Create(MongoSettings settings)
    {
        var hasUsername = !string.IsNullOrEmpty(settings.Username);
        var hasPassword = !string.IsNullOrEmpty(settings.Password);
        if (hasPassword && !hasUsername)
        {
            throw new ArgumentException($"{nameof(MongoSettings.Password)} is set without a {nameof(MongoSettings.Username)}, so there is nothing to authenticate as.", nameof(settings));
        }
        if (hasUsername && !hasPassword && !PasswordlessMechanisms.Contains(settings.GetUriOption("authMechanism") ?? ""))
        {
            throw new ArgumentException(
                $"{nameof(MongoSettings.Username)} is set without a {nameof(MongoSettings.Password)}, so mongodump and mongorestore would wait for one at their console prompt. " +
                $"Set the password, or an authMechanism that needs none ({string.Join(", ", PasswordlessMechanisms)}).", nameof(settings));
        }

        var lines = new List<string> { $"uri: {ToYamlScalar(settings.BuildConnectionString(includePassword: false), "URI")}" };
        if (hasPassword)
        {
            lines.Add($"password: {ToYamlScalar(settings.Password!, nameof(MongoSettings.Password))}");
        }

        // a name no other process can guess: Guid.NewGuid draws its bits from the system's secure random generator
        var filePath = Path.Combine(Path.GetTempPath(), $"regira-mongo-{Guid.NewGuid():N}.yaml");
        var content = new UTF8Encoding(false).GetBytes(string.Join(Environment.NewLine, lines) + Environment.NewLine);
        var stream = CreateOwnerOnly(filePath);
        var file = new MongoToolConfigFile(filePath);
        try
        {
            using (stream)
            {
                stream.Write(content);
                stream.Flush(true);
            }
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Creates the file new, readable and writable by this account only from the moment it exists, and opens it for
    /// writing; nobody else can open it meanwhile.
    /// </summary>
    private static FileStream CreateOwnerOnly(string filePath)
    {
        if (OperatingSystem.IsWindows())
        {
            var user = WindowsIdentity.GetCurrent().User!;
            var security = new FileSecurity();
            // protected: nothing is inherited from the folder
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
            return new FileInfo(filePath).Create(FileMode.CreateNew, FileSystemRights.Write, FileShare.None, 4096, FileOptions.None, security);
        }
        return new FileStream(filePath, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
        });
    }

    public void Dispose()
    {
        try
        {
            File.Delete(FilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a config file we cannot remove must not fail a backup that succeeded
        }
    }

    private static string ToYamlScalar(string value, string name)
    {
        if (value.Contains('\r') || value.Contains('\n'))
        {
            throw new ArgumentException($"A {name} containing a line break cannot be passed to mongodump/mongorestore.", nameof(value));
        }

        // single-quoted YAML is literal throughout, apart from a quote of its own
        return $"'{value.Replace("'", "''")}'";
    }
}

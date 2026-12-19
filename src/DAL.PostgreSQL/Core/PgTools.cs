using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Npgsql;
using Regira.DAL.PostgreSQL.Constants;

namespace Regira.DAL.PostgreSQL.Core;

/// <summary>
/// Locates <c>pg_dump</c> and <c>pg_restore</c> and composes their arguments. The services start the executable
/// directly, so no shell reads the arguments: a percent sign or a quote in a database, user or schema name reaches
/// the tool as written, on every platform.
/// </summary>
internal static class PgTools
{
    private static readonly Regex Placeholder = new(@"\{(\w+)\}", RegexOptions.Compiled);

    public static string DumpPath(string toolsDirectory)
        => Path.Combine(toolsDirectory, OperatingSystem.IsWindows() ? "pg_dump.exe" : "pg_dump");
    public static string RestorePath(string toolsDirectory)
        => Path.Combine(toolsDirectory, OperatingSystem.IsWindows() ? "pg_restore.exe" : "pg_restore");

    public static string BackupArguments(PgSettings settings, string? sourceDb, string targetPath, ICollection<string>? schemas)
    {
        var hasSchemas = schemas?.Any() ?? false;
        return Fill(hasSchemas ? BackupCommands.SchemaBackup : BackupCommands.FullBackup, new Dictionary<string, string>
        {
            ["Host"] = Escape(settings.Host),
            ["Port"] = Escape(settings.Port),
            ["UsernameArg"] = UsernameArg(settings),
            ["TargetPath"] = Escape(targetPath),
            // --strict-names: a schema that matches nothing fails the dump instead of leaving it out
            ["SchemasArgs"] = hasSchemas
                ? "--strict-names " + string.Join(" ", schemas!.Select(x => $"--schema \"{Escape(LiteralPattern(x))}\""))
                : string.Empty,
            ["SourceDb"] = Escape(sourceDb)
        });
    }

    // no user named: no --username, so libpq takes PGUSER (passed on by Environment) or the account's name, as Npgsql does
    private static string UsernameArg(PgSettings settings)
        => string.IsNullOrEmpty(settings.Username) ? string.Empty : $"--username \"{Escape(settings.Username)}\" ";

    public static string ListArchiveArguments(string sourcePath)
        => Fill(BackupCommands.ListArchive, new Dictionary<string, string> { ["SourcePath"] = Escape(sourcePath) });

    public static string RestoreArguments(PgSettings settings, string targetDb, string sourcePath)
        => Fill(BackupCommands.Restore, new Dictionary<string, string>
        {
            ["Host"] = Escape(settings.Host),
            ["Port"] = Escape(settings.Port),
            ["UsernameArg"] = UsernameArg(settings),
            ["TargetDb"] = Escape(targetDb),
            ["SourcePath"] = Escape(sourcePath)
        });

    /// <summary>
    /// Whether the settings name more than one host (<c>Host=db01,db02</c>), where Npgsql picks the server by
    /// <c>Target Session Attributes</c> and <c>Load Balance Hosts</c>, which libpq does not all have.
    /// </summary>
    public static bool IsMultiHost(PgSettings settings) => settings.Host?.Contains(',') == true;

    /// <summary>
    /// The settings with the one server <paramref name="cn"/>, open, reached: every later connection and tool of the
    /// same backup or restore goes there, wherever libpq or a new Npgsql connection would otherwise go.
    /// </summary>
    public static PgSettings PinTo(PgSettings settings, NpgsqlConnection cn)
    {
        var pinned = PgSettings.FromConnectionString(settings.BuildConnectionString());
        pinned.Host = cn.Host ?? throw new InvalidOperationException("The connection has no host");
        pinned.Port = cn.Port.ToString(CultureInfo.InvariantCulture);
        pinned.DatabaseName = settings.DatabaseName;
        return pinned;
    }

    /// <summary>
    /// The server <paramref name="settings"/> lead to, for a backup: with a host list, Npgsql picks it as the
    /// application's own connection does, and the settings are pinned to it; with one host, they are returned as
    /// they are.
    /// </summary>
    public static PgSettings ResolveServer(PgSettings settings, string? database)
    {
        if (!IsMultiHost(settings))
        {
            return settings;
        }
        var target = PgSettings.FromConnectionString(settings.BuildConnectionString());
        target.DatabaseName = database ?? settings.DatabaseName;
        using var cn = new NpgsqlConnection(MaintenanceConnectionString(target));
        cn.Open();
        return PinTo(target, cn);
    }

    /// <summary>
    /// The connection that creates and drops the target database. It never joins the caller's ambient
    /// <c>TransactionScope</c>: <c>CREATE DATABASE</c> and <c>DROP DATABASE</c> cannot run inside a transaction.
    /// </summary>
    public static string MaintenanceConnectionString(PgSettings settings)
        => new NpgsqlConnectionStringBuilder(settings.BuildConnectionString()) { Enlist = false }.ConnectionString;

    /// <summary>
    /// The environment <c>pg_dump</c> and <c>pg_restore</c> start with: the password, and every setting of the
    /// connection libpq has an environment variable for and that protects or targets the connection (TLS, the client
    /// certificate, GSS, channel binding, the authentication methods allowed, the password file, the target server
    /// type, the connect timeout). Every other <c>PG…</c> variable inherited from this process is removed (its value
    /// is <c>null</c>, which <see cref="Regira.System.ProcessHelper"/> takes as removal), so the host's environment,
    /// a <c>PGSERVICE</c>, <c>PGSSLMODE</c> or <c>PGHOSTADDR</c> among it, neither overrides nor redirects the tools.
    /// The variables Npgsql itself reads for those settings (<c>PGSSLROOTCERT</c>, <c>PGSSLCERT</c>, <c>PGSSLKEY</c>,
    /// <c>PGPASSFILE</c>, <c>PGSSLNEGOTIATION</c>, <c>PGGSSENCMODE</c>, <c>PGREQUIREAUTH</c>,
    /// <c>PGTARGETSESSIONATTRS</c>) are passed on where the connection string sets nothing, as Npgsql would use them;
    /// so are <c>PGUSER</c> and <c>PGPASSWORD</c> when the settings name no user or password.
    /// Built before anything is done to the server: a setting that cannot be passed on refuses the backup or restore
    /// before it starts.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// The connection asks for something about TLS or authentication libpq cannot be told; the tools would connect
    /// less protected than the connection string says. Or the client key libpq would load is encrypted: OpenSSL would
    /// ask for its passphrase on the terminal, and the tool would wait there.
    /// </exception>
    public static IDictionary<string, string> Environment(PgSettings settings)
    {
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(settings.Password))
        {
            environment["PGPASSWORD"] = settings.Password;
        }
        // no user or password in the settings: Npgsql takes PGUSER and PGPASSWORD from its environment, then the
        // account's name and the password file, so the tools get the same
        else if (Inherited("PGPASSWORD") is { Length: > 0 } inheritedPassword)
        {
            environment["PGPASSWORD"] = inheritedPassword;
        }
        if (string.IsNullOrEmpty(settings.Username) && Inherited("PGUSER") is { Length: > 0 } inheritedUser)
        {
            environment["PGUSER"] = inheritedUser;
        }
        var options = new Dictionary<string, string>(settings.ConnectionOptions, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in options)
        {
            if (LibpqEnvironment.TryGetValue(key, out var variable))
            {
                if (Translate(key, value) is { } translated)
                {
                    environment[variable] = translated;
                }
            }
            else if (key.Equals("Check Certificate Revocation", StringComparison.OrdinalIgnoreCase))
            {
                if (bool.TryParse(value, out var check) && check)
                {
                    throw Unsupported(key, "libpq checks revocation only against a CRL file it is given (sslcrl), not online");
                }
            }
            else if (key.Equals("SSL Mode", StringComparison.OrdinalIgnoreCase) || NotForTools.Contains(key) || Obsolete.Contains(key))
            {
                // SSL Mode below; the rest shapes this process's own connections only, or does nothing at all
            }
            else if (IsSecurityKey(key))
            {
                // a key a later Npgsql adds about TLS or authentication: refused until it is known what it protects
                throw Unsupported(key, "it is not known how libpq would take it");
            }
        }

        // libpq's default is prefer, as Npgsql's is; written out so an inherited PGSSLMODE cannot lower it
        var sslMode = options.TryGetValue("SSL Mode", out var mode) ? LibpqSslMode(mode) : "prefer";
        environment["PGSSLMODE"] = sslMode;

        // settings Npgsql takes from its own environment when the connection string has none
        foreach (var (key, variable) in LibpqEnvironment)
        {
            if (variable is "PGSSLROOTCERT" || options.ContainsKey(key) || !NpgsqlReads.Contains(variable)
                || Inherited(variable) is not { Length: > 0 } inherited)
            {
                continue;
            }
            if (Translate(key, inherited) is { } translated)
            {
                environment[variable] = translated;
            }
        }

        // the root certificate Npgsql verifies against: the connection's, else PGSSLROOTCERT, else root.crt in the
        // PostgreSQL folder of the user's profile when it exists, else the system's trusted roots. Npgsql reads a
        // root certificate for VerifyCA and VerifyFull only; with another mode, a Root Certificate of the connection
        // string still reaches libpq, which then verifies the server against it.
        if (sslMode is "verify-ca" or "verify-full" && !environment.ContainsKey("PGSSLROOTCERT"))
        {
            var root = Inherited("PGSSLROOTCERT") is { Length: > 0 } fromEnvironment ? fromEnvironment : DefaultRootCertificate();
            if (root != null)
            {
                environment["PGSSLROOTCERT"] = root;
            }
            else if (sslMode == "verify-ca")
            {
                throw Unsupported("SSL Mode", "VerifyCA against the system's trusted roots has no libpq equivalent: set Root Certificate, or use VerifyFull");
            }
            else
            {
                // libpq 16 or later; an earlier libpq fails rather than connect unverified
                environment["PGSSLROOTCERT"] = "system";
            }
        }

        if (sslMode != "disable")
        {
            RefuseEncryptedClientKey(environment);
        }

        // whatever else this process inherited from the host's environment does not reach the tools
        foreach (var name in global::System.Environment.GetEnvironmentVariables().Keys.Cast<string>())
        {
            if (name.StartsWith("PG", StringComparison.OrdinalIgnoreCase) && !environment.ContainsKey(name))
            {
                environment[name] = null!;
            }
        }
        return environment;
    }

    private static string? Inherited(string variable) => global::System.Environment.GetEnvironmentVariable(variable);

    /// <summary>
    /// <c>root.crt</c> in the PostgreSQL folder of the user's profile, where Npgsql (and libpq) look for it:
    /// <c>%APPDATA%\postgresql</c> on Windows, <c>~/.postgresql</c> elsewhere. Null when there is no such file.
    /// </summary>
    private static string? DefaultRootCertificate() => ProfileFile("root.crt");

    /// <summary>
    /// A file in the PostgreSQL folder of the user's profile, where libpq looks for the root certificate and the
    /// client certificate and key it is not given; null when there is no such file.
    /// </summary>
    private static string? ProfileFile(string name)
    {
        var home = global::System.Environment.GetEnvironmentVariable(OperatingSystem.IsWindows() ? "APPDATA" : "HOME");
        if (string.IsNullOrEmpty(home))
        {
            return null;
        }
        var path = Path.Combine(home, OperatingSystem.IsWindows() ? "postgresql" : ".postgresql", name);
        return File.Exists(path) ? path : null;
    }

    /// <summary>
    /// Refuses an encrypted client key. libpq loads a key only with a client certificate (<c>PGSSLCERT</c>, else
    /// <c>postgresql.crt</c> in the profile's PostgreSQL folder) and takes its passphrase from no environment variable;
    /// OpenSSL then asks for it on the terminal itself, not on standard input, so a tool started from a console would
    /// wait there for good. A key that is not a PEM file this process can read is left to libpq, which fails on it.
    /// </summary>
    private static void RefuseEncryptedClientKey(IDictionary<string, string> environment)
    {
        var certificate = environment.TryGetValue("PGSSLCERT", out var cert) ? cert : ProfileFile("postgresql.crt");
        if (string.IsNullOrEmpty(certificate) || !File.Exists(certificate))
        {
            return;
        }
        var key = environment.TryGetValue("PGSSLKEY", out var k) ? k : ProfileFile("postgresql.key");
        if (!string.IsNullOrEmpty(key) && IsEncryptedPem(key))
        {
            throw Unsupported("SSL Key", "the key is encrypted, and libpq takes no SSL Password from its environment: OpenSSL would ask for the passphrase on the terminal. Give the tools an unencrypted key, readable by this account only");
        }
    }

    internal static bool IsEncryptedPem(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }
            using var reader = new StreamReader(path);
            var buffer = new char[64 * 1024];
            var head = new string(buffer, 0, reader.ReadBlock(buffer, 0, buffer.Length));
            return head.Contains("-----BEGIN ENCRYPTED PRIVATE KEY-----", StringComparison.Ordinal)
                   || head.Contains("Proc-Type: 4,ENCRYPTED", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // what libpq is told for a setting, in its own spelling; null to leave it to libpq's default
    private static string? Translate(string key, string value)
    {
        if (key.Equals("Require Auth", StringComparison.OrdinalIgnoreCase))
        {
            return LibpqRequireAuth(value);
        }
        if (key.Equals("Target Session Attributes", StringComparison.OrdinalIgnoreCase))
        {
            // libpq has no prefer-primary. With a host list the tools are pinned to the server Npgsql chose by it, so
            // it has already done its work; with one host there is nothing to prefer
            var attributes = value.Trim().ToLowerInvariant();
            return attributes == "prefer-primary" ? null : attributes;
        }
        return LibpqLowerCase.Contains(key) ? value.ToLowerInvariant() : value;
    }

    // Npgsql names the methods Password, MD5, GSS, SSPI, ScramSHA256 and None; libpq lower case, scram-sha-256
    private static string LibpqRequireAuth(string value)
        => string.Join(",", value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(method =>
            method.ToLowerInvariant() switch
            {
                "password" or "md5" or "gss" or "sspi" or "none" => method.ToLowerInvariant(),
                "scramsha256" or "scram-sha-256" => "scram-sha-256",
                _ => throw Unsupported("Require Auth", $"libpq has no method '{method}'")
            }));

    // the libpq environment variables (https://www.postgresql.org/docs/current/libpq-envars.html) for the settings
    // that protect or target the connection
    private static readonly Dictionary<string, string> LibpqEnvironment = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Root Certificate"] = "PGSSLROOTCERT",
        ["SSL Certificate"] = "PGSSLCERT",
        ["SSL Key"] = "PGSSLKEY",
        ["SSL Negotiation"] = "PGSSLNEGOTIATION",
        ["GSS Encryption Mode"] = "PGGSSENCMODE",
        ["Channel Binding"] = "PGCHANNELBINDING",
        ["Kerberos Service Name"] = "PGKRBSRVNAME",
        ["Require Auth"] = "PGREQUIREAUTH",
        ["Target Session Attributes"] = "PGTARGETSESSIONATTRS",
        ["Passfile"] = "PGPASSFILE",
        ["Timeout"] = "PGCONNECT_TIMEOUT"
    };
    // the variables of that list Npgsql 10 and 11 read themselves (its PostgresEnvironment)
    private static readonly HashSet<string> NpgsqlReads = new(StringComparer.OrdinalIgnoreCase)
    {
        "PGSSLROOTCERT", "PGSSLCERT", "PGSSLKEY", "PGSSLNEGOTIATION", "PGGSSENCMODE", "PGREQUIREAUTH", "PGTARGETSESSIONATTRS", "PGPASSFILE"
    };
    // Npgsql takes these as enum names, libpq in lower case
    private static readonly HashSet<string> LibpqLowerCase = new(StringComparer.OrdinalIgnoreCase)
    {
        "SSL Negotiation", "GSS Encryption Mode", "Channel Binding"
    };
    // keys that shape this process's own connections, sessions and logging only: what the tools connect to and how it
    // is protected does not depend on them. Session settings (Client Encoding, Options, Timezone, Search Path) stay
    // out too: pg_dump writes its dump in the client encoding, and a session option can change what it reads
    private static readonly HashSet<string> NotForTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "Application Name", "Enlist", "Search Path", "Client Encoding", "Encoding", "Timezone", "Options",
        "Include Realm", "Persist Security Info", "Log Parameters", "Include Error Detail", "Include Failed Batched Command",
        "Pooling", "Minimum Pool Size", "Maximum Pool Size", "Connection Idle Lifetime", "Connection Pruning Interval", "Connection Lifetime",
        "Command Timeout", "Cancellation Timeout", "Load Balance Hosts", "Host Recheck Seconds",
        "Keepalive", "TCP Keepalive", "TCP Keepalive Time", "TCP Keepalive Interval",
        "Read Buffer Size", "Write Buffer Size", "Socket Receive Buffer Size", "Socket Send Buffer Size",
        "Max Auto Prepare", "Auto Prepare Min Usages", "No Reset On Close", "Array Nullability Mode", "Replication Mode",
        "Multiplexing", "Write Coalescing Buffer Threshold Bytes",
        // the password of an encrypted client key: libpq has no environment variable for it; an encrypted key is
        // refused before a tool starts (RefuseEncryptedClientKey), and an unencrypted one needs none
        "SSL Password"
    };
    // [Obsolete] in Npgsql 10 and 11, documented there as doing nothing (or moved to the data source builder)
    private static readonly HashSet<string> Obsolete = new(StringComparer.OrdinalIgnoreCase)
    {
        "Trust Server Certificate", "Internal Command Timeout", "Load Table Composites", "Server Compatibility Mode"
    };
    private static bool IsSecurityKey(string key)
        => key.Contains("SSL", StringComparison.OrdinalIgnoreCase) || key.Contains("Certificate", StringComparison.OrdinalIgnoreCase)
           || key.Contains("TLS", StringComparison.OrdinalIgnoreCase) || key.Contains("Kerberos", StringComparison.OrdinalIgnoreCase)
           || key.Contains("GSS", StringComparison.OrdinalIgnoreCase) || key.Contains("Auth", StringComparison.OrdinalIgnoreCase)
           || key.Contains("Realm", StringComparison.OrdinalIgnoreCase) || key.Contains("Password", StringComparison.OrdinalIgnoreCase);
    private static NotSupportedException Unsupported(string key, string reason)
        => new($"The connection's '{key}' cannot be passed to pg_dump or pg_restore ({reason}), and they are not started with less protection than the connection string asks for.");

    // Npgsql's SslMode names as libpq spells them
    private static string LibpqSslMode(string value)
        => Enum.TryParse<SslMode>(value, ignoreCase: true, out var mode)
            ? mode switch
            {
                SslMode.Disable => "disable",
                SslMode.Allow => "allow",
                SslMode.Prefer => "prefer",
                SslMode.Require => "require",
                SslMode.VerifyCA => "verify-ca",
                SslMode.VerifyFull => "verify-full",
                _ => throw Unsupported("SSL Mode", value)
            }
            : throw Unsupported("SSL Mode", value);

    /// <summary>
    /// The end of what a tool wrote, where its diagnosis is: <c>--verbose</c> output can run long, which no exception
    /// message should carry whole.
    /// </summary>
    public static string Tail(string? text)
    {
        const int maxLength = 4000;
        var trimmed = text?.Trim() ?? string.Empty;
        return trimmed.Length <= maxLength ? trimmed : "…" + trimmed[^maxLength..];
    }

    /// <summary>
    /// A name as <c>pg_dump</c> matches it exactly. Its <c>--schema</c> takes a pattern, which folds an unquoted name
    /// to lower case and reads <c>*</c>, <c>?</c> and <c>.</c> as wildcards and separators; inside double quotes
    /// every character is literal, and a double quote is written twice.
    /// </summary>
    internal static string LiteralPattern(string name)
        => $"\"{name.Replace("\"", "\"\"")}\"";

    /// <summary>
    /// Escapes a value for use between the double quotes of a process argument string, as the C runtime on Windows
    /// and .NET on every other platform split it: a quote is preceded by a backslash, and the backslashes before a
    /// quote — the closing one included — are doubled. Any other backslash stands for itself.
    /// </summary>
    internal static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var escaped = new StringBuilder(value.Length);
        var backslashes = 0;
        foreach (var c in value)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            escaped.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes);
            escaped.Append(c);
            backslashes = 0;
        }
        escaped.Append('\\', backslashes * 2);
        return escaped.ToString();
    }

    /// <summary>
    /// Fills every placeholder in one pass, so a value that happens to contain <c>{Name}</c> is never filled in turn.
    /// </summary>
    private static string Fill(string template, IReadOnlyDictionary<string, string> values)
        => Placeholder.Replace(template, m => values.TryGetValue(m.Groups[1].Value, out var value) ? value : m.Value);
}

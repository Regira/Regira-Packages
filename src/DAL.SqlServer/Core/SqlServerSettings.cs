using System.Data.Common;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Regira.DAL.Models;

namespace Regira.DAL.SqlServer.Core;

/// <summary>
/// A SQL Server connection, read from and written to a connection string by SqlClient's own
/// <see cref="SqlConnectionStringBuilder"/>. Every key of the connection string the properties do not hold,
/// <c>HostNameInCertificate</c>, <c>Server Certificate</c> and <c>Authentication</c> among them, is kept in
/// <see cref="ConnectionOptions"/>.
/// </summary>
public class SqlServerSettings : DbSettingsBase
{
    private const string DefaultPort = "1433";
    // the keys the properties hold, as SqlClient names them
    private static readonly HashSet<string> ModelledKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Data Source", "Initial Catalog", "User ID", "Password", "Integrated Security", "Encrypt", "Trust Server Certificate"
    };

    /// <summary>
    /// Every key of the connection string besides the server, port, database, login, <c>Encrypt</c> and
    /// <c>TrustServerCertificate</c>, by the name SqlClient gives it (<c>Host Name In Certificate</c>,
    /// <c>Server Certificate</c>, <c>Server SPN</c>, <c>Authentication</c>, <c>Application Intent</c>,
    /// <c>Multi Subnet Failover</c>, …), so a connection built from these settings, a backup's and a restore's included,
    /// is the one the connection string describes. Read by <see cref="FromConnectionString"/>, written back by
    /// <see cref="BuildConnectionString"/>; settings built by hand can add to it. The options are written into the connection string as given, so they are
    /// configuration of the same trust as a connection string, never input from a request. A key the properties hold
    /// (the server, port, database and login, <c>Integrated Security</c>, <c>Encrypt</c> and
    /// <c>TrustServerCertificate</c>) may stand here only with the value the properties give it, else
    /// <see cref="BuildConnectionString"/> throws <see cref="ArgumentException"/>.
    /// </summary>
    /// <remarks>Settable so a serializer restores it (System.Text.Json sets a property, and fills none it cannot set);
    /// what is set is copied, its keys compared regardless of case.</remarks>
    public IDictionary<string, string> ConnectionOptions
    {
        get => _connectionOptions;
        set
        {
            if (ReferenceEquals(value, _connectionOptions))
            {
                return;
            }
            _connectionOptions = new Dictionary<string, string>(value ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
        }
    }
    private Dictionary<string, string> _connectionOptions = new(StringComparer.OrdinalIgnoreCase);

    public SqlServerSettings() : this(host: null)
    {
    }
    /// <param name="host">Server name, <c>host\instance</c> or <c>(localdb)\MSSQLLocalDB</c></param>
    /// <param name="databaseName"></param>
    /// <param name="username">SQL login; <c>null</c> connects with Windows authentication</param>
    /// <param name="password"></param>
    /// <param name="port"></param>
    public SqlServerSettings(string? host = null, string? databaseName = null, string? username = null, string? password = null, string? port = null)
        : base(host ?? SqlServerDefaults.Host, databaseName, port ?? SqlServerDefaults.Port, username, password, false)
    {
    }

    /// <summary>
    /// Accept the server's certificate without validating it, e.g. the self-signed certificate of a development server
    /// </summary>
    public bool TrustServerCertificate { get; set; }

    /// <summary>
    /// <c>Encrypt=Strict</c>: TLS before the login (TDS 8.0, SQL Server 2022 and later), rather than the
    /// <c>Mandatory</c> encryption <see cref="Regira.DAL.Models.DbSettingsBase.UseSecure"/> asks for.
    /// </summary>
    public bool UseStrictEncryption { get; set; }


    public static SqlServerSettings FromConnectionString(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        // SQL Server separates the port with a comma: "host,1444" or "host\instance,1444"
        var portIndex = builder.DataSource.LastIndexOf(',');
        var host = portIndex < 0 ? builder.DataSource : builder.DataSource[..portIndex];
        var port = portIndex < 0 ? null : builder.DataSource[(portIndex + 1)..];
        var useSqlLogin = !builder.IntegratedSecurity && !string.IsNullOrEmpty(builder.UserID);

        var settings = new SqlServerSettings(
            host: string.IsNullOrEmpty(host) ? null : host,
            databaseName: string.IsNullOrEmpty(builder.InitialCatalog) ? null : builder.InitialCatalog,
            username: useSqlLogin ? builder.UserID : null,
            password: useSqlLogin ? builder.Password : null,
            port: port
        )
        {
            UseSecure = !builder.Encrypt.Equals(SqlConnectionEncryptOption.Optional),
            UseStrictEncryption = builder.Encrypt.Equals(SqlConnectionEncryptOption.Strict),
            TrustServerCertificate = builder.TrustServerCertificate
        };
        // read from SqlClient's own parse: a key written twice, or under two spellings, holds the value it uses
        foreach (var (key, value) in OtherOptions(builder.ConnectionString))
        {
            settings.ConnectionOptions[key] = value;
        }
        return settings;
    }
    /// <summary>The keys of <paramref name="connectionString"/> the properties do not hold, by the name SqlClient gives each.</summary>
    private static IEnumerable<(string Key, string Value)> OtherOptions(string connectionString)
    {
        var written = new DbConnectionStringBuilder { ConnectionString = connectionString };
        foreach (string key in written.Keys)
        {
            var value = Convert.ToString(written[key], CultureInfo.InvariantCulture) ?? string.Empty;
            var name = CanonicalName(key, value);
            if (!ModelledKeys.Contains(name))
            {
                yield return (name, value);
            }
        }
    }
    // the name SqlClient gives a key, whichever of its spellings is written
    private static string CanonicalName(string key, string value)
    {
        var single = new SqlConnectionStringBuilder { [key] = value }.ConnectionString;
        return single[..single.IndexOf('=')];
    }
    public override string BuildConnectionString(params KeyValuePair<string, string>[] extraOptions)
    {
        var builder = new SqlConnectionStringBuilder();
        var modelled = new List<KeyValuePair<string, string>>();
        foreach (var option in ConnectionOptions)
        {
            // the properties decide where the connection goes, as whom and how it is protected
            if (ModelledKeys.Contains(CanonicalName(option.Key, option.Value)))
            {
                modelled.Add(option);
            }
            else
            {
                builder[option.Key] = option.Value;
            }
        }
        builder.DataSource = string.IsNullOrEmpty(Port) || Port == DefaultPort ? Host : $"{Host},{Port}";
        builder.Encrypt = UseStrictEncryption ? SqlConnectionEncryptOption.Strict
            : UseSecure ? SqlConnectionEncryptOption.Mandatory
            : SqlConnectionEncryptOption.Optional;
        builder.TrustServerCertificate = TrustServerCertificate;
        if (!string.IsNullOrEmpty(DatabaseName))
        {
            builder.InitialCatalog = DatabaseName;
        }
        // an Authentication method (Microsoft Entra ID) signs in by itself: Windows authentication is the fallback only without one
        var hasAuthentication = builder.Authentication != SqlAuthenticationMethod.NotSpecified;
        if (string.IsNullOrEmpty(Username))
        {
            if (!hasAuthentication)
            {
                builder.IntegratedSecurity = true;
            }
        }
        else
        {
            builder.UserID = Username;
            if (!hasAuthentication || !string.IsNullOrEmpty(Password))
            {
                builder.Password = Password ?? string.Empty;
            }
        }

        // a key the properties hold may stand in the options only with the value the properties give it: a different
        // one would be a setting the connection silently does not have
        foreach (var option in modelled)
        {
            var name = CanonicalName(option.Key, option.Value);
            var asked = new SqlConnectionStringBuilder { [option.Key] = option.Value }[name];
            if (!string.Equals(Convert.ToString(asked, CultureInfo.InvariantCulture), Convert.ToString(builder[name], CultureInfo.InvariantCulture), StringComparison.Ordinal))
            {
                throw new ArgumentException($"ConnectionOptions holds '{option.Key}' with another value than the settings' own {name}: set it through the property, or remove the key.");
            }
        }

        foreach (var option in extraOptions)
        {
            builder[option.Key] = option.Value;
        }

        return builder.ConnectionString;
    }
    public override T Clone<T>()
    {
        var cn = BuildConnectionString();
        return (FromConnectionString(cn) as T)!;
    }
}

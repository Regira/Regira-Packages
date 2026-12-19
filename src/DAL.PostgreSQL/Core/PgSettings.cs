using System.Data.Common;
using System.Globalization;
using Npgsql;
using Regira.DAL.Models;

namespace Regira.DAL.PostgreSQL.Core;

/// <summary>
/// A PostgreSQL connection, read from and written to a connection string by Npgsql's own
/// <see cref="NpgsqlConnectionStringBuilder"/>, so a password holding <c>;</c>, <c>=</c> or quotes survives the round trip.
/// A port written with the host (<c>db01:5433</c>) is the port, unless one is given of its own. Every other key of the
/// connection string, <c>SSL Mode</c> and the certificates included, is kept in <see cref="ConnectionOptions"/>.
/// </summary>
public class PgSettings : DbSettingsBase
{
    // the keys the properties hold, as Npgsql names them
    private static readonly HashSet<string> ModelledKeys = new(StringComparer.OrdinalIgnoreCase) { "Host", "Port", "Database", "Username", "Password" };

    /// <summary>
    /// Every key of the connection string besides the host, port, database, user and password, by the name Npgsql
    /// gives it (<c>SSL Mode</c>, <c>Root Certificate</c>, <c>SSL Certificate</c>, <c>SSL Key</c>,
    /// <c>Target Session Attributes</c>, <c>Timeout</c>, …), so a connection built from these settings, a backup's
    /// and a restore's included, is the one the connection string describes; <c>pg_dump</c> and <c>pg_restore</c> are
    /// told what protects and targets it through their environment. Read by <see cref="FromConnectionString"/>, written
    /// back by <see cref="BuildConnectionString"/>; settings built by hand can add to it. The options are written into
    /// the connection string as given, so they are configuration of the same trust as a connection string, never input
    /// from a request. A host, port, database, user or password may stand here only with the value the property holds,
    /// else <see cref="BuildConnectionString"/> throws <see cref="ArgumentException"/>: the properties hold those.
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

    public PgSettings(string? host = null, string? databaseName = null, string? username = null, string? password = null, string? port = null)
        : base(host ?? PgDefaults.Host, databaseName, port ?? string.Empty, username ?? PgDefaults.Username, password ?? PgDefaults.Password, false)
    {
        CleanupHostAndPort();
        if (string.IsNullOrEmpty(Port))
        {
            Port = PgDefaults.Port;
        }
    }


    public static PgSettings FromConnectionString(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var settings = new PgSettings(
            host: NullIfEmpty(builder.Host),
            databaseName: NullIfEmpty(builder.Database),
            username: NullIfEmpty(builder.Username),
            password: NullIfEmpty(builder.Password),
            // without a port of its own, a port written with the host is the port; Npgsql's own ContainsKey answers for
            // every keyword it knows, so the plain builder tells whether the string holds one
            port: new DbConnectionStringBuilder { ConnectionString = connectionString }.ContainsKey("Port")
                ? builder.Port.ToString(CultureInfo.InvariantCulture)
                : null
        );
        // read from Npgsql's own parse: a key written twice, or under two spellings, holds the value Npgsql uses
        foreach (var (key, value) in OtherOptions(builder.ConnectionString))
        {
            settings.ConnectionOptions[key] = value;
        }
        return settings;
    }
    /// <summary>
    /// The keys of <paramref name="connectionString"/> the properties do not hold, by the name Npgsql gives each.
    /// Expects a connection string Npgsql wrote, which holds each key once.
    /// </summary>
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
    // the name Npgsql gives a key, whichever of its spellings is written
    private static string CanonicalName(string key, string value)
    {
        var single = new NpgsqlConnectionStringBuilder { [key] = value }.ConnectionString;
        return single[..single.IndexOf('=')];
    }
    public override string BuildConnectionString(params KeyValuePair<string, string>[] extraOptions)
    {
        var builder = new NpgsqlConnectionStringBuilder();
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
        builder.Host = Host;
        builder.Username = Username;
        builder.Password = Password;
        if (DatabaseName != null)
        {
            builder.Database = DatabaseName;
        }
        var port = int.Parse(Port, CultureInfo.InvariantCulture);
        if (port != NpgsqlConnection.DefaultPort)
        {
            builder.Port = port;
        }

        // a key the properties hold may stand in the options only with the value the properties give it: a different
        // one would be a setting the connection silently does not have
        foreach (var option in modelled)
        {
            var name = CanonicalName(option.Key, option.Value);
            var asked = new NpgsqlConnectionStringBuilder { [option.Key] = option.Value }[name];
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
    /// <summary>
    /// Splits a host written as <c>host:port</c>, the port taken unless one is given of its own. A host list (a comma)
    /// or an IPv6 address (more than one colon) stays as it is.
    /// </summary>
    public void CleanupHostAndPort()
    {
        var colon = Host.IndexOf(':');
        if (colon <= 0 || colon != Host.LastIndexOf(':') || Host.Contains(',')
            || !uint.TryParse(Host[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            return;
        }
        if (string.IsNullOrEmpty(Port))
        {
            Port = Host[(colon + 1)..];
        }
        Host = Host[..colon];
    }


    [Obsolete("PgSettings reads connection strings with NpgsqlConnectionStringBuilder. Will be removed in v7.")]
    protected static string? GetConnectionStringValue(IDictionary<string, string> cnDic, string key)
    {
        if (cnDic.TryGetValue(key, out var value))
        {
            return value;
        }

        return null;
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}

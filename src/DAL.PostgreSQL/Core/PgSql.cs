namespace Regira.DAL.PostgreSQL.Core;

/// <summary>
/// SQL for the database-level operations shared by <see cref="Regira.DAL.PostgreSQL.Services.PgRestoreService"/>
/// and <see cref="Regira.DAL.PostgreSQL.Services.BackupRestoreManager"/>.
/// </summary>
internal static class PgSql
{
    /// <summary>
    /// Looks a database up in <c>pg_database</c>. The name is supplied as the <c>databaseName</c> parameter.
    /// </summary>
    public const string DatabaseExists = "SELECT EXISTS (SELECT NULL FROM pg_catalog.pg_database WHERE datname = @databaseName);";

    /// <summary>
    /// Whether the connected role may run <c>CREATE DATABASE</c>: a superuser, or a role with <c>CREATEDB</c>. An owner
    /// without it may still drop its own database.
    /// </summary>
    public const string CanCreateDatabase = "SELECT rolsuper OR rolcreatedb FROM pg_catalog.pg_roles WHERE rolname = current_user;";

    /// <summary>
    /// Whether the connected role may drop the database named by the <c>databaseName</c> parameter: a superuser, or a
    /// member of its owner.
    /// </summary>
    public const string CanDropDatabase =
        "SELECT pg_catalog.pg_has_role(d.datdba, 'USAGE') OR (SELECT rolsuper FROM pg_catalog.pg_roles WHERE rolname = current_user) " +
        "FROM pg_catalog.pg_database d WHERE d.datname = @databaseName;";

    /// <summary>
    /// The roles with a session on the database named by the <c>databaseName</c> parameter that the connected role may
    /// not end (<c>DROP DATABASE … WITH (FORCE)</c> ends sessions as <c>pg_terminate_backend</c> does): for a role that
    /// is no superuser, a session of a superuser, or of a role it is no member of unless it has <c>pg_signal_backend</c>.
    /// </summary>
    public const string SessionsNotToEnd =
        "SELECT DISTINCT r.rolname FROM pg_catalog.pg_stat_activity a JOIN pg_catalog.pg_roles r ON r.oid = a.usesysid " +
        "WHERE a.datname = @databaseName AND a.pid <> pg_catalog.pg_backend_pid() " +
        "AND NOT (SELECT rolsuper FROM pg_catalog.pg_roles WHERE rolname = current_user) " +
        "AND NOT pg_catalog.pg_has_role(a.usesysid, 'USAGE') " +
        "AND (r.rolsuper OR NOT pg_catalog.pg_has_role('pg_signal_backend', 'USAGE'));";

    /// <summary>
    /// <c>CREATE DATABASE</c> for <paramref name="databaseName"/>, in the template's tablespace (<c>pg_default</c> on a
    /// default server). Naming a tablespace would need <c>CREATE</c> on it, which only a superuser has by default, so
    /// none is named: <c>CREATEDB</c> is enough.
    /// </summary>
    public static string CreateDatabase(string databaseName)
        => $"CREATE DATABASE {QuoteIdentifier(databaseName)};";

    /// <summary>
    /// <c>DROP DATABASE</c> for <paramref name="databaseName"/>. With <paramref name="force"/> the server first ends
    /// the sessions connected to it (<c>WITH (FORCE)</c>, PostgreSQL 13 or later), where it would refuse the drop.
    /// </summary>
    public static string DropDatabase(string databaseName, bool force = false)
        => $"DROP DATABASE IF EXISTS {QuoteIdentifier(databaseName)}{(force ? " WITH (FORCE)" : string.Empty)};";

    /// <summary>
    /// <c>ALTER DATABASE … RENAME TO …</c>. PostgreSQL refuses it while a session is connected to the database renamed.
    /// </summary>
    public static string RenameDatabase(string databaseName, string newName)
        => $"ALTER DATABASE {QuoteIdentifier(databaseName)} RENAME TO {QuoteIdentifier(newName)};";

    /// <summary>
    /// A new name for the database a restore writes into before it takes the target's name: 47 characters, within
    /// PostgreSQL's 63-byte limit whatever the target is called, and recognisable when one is left behind.
    /// </summary>
    public static string StagingDatabaseName() => $"regira_restore_{Guid.NewGuid():N}";

    /// <summary>
    /// Quotes an identifier: wrapped in double quotes, with embedded double quotes doubled.
    /// </summary>
    /// <remarks>
    /// An identifier can never be a query parameter, so a name reaches the server as part of the statement.
    /// Unquoted, a name containing a hyphen (<c>staging-db</c>) is a syntax error and a name with capitals is
    /// silently folded to lower case.
    /// </remarks>
    public static string QuoteIdentifier(string identifier)
    {
        if (string.IsNullOrEmpty(identifier))
        {
            throw new ArgumentException("Identifier is required", nameof(identifier));
        }

        return $"\"{identifier.Replace("\"", "\"\"")}\"";
    }
}

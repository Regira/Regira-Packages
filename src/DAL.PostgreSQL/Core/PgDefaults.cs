namespace Regira.DAL.PostgreSQL.Core;

public static class PgDefaults
{
    public static string Host { get; set; } = "localhost";
    public static string Port { get; set; } = "5432";
    /// <summary>
    /// The user a <see cref="PgSettings"/> without one connects as. <c>null</c> by default: no user is filled in, so
    /// Npgsql and the tools take <c>PGUSER</c>, else the account's name, as libpq does.
    /// </summary>
    public static string? Username { get; set; }
    /// <summary>
    /// The password a <see cref="PgSettings"/> without one connects with. <c>null</c> by default: no password is filled
    /// in, so Npgsql and the tools take <c>PGPASSWORD</c>, else the password file (<c>.pgpass</c>), else none.
    /// </summary>
    public static string? Password { get; set; }
    /// <summary>
    /// Database to connect to for statements that cannot run from a connection to the database they affect
    /// (<c>CREATE DATABASE</c>, <c>DROP DATABASE</c>).
    /// </summary>
    public static string MaintenanceDatabase { get; set; } = "postgres";
}
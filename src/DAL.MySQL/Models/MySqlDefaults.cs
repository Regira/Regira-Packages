namespace Regira.DAL.MySQL.Models;

public static class MySqlDefaults
{
    public static string Host { get; set; } = "localhost";
    public static string Port { get; set; } = "3306";
    /// <summary>
    /// The user a <see cref="MySqlSettings"/> without one connects as. <c>null</c> by default: no user is filled in,
    /// so the connection string's own (none) reaches the server.
    /// </summary>
    public static string? Username { get; set; }
    /// <summary>The password a <see cref="MySqlSettings"/> without one connects with. <c>null</c> by default: none.</summary>
    public static string? Password { get; set; }
}
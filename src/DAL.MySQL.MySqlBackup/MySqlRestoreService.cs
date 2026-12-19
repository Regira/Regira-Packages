using MySqlConnector;
using Regira.DAL.Abstractions;
using Regira.IO.Abstractions;
using Regira.IO.Extensions;

namespace Regira.DAL.MySQL.MySqlBackup;

public class MySqlRestoreService(MySqlBackupOptions options) : IDbRestoreService
{
    public async Task Restore(IMemoryFile file)
    {
        await using var connection = new MySqlConnection(ConnectionString(options));
        await using var command = connection.CreateCommand();
        using var mySqlBackup = new MySqlConnector.MySqlBackup(command);

        await connection.OpenAsync();
        using var ms = file.GetStream();
        mySqlBackup.ImportFromStream(ms);
        await connection.CloseAsync();
    }

    /// <summary>
    /// The configured connection. The backup's statements run on it, so none of them may read a file of this machine
    /// (<c>LOAD DATA LOCAL INFILE</c>), whatever the configured connection allows.
    /// </summary>
    internal static string ConnectionString(MySqlBackupOptions options)
    {
        var connectionString = options.ConnectionString ?? options.DbSettings?.BuildConnectionString() ?? throw new ArgumentException("Connection data missing");
        return new MySqlConnectionStringBuilder(connectionString) { AllowLoadLocalInfile = false }.ConnectionString;
    }
}
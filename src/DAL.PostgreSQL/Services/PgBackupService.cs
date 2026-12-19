using Microsoft.Extensions.Logging;
using Regira.DAL.Abstractions;
using Regira.DAL.PostgreSQL.Core;
using Regira.IO.Abstractions;
using Regira.IO.Extensions;
using Regira.System.Abstractions;

namespace Regira.DAL.PostgreSQL.Services;

public class PgBackupService(PgOptions options, IProcessHelper processHelper, ILogger<PgBackupService>? logger = null) : IDbBackupService
{
    private readonly string _backupProcessPath = PgTools.DumpPath(options.ToolsDirectory);

    public async Task<IMemoryFile> Backup()
    {
        var targetPath = Path.GetTempFileName();
        try
        {
            return await CreateDump(targetPath);
        }
        finally
        {
            try
            {
                File.Delete(targetPath);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Could not delete temporary file {Path}", targetPath);
            }
        }
    }

    private async Task<IMemoryFile> CreateDump(string targetPath)
    {
        var settings = options.DbSettings ?? PgSettings.FromConnectionString(options.ConnectionString ?? throw new ArgumentException("Connection data missing"));
        DumpTo(processHelper, _backupProcessPath, settings, settings.DatabaseName, targetPath, options.BackupSchemas, logger);

        // read the dump into memory so the temporary file can be removed
        var bytes = await File.ReadAllBytesAsync(targetPath);
        return bytes.ToMemoryFile();
    }

    /// <summary>
    /// Runs <c>pg_dump</c> for <paramref name="database"/> into <paramref name="targetPath"/>, with the password in its
    /// environment. <see cref="BackupRestoreManager"/> backs up through it too.
    /// <para>
    /// With a host list, the dump is read from the server the application's own connection would reach: Npgsql picks
    /// it by the connection string's <c>Target Session Attributes</c> and <c>Load Balance Hosts</c>, and
    /// <c>pg_dump</c> is given that host and port alone.
    /// </para>
    /// </summary>
    internal static void DumpTo(IProcessHelper processHelper, string dumpPath, PgSettings settings, string? database, string targetPath,
        ICollection<string>? schemas, ILogger? logger)
    {
        // refused before any connection is made
        var environment = PgTools.Environment(settings);
        var server = PgTools.ResolveServer(settings, database);
        var args = PgTools.BackupArguments(server, database, targetPath, schemas);

        // holds no password
        logger?.LogDebug("Creating backup with {ProcessPath} {Arguments}", dumpPath, args);

        // capturing what pg_dump has to say: without it a failure reports an exit code and nothing else
        var output = processHelper.ExecuteFile(dumpPath, environment, waitForOutput: true, arguments: args);

        if (output.ExitCode != 0)
        {
            throw new Exception($"Backup failed (ExitCode {output.ExitCode}): {PgTools.Tail(output.Error)}");
        }
    }
}
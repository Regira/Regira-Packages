using DotNet.Testcontainers.Builders;
using Npgsql;
using NUnit.Framework;
using Regira.DAL.PostgreSQL.Core;
using Regira.DAL.PostgreSQL.Services;
using Regira.IO.Extensions;
using Testcontainers.PostgreSql;

namespace DAL.PostgreSQL.Testing;

/// <summary>
/// A backup or restore with a host list goes, every step of it, to the one server the connection string leads
/// Npgsql to. Two servers: a hot standby, listed first, and a primary; <c>Target Session Attributes=prefer-primary</c>
/// sends Npgsql to the primary, and libpq, which has no such setting, would take the first host that answers. The
/// tool is stubbed (<see cref="CapturingProcessHelper"/>); its restore connects where its arguments say, as
/// <c>pg_restore</c> does.
/// </summary>
/// <remarks>Gated like <see cref="PgDatabaseTests"/>.</remarks>
[TestFixture]
[Category("Containers")]
public class PgMultiHostTests
{
    private const string Database = "shop";
    private PostgreSqlContainer? _primary;
    private PostgreSqlContainer? _standby;
    private string _hosts = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable(PgDatabaseTests.EnvVar), PgDatabaseTests.EnableValue, StringComparison.OrdinalIgnoreCase))
        {
            Assert.Ignore($"Skipped: set {PgDatabaseTests.EnvVar}={PgDatabaseTests.EnableValue} to run container-backed tests.");
        }

        try
        {
            _primary = new PostgreSqlBuilder("postgres:16-alpine").Build();
            // a cluster restarted with standby.signal is a hot standby: read-only, in recovery, as Npgsql and libpq see it
            _standby = new PostgreSqlBuilder("postgres:16-alpine")
                .WithResourceMapping("#!/bin/sh\ntouch \"$PGDATA/standby.signal\"\n"u8.ToArray(), "/docker-entrypoint-initdb.d/standby.sh")
                .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("ready to accept read-only connections"))
                .Build();
            await Task.WhenAll(_primary.StartAsync(), _standby.StartAsync());
        }
        catch (Exception ex)
        {
            Assert.Ignore($"PostgreSQL containers could not start (Docker unavailable?): {ex.Message}");
        }

        _hosts = $"{_standby!.Hostname}:{_standby.GetMappedPublicPort(5432)},{_primary!.Hostname}:{_primary.GetMappedPublicPort(5432)}";
        await using var cn = await Open(_primary, "postgres");
        await Execute(cn, $"CREATE DATABASE {Database}");
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        NpgsqlConnection.ClearAllPools();
        if (_primary != null)
        {
            await _primary.DisposeAsync();
        }
        if (_standby != null)
        {
            await _standby.DisposeAsync();
        }
    }

    [Test]
    public async Task An_Overwrite_Restore_Goes_Where_The_Connection_Went()
    {
        await using (var db = await Open(_primary!, Database))
        {
            await Execute(db, "DROP TABLE IF EXISTS precious; DROP TABLE IF EXISTS restored; CREATE TABLE precious (id int); INSERT INTO precious VALUES (1), (2), (3);");
        }
        var processHelper = new CapturingProcessHelper { RestoreToServer = true };
        var service = new PgRestoreService(new PgOptions { DbSettings = Settings(), ToolsDirectory = Path.GetTempPath(), Overwrite = true }, processHelper);

        await service.Restore("PGDMP"u8.ToArray().ToMemoryFile());

        NpgsqlConnection.ClearAllPools();
        await using var restored = await Open(_primary!, Database);
        Assert.Multiple(() =>
        {
            Assert.That(processHelper.Arguments, Does.Contain($"--port \"{_primary!.GetMappedPublicPort(5432)}\""));
            Assert.That(processHelper.Arguments, Does.Not.Contain(","));
        });
        Assert.That(await Scalar(restored, "SELECT count(*) FROM restored"), Is.EqualTo(1));
    }

    [Test]
    public async Task A_Backup_Reads_From_The_Server_The_Application_Would_Use()
    {
        var processHelper = new CapturingProcessHelper();

        await new PgBackupService(new PgOptions { DbSettings = Settings(), ToolsDirectory = Path.GetTempPath() }, processHelper).Backup();

        Assert.That(processHelper.Arguments, Does.Contain($"--host \"{_primary!.Hostname}\" --port \"{_primary.GetMappedPublicPort(5432)}\""));
    }

    [Test]
    public void The_Manager_Backs_Up_From_The_Same_Server()
    {
        var processHelper = new CapturingProcessHelper();
        var target = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.backup");
        try
        {
            new BackupRestoreManager(processHelper, new PgOptions { ToolsDirectory = Path.GetTempPath() }).Backup(Settings(), Database, target);
        }
        finally
        {
            File.Delete(target);
        }

        Assert.That(processHelper.Arguments, Does.Contain($"--port \"{_primary!.GetMappedPublicPort(5432)}\""));
    }

    private PgSettings Settings()
        => PgSettings.FromConnectionString($"Host={_hosts};Database={Database};Username=postgres;Password=postgres;Target Session Attributes=prefer-primary;Timeout=5");

    private static async Task<NpgsqlConnection> Open(PostgreSqlContainer container, string database)
    {
        var cn = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Database = database, Pooling = false }.ConnectionString);
        await cn.OpenAsync();
        return cn;
    }

    private static async Task Execute(NpgsqlConnection cn, string sql)
    {
        await using var command = new NpgsqlCommand(sql, cn);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> Scalar(NpgsqlConnection cn, string sql)
    {
        await using var command = new NpgsqlCommand(sql, cn);
        return (long)(await command.ExecuteScalarAsync())!;
    }
}

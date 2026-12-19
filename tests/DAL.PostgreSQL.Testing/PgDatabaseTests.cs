using Npgsql;
using NUnit.Framework;
using Regira.DAL.PostgreSQL.Core;
using Regira.DAL.PostgreSQL.Services;
using Regira.IO.Abstractions;
using Regira.IO.Extensions;
using Regira.System.Abstractions;
using Testcontainers.PostgreSql;

namespace DAL.PostgreSQL.Testing;

/// <summary>
/// Runs the database operations <see cref="PgRestoreService"/> performs against a real PostgreSQL server:
/// looking a database up, creating it, dropping it, and the preparation <see cref="PgRestoreService.Restore"/>
/// does before handing the backup to <c>pg_restore</c>. The tool itself is stubbed
/// (<see cref="CapturingProcessHelper"/>), so no PostgreSQL client binaries are needed on the host.
/// </summary>
/// <remarks>
/// Gated like <c>tests\Entities.Providers.Testing</c>: the fixture is skipped unless
/// <c>REGIRA_PROVIDER_TESTS=containers</c> is set, and skips rather than fails when Docker is unavailable.
/// </remarks>
[TestFixture]
[Category("Containers")]
public class PgDatabaseTests
{
    public const string EnvVar = "REGIRA_PROVIDER_TESTS";
    public const string EnableValue = "containers";

    // Database names as the package's guides write them: a hyphen needs a quoted identifier, and so does
    // anything that is not lower case.
    private const string HyphenatedDb = "staging-db";
    private const string MixedCaseDb = "Staging_Db";

    // Opt-in container reuse: with REGIRA_CONTAINER_REUSE=1 the container is left running between runs,
    // so a repeat run attaches to it instead of starting a fresh one. It also needs
    // testcontainers.reuse.enable=true in ~/.testcontainers.properties. Off by default, because a reused
    // container carries its previous state into the next run. See CONTRIBUTING.md.
    private static bool ReuseContainers => Environment.GetEnvironmentVariable("REGIRA_CONTAINER_REUSE") == "1";

    private PostgreSqlContainer? _container;
    private PgSettings _server = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable(EnvVar), EnableValue, StringComparison.OrdinalIgnoreCase))
        {
            Assert.Ignore($"Skipped: set {EnvVar}={EnableValue} to run container-backed tests.");
        }

        try
        {
            _container = new PostgreSqlBuilder("postgres:16-alpine").WithReuse(ReuseContainers).Build();
            await _container.StartAsync();
        }
        catch (Exception ex)
        {
            Assert.Ignore($"PostgreSQL container could not start (Docker unavailable?): {ex.Message}");
        }

        var cn = new NpgsqlConnectionStringBuilder(_container!.GetConnectionString());
        _server = new PgSettings(cn.Host, cn.Database, cn.Username, cn.Password, cn.Port.ToString());
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        if (_container != null)
        {
            await _container.DisposeAsync();
        }
    }

    [TearDown]
    public async Task TearDown()
    {
        if (_container == null)
        {
            return;
        }

        await using var cn = await OpenServerConnection();
        var service = CreateService(HyphenatedDb);
        await Execute(cn, "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = 'staging-db' AND pid <> pg_backend_pid();");
        await service.Drop(cn, HyphenatedDb);
        await service.Drop(cn, MixedCaseDb);
        foreach (var staging in await StagingDatabases(cn))
        {
            await Execute(cn, $"DROP DATABASE \"{staging}\" WITH (FORCE);");
        }
        // a pooled session of a dropped role would outlive it and fail the next test that creates the role again
        NpgsqlConnection.ClearAllPools();
        await Execute(cn, $"DROP ROLE IF EXISTS {Restorer};");
    }


    [Test]
    public async Task Exists_is_false_for_an_unknown_database()
    {
        await using var cn = await OpenServerConnection();

        Assert.That(await CreateService(HyphenatedDb).Exists(cn, HyphenatedDb), Is.False);
    }

    [Test]
    public async Task Create_accepts_a_hyphenated_name()
    {
        await using var cn = await OpenServerConnection();
        var service = CreateService(HyphenatedDb);

        await service.Create(cn, HyphenatedDb);

        Assert.That(await service.Exists(cn, HyphenatedDb), Is.True);
    }

    [Test]
    public async Task Create_preserves_the_case_of_the_name()
    {
        await using var cn = await OpenServerConnection();
        var service = CreateService(MixedCaseDb);

        await service.Create(cn, MixedCaseDb);

        var exactExists = await service.Exists(cn, MixedCaseDb);
        var loweredExists = await service.Exists(cn, MixedCaseDb.ToLowerInvariant());

        Assert.Multiple(() =>
        {
            Assert.That(exactExists, Is.True);
            // an unquoted CREATE DATABASE would have folded the name to lower case
            Assert.That(loweredExists, Is.False);
        });
    }

    [Test]
    public async Task Drop_removes_the_database()
    {
        await using var cn = await OpenServerConnection();
        var service = CreateService(HyphenatedDb);
        await service.Create(cn, HyphenatedDb);

        await service.Drop(cn, HyphenatedDb);

        Assert.That(await service.Exists(cn, HyphenatedDb), Is.False);
    }

    [Test]
    public async Task Drop_ignores_a_database_that_is_not_there()
    {
        await using var cn = await OpenServerConnection();

        await Assert.DoesNotThrowAsync(() => CreateService(HyphenatedDb).Drop(cn, HyphenatedDb));
    }


    [Test]
    public async Task Restore_creates_the_target_database()
    {
        await CreateService(HyphenatedDb, new CapturingProcessHelper()).Restore(Backup());

        await using var cn = await OpenServerConnection();
        Assert.That(await CreateService(HyphenatedDb).Exists(cn, HyphenatedDb), Is.True);
    }

    [Test]
    public async Task Restore_fails_on_an_existing_database_without_overwrite()
    {
        await using var cn = await OpenServerConnection();
        await CreateService(HyphenatedDb).Create(cn, HyphenatedDb);

        var ex = await Assert.ThrowsAsync<Exception>(() => CreateService(HyphenatedDb, new CapturingProcessHelper()).Restore(Backup()));

        Assert.That(ex!.Message, Does.Contain(HyphenatedDb));
    }

    [Test]
    public async Task Restore_with_overwrite_recreates_an_existing_database()
    {
        await using var cn = await OpenServerConnection();
        await CreateService(HyphenatedDb).Create(cn, HyphenatedDb);

        await CreateService(HyphenatedDb, new CapturingProcessHelper(), overwrite: true).Restore(Backup());

        Assert.That(await CreateService(HyphenatedDb).Exists(cn, HyphenatedDb), Is.True);
    }

    [Test]
    public async Task Restore_with_overwrite_ends_the_sessions_on_the_target()
    {
        await using (var cn = await OpenServerConnection())
        {
            await CreateService(HyphenatedDb).Create(cn, HyphenatedDb);
        }
        // an app restoring its own database: one of its sessions is in use, another sits idle in its pool
        var appConnectionString = new PgSettings(_server.Host, HyphenatedDb, _server.Username, _server.Password, _server.Port).BuildConnectionString();
        await using (var idle = new NpgsqlConnection(appConnectionString))
        {
            await idle.OpenAsync();
        }
        object? result;
        await using (var busy = new NpgsqlConnection(appConnectionString))
        {
            await busy.OpenAsync();

            await CreateService(HyphenatedDb, new CapturingProcessHelper(), overwrite: true).Restore(Backup());
        }
        // the app's next query gets a live session on the restored database, not one the server has closed
        await using (var after = new NpgsqlConnection(appConnectionString))
        {
            await after.OpenAsync();
            await using var command = new NpgsqlCommand("SELECT 1", after);
            result = await command.ExecuteScalarAsync();
        }
        // TearDown's Drop ends no session, so leave none behind
        NpgsqlConnection.ClearAllPools();

        Assert.That(result, Is.EqualTo(1));
    }

    [Test]
    public async Task Restore_with_overwrite_leaves_the_database_alone_when_the_role_may_not_create_one()
    {
        // an owner may drop its own database, but without CREATEDB it cannot create it again
        const string owner = "restore_owner";
        const string ownerPassword = "owner-pass";
        await using (var cn = await OpenServerConnection())
        {
            await Execute(cn, $"DROP ROLE IF EXISTS {owner}; CREATE ROLE {owner} LOGIN PASSWORD '{ownerPassword}' NOCREATEDB;");
            await Execute(cn, $"CREATE DATABASE \"{HyphenatedDb}\" OWNER {owner};");
        }
        var service = new PgRestoreService(
            new PgOptions
            {
                DbSettings = new PgSettings(_server.Host, HyphenatedDb, owner, ownerPassword, _server.Port),
                ToolsDirectory = Path.GetTempPath(),
                Overwrite = true
            },
            new CapturingProcessHelper()
        );

        var ex = await Assert.ThrowsAsync<Exception>(() => service.Restore(Backup()));

        await using var check = await OpenServerConnection();
        var exists = await CreateService(HyphenatedDb).Exists(check, HyphenatedDb);
        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Does.Contain("CREATEDB"));
            Assert.That(exists, Is.True, "the database was dropped although it could not be created again");
        });
    }

    // a setting pg_restore cannot take is refused before the target is touched: its table is still there
    [Test]
    public async Task Restore_with_overwrite_leaves_the_database_alone_when_a_setting_is_refused()
    {
        await using (var cn = await OpenServerConnection())
        {
            await CreateService(HyphenatedDb).Create(cn, HyphenatedDb);
        }
        var target = new NpgsqlConnectionStringBuilder(_server.BuildConnectionString()) { Database = HyphenatedDb };
        await using (var cn = new NpgsqlConnection(target.ConnectionString))
        {
            await cn.OpenAsync();
            await Execute(cn, "CREATE TABLE precious (id int); INSERT INTO precious VALUES (1), (2), (3);");
        }
        NpgsqlConnection.ClearAllPools();
        var settings = PgSettings.FromConnectionString(_server.BuildConnectionString() + ";Check Certificate Revocation=true");
        settings.DatabaseName = HyphenatedDb;
        var service = new PgRestoreService(new PgOptions { DbSettings = settings, ToolsDirectory = Path.GetTempPath(), Overwrite = true }, new CapturingProcessHelper());

        await Assert.ThrowsAsync<NotSupportedException>(() => service.Restore(Backup()));

        await using var check = new NpgsqlConnection(target.ConnectionString);
        await check.OpenAsync();
        await using var count = new NpgsqlCommand("SELECT count(*) FROM precious", check);
        Assert.That(await count.ExecuteScalarAsync(), Is.EqualTo(3L));
        await check.CloseAsync();
        NpgsqlConnection.ClearAllPools();
    }

    [Test]
    public async Task Restore_hands_the_tool_a_closed_complete_file_and_removes_it_afterwards()
    {
        var contents = new byte[] { 1, 2, 3, 4, 5 };
        var processHelper = new CapturingProcessHelper();

        await CreateService(HyphenatedDb, processHelper).Restore(contents.ToMemoryFile());

        Assert.Multiple(() =>
        {
            // read by the stub while the "tool" was running: an unflushed or still-open file fails here
            Assert.That(processHelper.SourceBytes, Is.EqualTo(contents));
            Assert.That(File.Exists(processHelper.SourcePath!), Is.False, "temporary backup file was left behind");
        });
    }


    [Test]
    public async Task Restore_leaves_the_database_alone_when_the_backup_cannot_be_read()
    {
        await using var cn = await OpenServerConnection();
        await CreateService(HyphenatedDb).Create(cn, HyphenatedDb);
        // stands in for a corrupt or truncated archive: `pg_restore --list` cannot read it
        var processHelper = new CapturingProcessHelper { ListExitCode = 1 };

        await Assert.ThrowsAsync<Exception>(() => CreateService(HyphenatedDb, processHelper, overwrite: true).Restore(Backup()));

        // the database the backup was meant to replace is still there
        Assert.That(await CreateService(HyphenatedDb).Exists(cn, HyphenatedDb), Is.True);
    }

    // the backup is restored into a database of its own, which replaces the target only once pg_restore succeeded
    [Test]
    public async Task A_failed_overwrite_restore_leaves_the_database_and_its_data_as_they_were()
    {
        await using var cn = await OpenServerConnection();
        await CreateService(HyphenatedDb).Create(cn, HyphenatedDb);
        await Fill(HyphenatedDb);
        var processHelper = new CapturingProcessHelper { RestoreExitCode = 1 };

        await Assert.ThrowsAsync<Exception>(() => CreateService(HyphenatedDb, processHelper, overwrite: true).Restore(Backup()));

        var rows = await Count(HyphenatedDb, "precious");
        var staging = await StagingDatabases(cn);
        Assert.Multiple(() =>
        {
            Assert.That(rows, Is.EqualTo(3));
            Assert.That(staging, Is.Empty, "the staging database of the failed restore was left behind");
        });
    }

    [Test]
    public async Task An_overwrite_restore_replaces_the_database_with_the_restored_one()
    {
        await using var cn = await OpenServerConnection();
        await CreateService(HyphenatedDb).Create(cn, HyphenatedDb);
        await Fill(HyphenatedDb);

        await CreateService(HyphenatedDb, new CapturingProcessHelper { RestoreToServer = true }, overwrite: true).Restore(Backup());

        var restored = await Count(HyphenatedDb, "restored");
        var earlier = await TableExists(HyphenatedDb, "precious");
        var staging = await StagingDatabases(cn);
        Assert.Multiple(() =>
        {
            Assert.That(restored, Is.EqualTo(1));
            Assert.That(earlier, Is.False);
            Assert.That(staging, Is.Empty);
        });
    }

    [Test]
    public async Task A_failed_restore_of_a_new_database_leaves_nothing_behind()
    {
        await using var cn = await OpenServerConnection();

        await Assert.ThrowsAsync<Exception>(() => CreateService(HyphenatedDb, new CapturingProcessHelper { RestoreExitCode = 1 }).Restore(Backup()));

        var exists = await CreateService(HyphenatedDb).Exists(cn, HyphenatedDb);
        var staging = await StagingDatabases(cn);
        Assert.Multiple(() =>
        {
            Assert.That(exists, Is.False);
            Assert.That(staging, Is.Empty);
        });
    }

    [Test]
    public async Task Restore_passes_the_password_through_the_environment()
    {
        var processHelper = new CapturingProcessHelper();

        await CreateService(HyphenatedDb, processHelper).Restore(Backup());

        var environment = processHelper.EnvironmentVariables;
        Assert.That(environment, Is.Not.Null);
        Assert.That(environment!["PGPASSWORD"], Is.EqualTo(_server.Password));
    }

    [Test]
    public async Task Restore_runs_inside_an_ambient_transaction()
    {
        // CREATE DATABASE refuses to run inside a transaction, so the service must not join the caller's
        using (new System.Transactions.TransactionScope(System.Transactions.TransactionScopeAsyncFlowOption.Enabled))
        {
            await CreateService(HyphenatedDb, new CapturingProcessHelper()).Restore(Backup());
            // not completed: anything that joined the transaction is rolled back
        }

        await using var cn = await OpenServerConnection();
        Assert.That(await CreateService(HyphenatedDb).Exists(cn, HyphenatedDb), Is.True);
    }

    [Test]
    public async Task The_manager_restores_as_the_service_does()
    {
        var contents = new byte[] { 1, 2, 3, 4, 5 };
        var processHelper = new CapturingProcessHelper();
        var manager = new BackupRestoreManager(processHelper, new PgOptions { ToolsDirectory = Path.GetTempPath() });
        var sourcePath = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(sourcePath, contents);
            await manager.Restore(_server, HyphenatedDb, sourcePath);
        }
        finally
        {
            File.Delete(sourcePath);
        }

        await using var cn = await OpenServerConnection();
        var exists = await CreateService(HyphenatedDb).Exists(cn, HyphenatedDb);
        Assert.Multiple(() =>
        {
            Assert.That(exists, Is.True);
            Assert.That(Path.GetFileNameWithoutExtension(processHelper.FileName), Is.EqualTo("pg_restore"));
            Assert.That(processHelper.SourceBytes, Is.EqualTo(contents));
            Assert.That(processHelper.EnvironmentVariables!["PGPASSWORD"], Is.EqualTo(_server.Password));
        });
    }

    // --- a role that may restore some databases but not this one ---

    private const string Restorer = "restorer";
    private const string RestorerPassword = "restorer-pass";

    // CREATEDB and nothing else: no superuser, no grant on a tablespace
    private async Task CreateRestorer(NpgsqlConnection cn)
        => await Execute(cn, $"DROP ROLE IF EXISTS {Restorer}; CREATE ROLE {Restorer} LOGIN PASSWORD '{RestorerPassword}' CREATEDB;");

    private PgRestoreService CreateRestorerService(IProcessHelper processHelper)
        => new(
            new PgOptions
            {
                DbSettings = new PgSettings(_server.Host, HyphenatedDb, Restorer, RestorerPassword, _server.Port),
                ToolsDirectory = Path.GetTempPath(),
                Overwrite = true
            },
            processHelper
        );

    [Test]
    public async Task A_role_with_only_CREATEDB_restores_a_database_it_owns()
    {
        await using var cn = await OpenServerConnection();
        await CreateRestorer(cn);
        await Execute(cn, $"CREATE DATABASE \"{HyphenatedDb}\" OWNER {Restorer};");

        await CreateRestorerService(new CapturingProcessHelper()).Restore(Backup());

        Assert.That(await StagingDatabases(cn), Is.Empty);
        Assert.That(await CreateService(HyphenatedDb).Exists(cn, HyphenatedDb), Is.True);
    }

    [Test]
    public async Task Overwriting_a_database_of_another_owner_is_refused_before_anything_is_created()
    {
        await using var cn = await OpenServerConnection();
        await CreateRestorer(cn);
        await CreateService(HyphenatedDb).Create(cn, HyphenatedDb);   // owned by the superuser
        await Fill(HyphenatedDb);
        var processHelper = new CapturingProcessHelper();

        var ex = await Assert.ThrowsAsync<Exception>(() => CreateRestorerService(processHelper).Restore(Backup()));

        var staging = await StagingDatabases(cn);
        var rows = await Count(HyphenatedDb, "precious");
        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Does.Contain("owner"));
            Assert.That(staging, Is.Empty);
            Assert.That(rows, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task A_session_this_role_may_not_end_is_refused_before_anything_is_created()
    {
        await using var cn = await OpenServerConnection();
        await CreateRestorer(cn);
        await Execute(cn, $"CREATE DATABASE \"{HyphenatedDb}\" OWNER {Restorer};");
        await using var held = await OpenDatabase(HyphenatedDb);   // the superuser's session

        var ex = await Assert.ThrowsAsync<Exception>(() => CreateRestorerService(new CapturingProcessHelper()).Restore(Backup()));

        var staging = await StagingDatabases(cn);
        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Does.Contain("session"));
            Assert.That(staging, Is.Empty);
            Assert.That(held.State, Is.EqualTo(System.Data.ConnectionState.Open));
        });
        await held.CloseAsync();
    }

    [Test]
    public async Task A_target_that_cannot_be_dropped_leaves_no_staging_database()
    {
        await using var cn = await OpenServerConnection();
        await CreateRestorer(cn);
        await Execute(cn, $"CREATE DATABASE \"{HyphenatedDb}\" OWNER {Restorer};");
        NpgsqlConnection? held = null;
        // the session opens after the checks, while pg_restore runs
        var processHelper = new CapturingProcessHelper { DuringRestore = () => held = OpenDatabase(HyphenatedDb).GetAwaiter().GetResult() };

        try
        {
            Assert.That(() => CreateRestorerService(processHelper).Restore(Backup()), Throws.Exception);

            Assert.That(await StagingDatabases(cn), Is.Empty);
            Assert.That(await CreateService(HyphenatedDb).Exists(cn, HyphenatedDb), Is.True);
        }
        finally
        {
            if (held != null) await held.DisposeAsync();
        }
    }

    private static IMemoryFile Backup() => new byte[] { 1, 2, 3, 4, 5 }.ToMemoryFile();

    private PgRestoreService CreateService(string targetDb, IProcessHelper? processHelper = null, bool overwrite = false)
        => new(
            new PgOptions
            {
                DbSettings = new PgSettings(_server.Host, targetDb, _server.Username, _server.Password, _server.Port),
                ToolsDirectory = Path.GetTempPath(),
                Overwrite = overwrite
            },
            processHelper ?? new CapturingProcessHelper()
        );

    private static async Task Execute(NpgsqlConnection cn, string sql)
    {
        await using var command = new NpgsqlCommand(sql, cn);
        await command.ExecuteNonQueryAsync();
    }

    private async Task Fill(string database)
    {
        await using var db = await OpenDatabase(database);
        await Execute(db, "CREATE TABLE precious (id int); INSERT INTO precious VALUES (1), (2), (3);");
    }

    private async Task<long> Count(string database, string table)
    {
        await using var db = await OpenDatabase(database);
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM {table}", db);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<bool> TableExists(string database, string table)
    {
        await using var db = await OpenDatabase(database);
        await using var command = new NpgsqlCommand("SELECT to_regclass(@table) IS NOT NULL", db);
        command.Parameters.AddWithValue("table", table);
        return (bool)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<List<string>> StagingDatabases(NpgsqlConnection cn)
    {
        await using var command = new NpgsqlCommand(@"SELECT datname FROM pg_database WHERE datname LIKE 'regira\_restore\_%'", cn);
        await using var reader = await command.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync())
        {
            names.Add(reader.GetString(0));
        }
        return names;
    }

    // unpooled: a pooled session would keep the database from being dropped in TearDown
    private async Task<NpgsqlConnection> OpenDatabase(string database)
    {
        var settings = new PgSettings(_server.Host, database, _server.Username, _server.Password, _server.Port);
        var cn = new NpgsqlConnection(settings.BuildConnectionString(new KeyValuePair<string, string>("Pooling", "false")));
        await cn.OpenAsync();
        return cn;
    }

    private async Task<NpgsqlConnection> OpenServerConnection()
    {
        var cn = new NpgsqlConnection(_server.BuildConnectionString());
        await cn.OpenAsync();
        return cn;
    }
}

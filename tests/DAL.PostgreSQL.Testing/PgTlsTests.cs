using System.Text.Json;
using Npgsql;
using NUnit.Framework;
using Regira.DAL.PostgreSQL.Core;
using Regira.DAL.PostgreSQL.Services;
using Regira.IO.Extensions;

namespace DAL.PostgreSQL.Testing;

/// <summary>
/// A backup or restore is as protected as the connection string its settings were read from: every key survives
/// <see cref="PgSettings"/>, and <c>pg_dump</c> and <c>pg_restore</c> are told what protects and targets the
/// connection through libpq's environment, and nothing the host's environment says besides. No server and no client
/// binaries are needed.
/// </summary>
/// <remarks>
/// Each test starts from an environment without <c>PG…</c> variables and with a user profile folder of its own, so
/// what this machine has set does not decide the outcome.
/// </remarks>
[TestFixture]
[NonParallelizable]
public class PgTlsTests
{
    private const string Source = "Host=db1;Port=5433;Database=shop;Username=app;Password=pw;" +
                                  "SSL Mode=VerifyFull;Root Certificate=/certs/ca.pem;SSL Certificate=/certs/client.crt;SSL Key=/certs/client.key;" +
                                  "Target Session Attributes=primary;Options=-c statement_timeout=0;Search Path=sales;Timeout=5;" +
                                  "Kerberos Service Name=pg;Channel Binding=Require;GSS Encryption Mode=Disable;Application Name=backup";

    // every variable libpq documents (https://www.postgresql.org/docs/current/libpq-envars.html), up to PostgreSQL 18
    private static readonly string[] LibpqVariables =
    [
        "PGHOST", "PGHOSTADDR", "PGPORT", "PGDATABASE", "PGUSER", "PGPASSWORD", "PGPASSFILE", "PGREQUIREAUTH", "PGCHANNELBINDING",
        "PGSERVICE", "PGSERVICEFILE", "PGSYSCONFDIR", "PGOPTIONS", "PGAPPNAME", "PGSSLMODE", "PGREQUIRESSL", "PGSSLNEGOTIATION",
        "PGSSLCOMPRESSION", "PGSSLCERT", "PGSSLKEY", "PGSSLCERTMODE", "PGSSLROOTCERT", "PGSSLCRL", "PGSSLCRLDIR", "PGREQUIREPEER",
        "PGSSLMINPROTOCOLVERSION", "PGSSLMAXPROTOCOLVERSION", "PGMINPROTOCOLVERSION", "PGMAXPROTOCOLVERSION", "PGGSSENCMODE",
        "PGKRBSRVNAME", "PGGSSLIB", "PGGSSDELEGATION", "PGCONNECT_TIMEOUT", "PGCLIENTENCODING", "PGTARGETSESSIONATTRS",
        "PGLOADBALANCEHOSTS", "PGDATESTYLE", "PGTZ", "PGGEQO", "PGLOCALEDIR", "PGOAUTHDEBUG"
    ];

    private readonly Dictionary<string, string?> _saved = new(StringComparer.OrdinalIgnoreCase);
    private string _profile = null!;

    [SetUp]
    public void IsolateTheEnvironment()
    {
        _profile = Directory.CreateTempSubdirectory("pg-profile-").FullName;
        foreach (var name in Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(n => n.StartsWith("PG", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            Set(name, null);
        }
        Set("APPDATA", _profile);
        Set("HOME", _profile);
    }
    [TearDown]
    public void RestoreTheEnvironment()
    {
        foreach (var (name, value) in _saved)
        {
            Environment.SetEnvironmentVariable(name, value);
        }
        _saved.Clear();
        Directory.Delete(_profile, true);
    }
    private void Set(string name, string? value)
    {
        _saved.TryAdd(name, Environment.GetEnvironmentVariable(name));
        Environment.SetEnvironmentVariable(name, value);
    }

    [Test]
    public void Every_Key_Survives_The_Round_Trip()
    {
        var source = new NpgsqlConnectionStringBuilder(Source);
        var built = new NpgsqlConnectionStringBuilder(PgSettings.FromConnectionString(Source).BuildConnectionString());

        Assert.Multiple(() =>
        {
            foreach (var key in new[] { "SSL Mode", "Root Certificate", "SSL Certificate", "SSL Key", "Target Session Attributes", "Options",
                         "Search Path", "Timeout", "Kerberos Service Name", "Channel Binding", "GSS Encryption Mode", "Application Name", "Host", "Port", "Database" })
            {
                Assert.That(built[key], Is.EqualTo(source[key]), key);
            }
        });
    }

    // the driver reads keys in order, the last one written winning, under any of its spellings
    [TestCase("Host=h;Database=d;SSL Mode=VerifyFull;sslmode=Disable;SSL Mode=VerifyFull")]
    [TestCase("Host=h;Database=d;sslmode=Disable;SSL Mode=Require")]
    [TestCase("Host=h;Database=d;SSL Mode=Require;Root Certificate=/a.pem;RootCertificate=/b.pem;Root Certificate=/a.pem")]
    [TestCase("Host=h;Database=d;Server=other;Port=1;port=2")]
    [TestCase("Host=h;Database=d;Username=a;User Name=b;Password=x;pwd=y")]
    public void A_Key_Written_Twice_Ends_With_The_Value_The_Driver_Uses(string connectionString)
    {
        var driver = new NpgsqlConnectionStringBuilder(connectionString);
        var built = new NpgsqlConnectionStringBuilder(PgSettings.FromConnectionString(connectionString).BuildConnectionString());

        Assert.Multiple(() =>
        {
            foreach (string key in driver.Keys)
            {
                Assert.That(built[key], Is.EqualTo(driver[key]), key);
            }
        });
    }

    [Test]
    public async Task A_Repeated_Ssl_Mode_Reaches_The_Tool_As_The_Driver_Reads_It()
    {
        var processHelper = new CapturingProcessHelper();

        await Backup(PgSettings.FromConnectionString("Host=h;Database=d;SSL Mode=VerifyFull;sslmode=Disable;SSL Mode=VerifyFull;Root Certificate=/ca.pem"), processHelper);

        Assert.That(processHelper.EnvironmentVariables!["PGSSLMODE"], Is.EqualTo("verify-full"));
    }

    [Test]
    public void A_Socket_Directory_Survives_As_The_Host()
        => Assert.That(new NpgsqlConnectionStringBuilder(PgSettings.FromConnectionString("Host=/var/run/postgresql;Database=shop;SSL Mode=Disable").BuildConnectionString()).Host,
            Is.EqualTo("/var/run/postgresql"));

    [Test]
    public void Settings_Built_By_Hand_Take_Options()
    {
        var settings = new PgSettings("db1", "shop") { ConnectionOptions = { ["SSL Mode"] = "VerifyFull" } };

        Assert.That(new NpgsqlConnectionStringBuilder(settings.BuildConnectionString()).SslMode, Is.EqualTo(SslMode.VerifyFull));
    }

    // the properties decide where the connection goes and as whom; an option naming the same with another value is
    // a setting the connection would silently not have
    [TestCase("Port", "6666")]
    [TestCase("Host", "elsewhere")]
    [TestCase("Server", "elsewhere")]
    [TestCase("Database", "nightly")]
    [TestCase("Username", "admin")]
    [TestCase("Password", "hunter2")]
    public void An_Option_Naming_What_A_Property_Holds_With_Another_Value_Throws(string key, string value)
    {
        var settings = new PgSettings("good", "shop", "app", "pw") { ConnectionOptions = { [key] = value } };

        var ex = Assert.Throws<ArgumentException>(() => settings.BuildConnectionString());

        Assert.That(ex!.Message, Does.Contain(key).And.Not.Contain(value));
    }

    [TestCase("Port", "5432")]
    [TestCase("Host", "good")]
    [TestCase("Server", "good")]
    [TestCase("Database", "shop")]
    [TestCase("Username", "app")]
    [TestCase("Password", "pw")]
    public void An_Option_Naming_What_A_Property_Holds_With_The_Same_Value_Is_Accepted(string key, string value)
    {
        var settings = new PgSettings("good", "shop", "app", "pw") { ConnectionOptions = { [key] = value } };

        var built = new NpgsqlConnectionStringBuilder(settings.BuildConnectionString());

        Assert.Multiple(() =>
        {
            Assert.That(built.Host, Is.EqualTo("good"));
            Assert.That(built.Port, Is.EqualTo(5432));
            Assert.That(built.Database, Is.EqualTo("shop"));
            Assert.That(built.Username, Is.EqualTo("app"));
            Assert.That(built.Password, Is.EqualTo("pw"));
        });
    }

    [Test]
    public void The_Options_Survive_A_Json_Round_Trip()
    {
        var settings = PgSettings.FromConnectionString("Host=h;Database=d;SSL Mode=VerifyFull;Root Certificate=/ca.pem");

        var copy = JsonSerializer.Deserialize<PgSettings>(JsonSerializer.Serialize(settings))!;

        Assert.That(new NpgsqlConnectionStringBuilder(copy.BuildConnectionString()).SslMode, Is.EqualTo(SslMode.VerifyFull));
        Assert.That(copy.ConnectionOptions["Root Certificate"], Is.EqualTo("/ca.pem"));
    }

    [Test]
    public async Task Pg_Dump_Is_Told_What_Protects_And_Targets_The_Connection()
    {
        var processHelper = new CapturingProcessHelper();

        await Backup(PgSettings.FromConnectionString(Source), processHelper);

        Assert.That(Set(processHelper), Is.EquivalentTo(new Dictionary<string, string>
        {
            ["PGPASSWORD"] = "pw",
            ["PGSSLMODE"] = "verify-full",
            ["PGSSLROOTCERT"] = "/certs/ca.pem",
            ["PGSSLCERT"] = "/certs/client.crt",
            ["PGSSLKEY"] = "/certs/client.key",
            ["PGTARGETSESSIONATTRS"] = "primary",
            ["PGCONNECT_TIMEOUT"] = "5",
            ["PGKRBSRVNAME"] = "pg",
            ["PGCHANNELBINDING"] = "require",
            ["PGGSSENCMODE"] = "disable"
        }));
    }

    [TestCase("Disable", "disable")]
    [TestCase("Allow", "allow")]
    [TestCase("Prefer", "prefer")]
    [TestCase("Require", "require")]
    [TestCase("VerifyCA;Root Certificate=/ca.pem", "verify-ca")]
    [TestCase("VerifyFull;Root Certificate=/ca.pem", "verify-full")]
    [TestCase("5;Root Certificate=/ca.pem", "verify-full")]
    public async Task Each_Ssl_Mode_Reaches_The_Tool_As_Libpq_Spells_It(string sslMode, string expected)
    {
        var processHelper = new CapturingProcessHelper();

        await Backup(PgSettings.FromConnectionString($"Host=db1;Database=shop;SSL Mode={sslMode}"), processHelper);

        Assert.That(processHelper.EnvironmentVariables!["PGSSLMODE"], Is.EqualTo(expected));
    }

    // Npgsql's root for VerifyFull: Root Certificate, else PGSSLROOTCERT, else root.crt in the profile, else the system's
    [Test]
    public async Task VerifyFull_Without_Any_Root_Certificate_Uses_The_Systems_Roots()
    {
        var processHelper = new CapturingProcessHelper();

        await Backup(PgSettings.FromConnectionString("Host=db1;Database=shop;SSL Mode=VerifyFull"), processHelper);

        Assert.That(processHelper.EnvironmentVariables!["PGSSLROOTCERT"], Is.EqualTo("system"));
    }

    [Test]
    public async Task VerifyFull_Trusts_The_Root_Certificate_Named_In_The_Environment_As_Npgsql_Does()
    {
        Set("PGSSLROOTCERT", "/etc/company-ca.pem");
        var processHelper = new CapturingProcessHelper();

        await Backup(PgSettings.FromConnectionString("Host=db1;Database=shop;SSL Mode=VerifyFull"), processHelper);

        Assert.That(processHelper.ChildEnvironment!["PGSSLROOTCERT"], Is.EqualTo("/etc/company-ca.pem"));
    }

    [TestCase("VerifyFull")]
    [TestCase("VerifyCA")]
    public async Task A_Verifying_Mode_Trusts_The_Root_Certificate_In_The_Profile_As_Npgsql_Does(string sslMode)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_profile, OperatingSystem.IsWindows() ? "postgresql" : ".postgresql")).FullName;
        var root = Path.Combine(folder, "root.crt");
        await File.WriteAllTextAsync(root, "-----BEGIN CERTIFICATE-----");
        var processHelper = new CapturingProcessHelper();

        await Backup(PgSettings.FromConnectionString($"Host=db1;Database=shop;SSL Mode={sslMode}"), processHelper);

        Assert.That(processHelper.ChildEnvironment!["PGSSLROOTCERT"], Is.EqualTo(root));
    }

    [Test]
    public async Task The_Connections_Root_Certificate_Comes_Before_The_Environments()
    {
        Set("PGSSLROOTCERT", "/etc/company-ca.pem");
        var processHelper = new CapturingProcessHelper();

        await Backup(PgSettings.FromConnectionString("Host=db1;Database=shop;SSL Mode=VerifyFull;Root Certificate=/own.pem"), processHelper);

        Assert.That(processHelper.ChildEnvironment!["PGSSLROOTCERT"], Is.EqualTo("/own.pem"));
    }

    // Npgsql reads no root certificate for Require, so neither does the tool from the environment
    [Test]
    public async Task Require_Does_Not_Take_A_Root_Certificate_From_The_Environment()
    {
        Set("PGSSLROOTCERT", "/etc/company-ca.pem");
        var processHelper = new CapturingProcessHelper();

        await Backup(PgSettings.FromConnectionString("Host=db1;Database=shop;SSL Mode=Require"), processHelper);

        Assert.That(processHelper.ChildEnvironment!.ContainsKey("PGSSLROOTCERT"), Is.False);
    }

    // nothing configured: libpq's default (prefer) is written out, as Npgsql's default (Prefer) applies
    [Test]
    public async Task Without_A_Tls_Setting_The_Tool_Gets_The_Password_And_Prefer()
    {
        var processHelper = new CapturingProcessHelper();

        await Backup(new PgSettings("db1", "shop", "app", "pw"), processHelper);

        Assert.That(Set(processHelper), Is.EquivalentTo(new Dictionary<string, string> { ["PGPASSWORD"] = "pw", ["PGSSLMODE"] = "prefer" }));
    }

    // no user or password in the settings: none is filled in, and the tool takes what Npgsql would take
    [Test]
    public async Task Without_A_User_Or_Password_None_Is_Made_Up()
    {
        var settings = PgSettings.FromConnectionString("Host=db1;Database=shop");
        var processHelper = new CapturingProcessHelper();

        await Backup(settings, processHelper);

        Assert.Multiple(() =>
        {
            Assert.That(settings.Username, Is.Null);
            Assert.That(settings.Password, Is.Null);
            var built = new NpgsqlConnectionStringBuilder(settings.BuildConnectionString());
            Assert.That(built.Username, Is.Null);
            Assert.That(built.Password, Is.Null);
            Assert.That(processHelper.Arguments, Does.Not.Contain("--username"));
            Assert.That(Set(processHelper), Is.EquivalentTo(new Dictionary<string, string> { ["PGSSLMODE"] = "prefer" }));
        });
    }

    [Test]
    public async Task Without_A_User_Or_Password_The_Tool_Gets_The_Ones_Npgsql_Reads()
    {
        Set("PGUSER", "from-env");
        Set("PGPASSWORD", "env-pw");
        var processHelper = new CapturingProcessHelper();

        await Backup(PgSettings.FromConnectionString("Host=db1;Database=shop"), processHelper);

        Assert.That(Set(processHelper), Is.EquivalentTo(new Dictionary<string, string> { ["PGUSER"] = "from-env", ["PGPASSWORD"] = "env-pw", ["PGSSLMODE"] = "prefer" }));
    }

    [Test]
    public async Task The_Settings_User_And_Password_Come_Before_The_Environments()
    {
        Set("PGUSER", "from-env");
        Set("PGPASSWORD", "env-pw");
        var processHelper = new CapturingProcessHelper();

        await Backup(new PgSettings("db1", "shop", "app", "pw"), processHelper);

        Assert.Multiple(() =>
        {
            Assert.That(processHelper.Arguments, Does.Contain("--username \"app\""));
            Assert.That(Set(processHelper), Is.EquivalentTo(new Dictionary<string, string> { ["PGPASSWORD"] = "pw", ["PGSSLMODE"] = "prefer" }));
        });
    }

    // no variable of the host's environment changes where the tool connects or how: a service file, a mode, an address
    [Test]
    public async Task The_Tool_Sees_None_Of_The_Hosts_Libpq_Variables()
    {
        foreach (var name in LibpqVariables)
        {
            Set(name, name == "PGSSLMODE" ? "disable" : "evil");
        }
        Set("PGSOMETHINGNEW", "evil");
        // the variables Npgsql reads itself, which it would use: left out here, they are tested below
        foreach (var name in new[] { "PGSSLROOTCERT", "PGSSLCERT", "PGSSLKEY", "PGPASSFILE", "PGSSLNEGOTIATION", "PGGSSENCMODE", "PGREQUIREAUTH", "PGTARGETSESSIONATTRS" })
        {
            Set(name, null);
        }
        var processHelper = new CapturingProcessHelper();

        await Backup(PgSettings.FromConnectionString("Host=db1;Database=shop;Username=app;Password=pw;SSL Mode=VerifyFull;Root Certificate=/ca.pem"), processHelper);

        var seen = processHelper.ChildEnvironment!.Where(v => v.Key.StartsWith("PG", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(v => v.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
        Assert.That(seen, Is.EquivalentTo(new Dictionary<string, string>
        {
            ["PGPASSWORD"] = "pw",
            ["PGSSLMODE"] = "verify-full",
            ["PGSSLROOTCERT"] = "/ca.pem"
        }));
    }

    [Test]
    public async Task An_Inherited_Ssl_Mode_Cannot_Lower_The_Default()
    {
        Set("PGSSLMODE", "disable");
        Set("PGSERVICE", "evil");
        var processHelper = new CapturingProcessHelper();

        await Backup(new PgSettings("db1", "shop", "app", "pw"), processHelper);

        Assert.Multiple(() =>
        {
            Assert.That(processHelper.ChildEnvironment!["PGSSLMODE"], Is.EqualTo("prefer"));
            Assert.That(processHelper.ChildEnvironment!.ContainsKey("PGSERVICE"), Is.False);
        });
    }

    // what Npgsql itself takes from its environment for the connection reaches the tool the same way
    [TestCase("PGSSLCERT", "/home/app/client.crt", "/home/app/client.crt")]
    [TestCase("PGSSLKEY", "/home/app/client.key", "/home/app/client.key")]
    [TestCase("PGPASSFILE", "/home/app/pgpass", "/home/app/pgpass")]
    [TestCase("PGGSSENCMODE", "Require", "require")]
    [TestCase("PGSSLNEGOTIATION", "Direct", "direct")]
    [TestCase("PGREQUIREAUTH", "ScramSHA256", "scram-sha-256")]
    [TestCase("PGTARGETSESSIONATTRS", "read-write", "read-write")]
    public async Task A_Variable_Npgsql_Reads_Reaches_The_Tool(string name, string value, string expected)
    {
        Set(name, value);
        var processHelper = new CapturingProcessHelper();

        await Backup(new PgSettings("db1", "shop", "app", "pw"), processHelper);

        Assert.That(processHelper.ChildEnvironment![name], Is.EqualTo(expected));
    }

    [Test]
    public async Task The_Connection_String_Comes_Before_A_Variable_Npgsql_Reads()
    {
        Set("PGSSLCERT", "/home/app/client.crt");
        var processHelper = new CapturingProcessHelper();

        await Backup(PgSettings.FromConnectionString("Host=db1;Database=shop;SSL Certificate=/own.crt"), processHelper);

        Assert.That(processHelper.ChildEnvironment!["PGSSLCERT"], Is.EqualTo("/own.crt"));
    }

    // Npgsql 8 and later ignore it ([Obsolete], "does nothing"), so it changes nothing for the tool either
    [TestCase("Trust Server Certificate=true")]
    [TestCase("Trust Server Certificate=false")]
    [TestCase("SSL Mode=Require;Trust Server Certificate=true")]
    [TestCase("Internal Command Timeout=-1")]
    [TestCase("Server Compatibility Mode=Redshift")]
    public async Task A_Key_The_Driver_Ignores_Does_Not_Stop_A_Backup(string option)
    {
        var processHelper = new CapturingProcessHelper();

        await Backup(PgSettings.FromConnectionString($"Host=db1;Database=shop;{option}"), processHelper);

        Assert.That(processHelper.FileName, Is.Not.Null);
    }

    [TestCase("ScramSHA256", "scram-sha-256")]
    [TestCase("MD5,Password", "md5,password")]
    [TestCase("GSS, SSPI", "gss,sspi")]
    [TestCase("None", "none")]
    public async Task Require_Auth_Reaches_The_Tool_As_Libpq_Spells_It(string methods, string expected)
    {
        var processHelper = new CapturingProcessHelper();

        await Backup(PgSettings.FromConnectionString($"Host=db1;Database=shop;Require Auth={methods}"), processHelper);

        Assert.That(processHelper.EnvironmentVariables!["PGREQUIREAUTH"], Is.EqualTo(expected));
    }

    // libpq has no prefer-primary; with one host there is nothing to prefer, and a host list pins the tool to the
    // server Npgsql chose by it (PgMultiHostTests)
    [TestCase("prefer-primary", null)]
    [TestCase("primary", "primary")]
    [TestCase("prefer-standby", "prefer-standby")]
    public async Task Target_Session_Attributes_Reach_The_Tool_Where_Libpq_Has_Them(string attributes, string? expected)
    {
        var processHelper = new CapturingProcessHelper();

        await Backup(PgSettings.FromConnectionString($"Host=db1;Database=shop;Target Session Attributes={attributes}"), processHelper);

        Assert.That(Set(processHelper).GetValueOrDefault("PGTARGETSESSIONATTRS"), Is.EqualTo(expected));
    }

    // session settings shape what a dump writes (Client Encoding sets the dump's encoding), not how it connects
    [Test]
    public async Task Session_Settings_Are_Not_Passed()
    {
        var processHelper = new CapturingProcessHelper();

        await Backup(PgSettings.FromConnectionString("Host=db1;Database=shop;Password=pw;Client Encoding=LATIN1;Options=-c search_path=x;Timezone=UTC;" +
                                                     "Application Name=app;Search Path=sales;Pooling=false;Command Timeout=0;SSL Password=kp"), processHelper);

        Assert.That(Set(processHelper).Keys, Is.EquivalentTo(new[] { "PGPASSWORD", "PGSSLMODE" }));
    }

    // what libpq cannot be told, and whose loss would weaken the connection, is refused before the tool starts
    [TestCase("SSL Mode=VerifyCA")]
    [TestCase("Check Certificate Revocation=true")]
    [TestCase("SSL Mode=99")]
    public async Task A_Setting_The_Tool_Cannot_Take_Is_Refused(string option)
    {
        var processHelper = new CapturingProcessHelper();

        await Assert.ThrowsAsync<NotSupportedException>(() => Backup(PgSettings.FromConnectionString($"Host=db1;Database=shop;{option}"), processHelper));
        Assert.That(processHelper.FileName, Is.Null);
    }

    // decided before the server is reached: an unreachable host proves no connection was opened first
    [TestCase("Check Certificate Revocation=true")]
    [TestCase("SSL Mode=VerifyCA")]
    public async Task A_Refused_Restore_Is_Refused_Before_The_Server_Is_Reached(string option)
    {
        var processHelper = new CapturingProcessHelper();
        var service = new PgRestoreService(new PgOptions
        {
            DbSettings = PgSettings.FromConnectionString($"Host=203.0.113.1;Timeout=1;Database=victim;{option}"),
            ToolsDirectory = Path.GetTempPath(),
            Overwrite = true
        }, processHelper);

        await Assert.ThrowsAsync<NotSupportedException>(() => service.Restore("PGDMP"u8.ToArray().ToMemoryFile()));
        Assert.That(processHelper.FileName, Is.Null);
    }

    [Test]
    public void The_Manager_Tells_The_Tool_The_Same()
    {
        var processHelper = new CapturingProcessHelper();
        var manager = new BackupRestoreManager(processHelper, new PgOptions { ToolsDirectory = Path.GetTempPath() });

        manager.Backup(PgSettings.FromConnectionString("Host=db1;Database=shop;SSL Mode=Require"), "shop", Path.Combine(_profile, "shop.backup"));

        Assert.That(processHelper.EnvironmentVariables!["PGSSLMODE"], Is.EqualTo("require"));
    }

    // pg_dump opens its output before it connects: a failed backup must not cost the backup already at the path
    [Test]
    public void A_Failed_Backup_Leaves_The_Earlier_Backup_At_The_Path()
    {
        var target = Path.Combine(_profile, "shop.backup");
        File.WriteAllText(target, "earlier");
        var processHelper = new CapturingProcessHelper { DumpExitCode = 1 };
        var manager = new BackupRestoreManager(processHelper, new PgOptions { ToolsDirectory = Path.GetTempPath() });

        Assert.Throws<Exception>(() => manager.Backup(new PgSettings("db1", "shop"), "shop", target));

        Assert.Multiple(() =>
        {
            Assert.That(File.ReadAllText(target), Is.EqualTo("earlier"));
            Assert.That(Directory.GetFiles(_profile), Is.EquivalentTo(new[] { target }));
        });
    }

    [Test]
    public void A_Refused_Backup_Leaves_The_Earlier_Backup_At_The_Path()
    {
        var target = Path.Combine(_profile, "shop.backup");
        File.WriteAllText(target, "earlier");
        var manager = new BackupRestoreManager(new CapturingProcessHelper(), new PgOptions { ToolsDirectory = Path.GetTempPath() });

        Assert.Throws<NotSupportedException>(() => manager.Backup(PgSettings.FromConnectionString("Host=db1;Check Certificate Revocation=true"), "shop", target));

        Assert.That(File.ReadAllText(target), Is.EqualTo("earlier"));
    }

    [Test]
    public void A_Completed_Backup_Replaces_The_Earlier_One()
    {
        var target = Path.Combine(_profile, "shop.backup");
        File.WriteAllText(target, "earlier");
        var manager = new BackupRestoreManager(new CapturingProcessHelper(), new PgOptions { ToolsDirectory = Path.GetTempPath() });

        manager.Backup(new PgSettings("db1", "shop"), "shop", target);

        Assert.That(File.ReadAllText(target), Is.EqualTo("PGDMP"));
    }

    // OpenSSL asks for an encrypted key's passphrase on the terminal, not on stdin, and libpq takes no SSL Password
    // from its environment: a tool given such a key could wait for good
    [TestCase("-----BEGIN ENCRYPTED PRIVATE KEY-----", true)]
    [TestCase("-----BEGIN RSA PRIVATE KEY-----\nProc-Type: 4,ENCRYPTED\nDEK-Info: AES-256-CBC,00", true)]
    [TestCase("-----BEGIN ENCRYPTED PRIVATE KEY-----", false)]
    public async Task An_Encrypted_Client_Key_Is_Refused_Before_The_Tool_Starts(string keyHead, bool withPassword)
    {
        var (certificate, key) = WriteClientCertificate(_profile, keyHead);
        var processHelper = new CapturingProcessHelper();
        var password = withPassword ? ";SSL Password=kp" : string.Empty;

        var ex = await Assert.ThrowsAsync<NotSupportedException>(() =>
            Backup(PgSettings.FromConnectionString($"Host=db1;Database=shop;SSL Mode=Require;SSL Certificate={certificate};SSL Key={key}{password}"), processHelper));

        Assert.That(ex!.Message, Does.Contain("SSL Key").And.Not.Contain("kp"));
        Assert.That(processHelper.FileName, Is.Null);
    }

    // libpq falls back to the client certificate and key in the profile's PostgreSQL folder
    [Test]
    public async Task An_Encrypted_Client_Key_In_The_Profile_Is_Refused()
    {
        var folder = Path.Combine(_profile, OperatingSystem.IsWindows() ? "postgresql" : ".postgresql");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "postgresql.crt"), "-----BEGIN CERTIFICATE-----");
        File.WriteAllText(Path.Combine(folder, "postgresql.key"), "-----BEGIN ENCRYPTED PRIVATE KEY-----");

        await Assert.ThrowsAsync<NotSupportedException>(() => Backup(new PgSettings("db1", "shop", "app", "pw"), new CapturingProcessHelper()));
    }

    [Test]
    public async Task An_Unencrypted_Client_Key_Needs_No_Password()
    {
        var (certificate, key) = WriteClientCertificate(_profile, "-----BEGIN PRIVATE KEY-----");
        var processHelper = new CapturingProcessHelper();

        await Backup(PgSettings.FromConnectionString($"Host=db1;Database=shop;SSL Mode=Require;SSL Certificate={certificate};SSL Key={key};SSL Password=kp"), processHelper);

        Assert.That(Set(processHelper)["PGSSLKEY"], Is.EqualTo(key));
    }

    // libpq loads a key only with a certificate, and none with TLS off
    [TestCase("SSL Mode=Require", false)]
    [TestCase("SSL Mode=Disable", true)]
    public async Task An_Encrypted_Key_Libpq_Would_Not_Load_Is_Not_Refused(string sslMode, bool withCertificate)
    {
        var (certificate, key) = WriteClientCertificate(_profile, "-----BEGIN ENCRYPTED PRIVATE KEY-----");
        var certificateOption = withCertificate ? $";SSL Certificate={certificate}" : string.Empty;

        await Backup(PgSettings.FromConnectionString($"Host=db1;Database=shop;{sslMode};SSL Key={key}{certificateOption}"), new CapturingProcessHelper());
    }

    // the dump goes to a file this process creates itself, exclusively: a file or link already at its path is neither
    // written through nor removed
    [Test]
    public void A_File_Already_At_The_Partial_Path_Is_Left_Alone()
    {
        var target = Path.Combine(_profile, "shop.backup");
        var id = Guid.NewGuid();
        var planted = Path.Combine(_profile, $".shop.backup.{id:N}.partial");
        File.WriteAllText(planted, "planted");

        Assert.Throws<IOException>(() => BackupFile.CreatePartial(target, id));

        Assert.That(File.ReadAllText(planted), Is.EqualTo("planted"));
    }

    // a backup restricted to its owner stays so, and a new one is created so
    [Test]
    [Platform(Exclude = "Win")]
    public void A_Backup_Keeps_The_Mode_Of_The_File_It_Replaces()
    {
        var restricted = Path.Combine(_profile, "restricted.backup");
        var shared = Path.Combine(_profile, "shared.backup");
        var created = Path.Combine(_profile, "new.backup");
        File.WriteAllText(restricted, "earlier");
        File.SetUnixFileMode(restricted, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.WriteAllText(shared, "earlier");
        File.SetUnixFileMode(shared, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        var manager = new BackupRestoreManager(new CapturingProcessHelper(), new PgOptions { ToolsDirectory = Path.GetTempPath() });

        manager.Backup(new PgSettings("db1", "shop"), "shop", restricted);
        manager.Backup(new PgSettings("db1", "shop"), "shop", shared);
        manager.Backup(new PgSettings("db1", "shop"), "shop", created);

        Assert.Multiple(() =>
        {
            Assert.That(File.GetUnixFileMode(restricted), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
            Assert.That(File.GetUnixFileMode(shared), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead));
            Assert.That(File.GetUnixFileMode(created), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
            Assert.That(File.ReadAllText(restricted), Is.EqualTo("PGDMP"));
        });
    }

    // Windows keeps a moved file's own ACL; the backup must keep the one set on the file it replaces
    [Test]
    [Platform("Win")]
    public void A_Backup_Keeps_The_Acl_Of_The_File_It_Replaces()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        var target = Path.Combine(_profile, "shop.backup");
        File.WriteAllText(target, "earlier");
        var file = new FileInfo(target);
        var acl = file.GetAccessControl();
        var owner = global::System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (global::System.Security.AccessControl.FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(global::System.Security.Principal.SecurityIdentifier)))
        {
            acl.RemoveAccessRuleSpecific(rule);
        }
        acl.AddAccessRule(new global::System.Security.AccessControl.FileSystemAccessRule(owner, global::System.Security.AccessControl.FileSystemRights.FullControl, global::System.Security.AccessControl.AccessControlType.Allow));
        file.SetAccessControl(acl);
        var manager = new BackupRestoreManager(new CapturingProcessHelper(), new PgOptions { ToolsDirectory = Path.GetTempPath() });

        manager.Backup(new PgSettings("db1", "shop"), "shop", target);

        var kept = new FileInfo(target).GetAccessControl();
        var rules = kept.GetAccessRules(true, true, typeof(global::System.Security.Principal.SecurityIdentifier))
            .Cast<global::System.Security.AccessControl.FileSystemAccessRule>().ToList();
        Assert.Multiple(() =>
        {
            Assert.That(File.ReadAllText(target), Is.EqualTo("PGDMP"));
            Assert.That(kept.AreAccessRulesProtected, Is.True, "the replaced file's ACL was not kept: the backup took the folder's");
            Assert.That(rules.Select(r => r.IdentityReference.Value), Is.EquivalentTo(new[] { owner.Value }));
        });
    }

    private static (string Certificate, string Key) WriteClientCertificate(string folder, string keyHead)
    {
        var certificate = Path.Combine(folder, "client.crt");
        var key = Path.Combine(folder, "client.key");
        File.WriteAllText(certificate, "-----BEGIN CERTIFICATE-----");
        File.WriteAllText(key, keyHead);
        return (certificate, key);
    }

    // the variables the tool is given a value for; the inherited ones it is told to drop are null
    private static Dictionary<string, string> Set(CapturingProcessHelper processHelper)
        => processHelper.EnvironmentVariables!.Where(v => v.Value != null).ToDictionary(v => v.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);

    private static Task Backup(PgSettings settings, CapturingProcessHelper processHelper)
        => new PgBackupService(new PgOptions { DbSettings = settings, ToolsDirectory = Path.GetTempPath() }, processHelper).Backup();
}

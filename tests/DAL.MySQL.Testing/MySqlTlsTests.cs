using MySqlConnector;
using NUnit.Framework;
using Regira.DAL.MySQL.Models;
using Regira.DAL.MySQL.Services;

namespace DAL.MySQL.Testing;

/// <summary>
/// A connection built from <see cref="MySqlSettings"/>, the one <see cref="SQLDumpManager"/> runs its queries on
/// included, is as protected as the connection string the settings were read from. No server is needed.
/// </summary>
[TestFixture]
public class MySqlTlsTests
{
    private const string Source = "Server=db1;Port=3307;Database=shop;User ID=app;Password=pw;" +
                                  "SslMode=VerifyFull;SslCa=/certs/ca.pem;SslCert=/certs/client.pem;SslKey=/certs/client.key;" +
                                  "TlsVersion=TLS 1.3;TlsCipherSuites=TLS_AES_256_GCM_SHA384;ServerRedirectionMode=Required;" +
                                  "Load Balance=FailOver;Connect Timeout=5;Pipe=MYSQL;ConnectionProtocol=Sockets";

    private static readonly Func<MySqlConnectionStringBuilder, object>[] Kept =
    [
        b => b.SslMode, b => b.SslCa, b => b.SslCert, b => b.SslKey, b => b.TlsVersion, b => b.TlsCipherSuites,
        b => b.ServerRedirectionMode, b => b.LoadBalance, b => b.ConnectionTimeout, b => b.PipeName, b => b.ConnectionProtocol
    ];

    [Test]
    public void Every_Key_Survives_The_Round_Trip()
    {
        var source = new MySqlConnectionStringBuilder(Source);
        var built = new MySqlConnectionStringBuilder(MySqlSettings.FromConnectionString(Source).BuildConnectionString());

        Assert.Multiple(() =>
        {
            foreach (var key in Kept)
            {
                Assert.That(key(built), Is.EqualTo(key(source)));
            }
            Assert.That(built.Server, Is.EqualTo("db1"));
            Assert.That(built.Database, Is.EqualTo("shop"));
        });
    }

    [Test]
    public void The_Keys_Survive_Clone()
    {
        var clone = MySqlSettings.FromConnectionString(Source).Clone<MySqlSettings>();

        Assert.That(new MySqlConnectionStringBuilder(clone.BuildConnectionString()).SslMode, Is.EqualTo(MySqlSslMode.VerifyFull));
    }

    // no user or password in the settings: none is filled in
    [Test]
    public void Without_A_User_Or_Password_None_Is_Made_Up()
    {
        var settings = MySqlSettings.FromConnectionString("Server=db1;Database=shop");
        var built = new MySqlConnectionStringBuilder(settings.BuildConnectionString());

        Assert.Multiple(() =>
        {
            Assert.That(settings.Username, Is.Null);
            Assert.That(settings.Password, Is.Null);
            Assert.That(built.UserID, Is.Empty);
            Assert.That(built.Password, Is.Empty);
        });
    }

    [Test]
    public void Keys_The_Properties_Hold_Are_Not_Options()
        => Assert.That(MySqlSettings.FromConnectionString(Source).ConnectionOptions.Keys,
            Has.None.AnyOf("Server", "Port", "Database", "User ID", "Password"));

    [Test]
    public void Settings_Built_By_Hand_Take_Options()
    {
        var settings = new MySqlSettings("db1", "shop") { ConnectionOptions = { ["SslMode"] = "VerifyCA", ["SslCa"] = "/certs/ca.pem" } };

        var built = new MySqlConnectionStringBuilder(settings.BuildConnectionString());

        Assert.Multiple(() =>
        {
            Assert.That(built.SslMode, Is.EqualTo(MySqlSslMode.VerifyCA));
            Assert.That(built.SslCa, Is.EqualTo("/certs/ca.pem"));
        });
    }

    // the dump manager's queries run on the configured connection: its TLS settings, and only the options it needs added
    [Test]
    public void The_Dump_Manager_Queries_On_The_Configured_Tls_Settings()
    {
        var built = new MySqlConnectionStringBuilder(SQLDumpManager.QueryConnectionString(MySqlSettings.FromConnectionString(Source), "_temp"));

        Assert.Multiple(() =>
        {
            Assert.That(built.SslMode, Is.EqualTo(MySqlSslMode.VerifyFull));
            Assert.That(built.SslCa, Is.EqualTo("/certs/ca.pem"));
            Assert.That(built.Database, Is.EqualTo("_temp"));
            Assert.That(built.AllowUserVariables, Is.True);
            Assert.That(built.ConvertZeroDateTime, Is.True);
        });
    }

    // nothing configured: MySqlConnector's own default (Preferred), never None
    [Test]
    public void Without_A_Tls_Setting_The_Dump_Manager_Leaves_The_Drivers_Default()
    {
        var connectionString = SQLDumpManager.QueryConnectionString(new MySqlSettings("db1", "shop", username: "app", password: "pw"), "_temp");

        Assert.Multiple(() =>
        {
            Assert.That(connectionString, Does.Not.Contain("SSL Mode").IgnoreCase.And.Not.Contain("SslMode").IgnoreCase);
            Assert.That(new MySqlConnectionStringBuilder(connectionString).SslMode, Is.EqualTo(MySqlSslMode.Preferred));
        });
    }

    // a dump's statements run on the query connection: they never read a file of this machine
    [Test]
    public void The_Dump_Manager_Never_Lets_A_Dump_Read_Local_Files()
    {
        var settings = MySqlSettings.FromConnectionString(Source + ";AllowLoadLocalInfile=true");

        Assert.That(new MySqlConnectionStringBuilder(SQLDumpManager.QueryConnectionString(settings, "_temp")).AllowLoadLocalInfile, Is.False);
    }

    // the driver reads keys in order, the last one written winning, under any of its spellings
    [TestCase("Server=h;Database=d;SSL Mode=VerifyFull;sslmode=None;SSL Mode=VerifyFull")]
    [TestCase("Server=h;Database=d;sslmode=None;SslMode=Required")]
    [TestCase("Server=h;Database=d;SslCa=/a.pem;SSL CA=/b.pem;SslCa=/a.pem")]
    [TestCase("Server=h;Database=d;Host=other;Port=1;port=2;Uid=a;User ID=b")]
    public void A_Key_Written_Twice_Ends_With_The_Value_The_Driver_Uses(string connectionString)
    {
        var driver = new MySqlConnectionStringBuilder(connectionString);
        var built = new MySqlConnectionStringBuilder(MySqlSettings.FromConnectionString(connectionString).BuildConnectionString());

        Assert.Multiple(() =>
        {
            foreach (string key in driver.Keys)
            {
                Assert.That(built[key], Is.EqualTo(driver[key]), key);
            }
        });
    }

    [Test]
    public void The_Options_Survive_A_Json_Round_Trip()
    {
        var copy = System.Text.Json.JsonSerializer.Deserialize<MySqlSettings>(System.Text.Json.JsonSerializer.Serialize(MySqlSettings.FromConnectionString(Source)))!;

        Assert.That(new MySqlConnectionStringBuilder(copy.BuildConnectionString()).SslMode, Is.EqualTo(MySqlSslMode.VerifyFull));
    }

    // the properties decide where the connection goes and as whom; an option naming the same with another value is
    // a setting the connection would silently not have
    [TestCase("Port", "6666")]
    [TestCase("Server", "elsewhere")]
    [TestCase("Host", "elsewhere")]
    [TestCase("Database", "nightly")]
    [TestCase("Uid", "admin")]
    [TestCase("Password", "hunter2")]
    public void An_Option_Naming_What_A_Property_Holds_With_Another_Value_Throws(string key, string value)
    {
        var settings = new MySqlSettings("good", "shop", username: "app", password: "pw") { ConnectionOptions = { [key] = value } };

        var ex = Assert.Throws<ArgumentException>(() => settings.BuildConnectionString());

        Assert.That(ex!.Message, Does.Contain(key).And.Not.Contain(value));
    }

    [TestCase("Port", "3306")]
    [TestCase("Server", "good")]
    [TestCase("Host", "good")]
    [TestCase("Database", "shop")]
    [TestCase("Uid", "app")]
    [TestCase("Password", "pw")]
    public void An_Option_Naming_What_A_Property_Holds_With_The_Same_Value_Is_Accepted(string key, string value)
    {
        var settings = new MySqlSettings("good", "shop", username: "app", password: "pw") { ConnectionOptions = { [key] = value } };

        var built = new MySqlConnectionStringBuilder(settings.BuildConnectionString());

        Assert.Multiple(() =>
        {
            Assert.That(built.Server, Is.EqualTo("good"));
            Assert.That(built.Port, Is.EqualTo(3306u));
            Assert.That(built.Database, Is.EqualTo("shop"));
            Assert.That(built.UserID, Is.EqualTo("app"));
            Assert.That(built.Password, Is.EqualTo("pw"));
        });
    }

    // a backup's statements run on the restore's connection: they never read a file of this machine either
    [Test]
    public void The_Restore_Never_Lets_A_Backup_Read_Local_Files()
    {
        Assert.Multiple(() =>
        {
            var fromString = new Regira.DAL.MySQL.MySqlBackup.MySqlBackupOptions { ConnectionString = Source + ";AllowLoadLocalInfile=true" };
            var fromSettings = new Regira.DAL.MySQL.MySqlBackup.MySqlBackupOptions { DbSettings = MySqlSettings.FromConnectionString(Source + ";AllowLoadLocalInfile=true") };
            foreach (var options in new[] { fromString, fromSettings })
            {
                var built = new MySqlConnectionStringBuilder(Regira.DAL.MySQL.MySqlBackup.MySqlRestoreService.ConnectionString(options));
                Assert.That(built.AllowLoadLocalInfile, Is.False);
                Assert.That(built.SslMode, Is.EqualTo(MySqlSslMode.VerifyFull));
            }
        });
    }
}

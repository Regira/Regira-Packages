using Microsoft.Data.SqlClient;
using Regira.DAL.SqlServer.Core;

namespace DAL.SqlServer.Testing;

public class SqlServerSettingsTests
{
    [Test]
    public void Defaults_To_Windows_Authentication_On_Localhost()
    {
        var builder = new SqlConnectionStringBuilder(new SqlServerSettings(databaseName: "shop").BuildConnectionString());

        Assert.Multiple(() =>
        {
            Assert.That(builder.DataSource, Is.EqualTo("localhost"));
            Assert.That(builder.InitialCatalog, Is.EqualTo("shop"));
            Assert.That(builder.IntegratedSecurity, Is.True);
            Assert.That(builder.UserID, Is.Empty);
        });
    }

    [TestCase("Encrypt=Strict", "Strict")]
    [TestCase("Encrypt=Mandatory", "Mandatory")]
    [TestCase("Encrypt=Optional", "Optional")]
    public void The_Encryption_Mode_Survives_The_Round_Trip(string encrypt, string expected)
    {
        var settings = SqlServerSettings.FromConnectionString($"Server=db01;Database=shop;Integrated Security=true;{encrypt}");

        var builder = new SqlConnectionStringBuilder(settings.Clone<SqlServerSettings>().BuildConnectionString());

        Assert.That(builder.Encrypt, Is.EqualTo(SqlConnectionEncryptOption.Parse(expected)));
    }

    [Test]
    public void Uses_A_Sql_Login_When_A_Username_Is_Given()
    {
        var builder = new SqlConnectionStringBuilder(new SqlServerSettings("db01", "shop", "app", "secret").BuildConnectionString());

        Assert.Multiple(() =>
        {
            Assert.That(builder.IntegratedSecurity, Is.False);
            Assert.That(builder.UserID, Is.EqualTo("app"));
            Assert.That(builder.Password, Is.EqualTo("secret"));
        });
    }

    [TestCase("1433", "db01")]
    [TestCase("1444", "db01,1444")]
    public void Appends_Only_A_Non_Default_Port_With_A_Comma(string port, string expectedDataSource)
    {
        var builder = new SqlConnectionStringBuilder(new SqlServerSettings("db01", port: port).BuildConnectionString());

        Assert.That(builder.DataSource, Is.EqualTo(expectedDataSource));
    }

    [Test]
    public void FromConnectionString_Splits_The_Port_From_The_Host()
    {
        var settings = SqlServerSettings.FromConnectionString("Server=tcp:db01.example.com,1444;Database=shop;User ID=app;Password=secret;Encrypt=true;TrustServerCertificate=true");

        Assert.Multiple(() =>
        {
            Assert.That(settings.Host, Is.EqualTo("tcp:db01.example.com"));
            Assert.That(settings.Port, Is.EqualTo("1444"));
            Assert.That(settings.DatabaseName, Is.EqualTo("shop"));
            Assert.That(settings.Username, Is.EqualTo("app"));
            Assert.That(settings.Password, Is.EqualTo("secret"));
            Assert.That(settings.UseSecure, Is.True);
            Assert.That(settings.TrustServerCertificate, Is.True);
        });
    }

    [Test]
    public void FromConnectionString_Keeps_Windows_Authentication_And_A_Named_Instance()
    {
        var settings = SqlServerSettings.FromConnectionString(@"Server=.\SQLEXPRESS;Database=shop;Trusted_Connection=True;Encrypt=false");

        Assert.Multiple(() =>
        {
            Assert.That(settings.Host, Is.EqualTo(@".\SQLEXPRESS"));
            Assert.That(settings.Port, Is.EqualTo(SqlServerDefaults.Port));
            Assert.That(settings.Username, Is.Null);
            Assert.That(settings.Password, Is.Null);
            Assert.That(settings.UseSecure, Is.False);
        });
    }

    [Test]
    public void Clone_Round_Trips_The_Connection_String()
    {
        var settings = new SqlServerSettings("db01", "shop", "app", "secret", "1444") { UseSecure = true, TrustServerCertificate = true };

        var clone = settings.Clone<SqlServerSettings>();

        Assert.That(clone.BuildConnectionString(), Is.EqualTo(settings.BuildConnectionString()));
    }

    // every key the properties do not hold survives, so a backup or restore connects as the connection string says
    [Test]
    public void Every_Other_Key_Survives_The_Round_Trip()
    {
        const string source = "Server=tcp:db1,1444;Database=shop;User ID=app;Password=pw;Encrypt=Strict;HostNameInCertificate=db.example.com;" +
                              "Server Certificate=C:\\certs\\db.cer;Server SPN=MSSQLSvc/db1:1444;Application Intent=ReadOnly;MultiSubnetFailover=true;" +
                              "Failover Partner=db2;Connect Timeout=5";
        var expected = new SqlConnectionStringBuilder(source);
        var built = new SqlConnectionStringBuilder(SqlServerSettings.FromConnectionString(source).Clone<SqlServerSettings>().BuildConnectionString());

        Assert.Multiple(() =>
        {
            foreach (var key in new[] { "Host Name In Certificate", "Server Certificate", "Server SPN", "Application Intent", "Multi Subnet Failover",
                         "Failover Partner", "Connect Timeout", "Encrypt", "Data Source", "Initial Catalog", "User ID", "Password" })
            {
                Assert.That(built[key], Is.EqualTo(expected[key]), key);
            }
        });
    }

    // a Microsoft Entra ID login stays one, rather than turning into Windows authentication
    [TestCase("Server=db1;Database=shop;Authentication=Active Directory Default")]
    [TestCase("Server=db1;Database=shop;Authentication=Active Directory Managed Identity;User ID=client-id")]
    public void An_Authentication_Method_Survives_Without_Windows_Authentication(string source)
    {
        var built = SqlServerSettings.FromConnectionString(source).BuildConnectionString();
        var builder = new SqlConnectionStringBuilder(built);

        Assert.Multiple(() =>
        {
            Assert.That(builder.Authentication, Is.EqualTo(new SqlConnectionStringBuilder(source).Authentication));
            Assert.That(builder.IntegratedSecurity, Is.False);
            Assert.That(builder.Password, Is.Empty);
            Assert.DoesNotThrow(() => _ = new SqlConnection(built));
        });
    }

    [Test]
    public void Settings_Built_By_Hand_Take_Options()
    {
        var settings = new SqlServerSettings("db1", "shop", "app", "pw") { UseSecure = true, ConnectionOptions = { ["HostNameInCertificate"] = "db.example.com" } };

        Assert.That(new SqlConnectionStringBuilder(settings.BuildConnectionString()).HostNameInCertificate, Is.EqualTo("db.example.com"));
    }

    // the backup and restore services connect with the settings' connection string, every key included
    [Test]
    public void The_Backup_Connection_Keeps_The_Keys()
    {
        var builder = new SqlServerOptions { DbSettings = SqlServerSettings.FromConnectionString("Server=db1;Database=shop;Encrypt=Mandatory;HostNameInCertificate=db.example.com") }
            .CreateConnectionStringBuilder();

        Assert.That(builder.HostNameInCertificate, Is.EqualTo("db.example.com"));
    }

    // the driver reads keys in order, the last one written winning, under any of its spellings
    [TestCase("Server=s;Database=d;HostNameInCertificate=a.example;Host Name In Certificate=b.example;HostNameInCertificate=a.example")]
    [TestCase("Server=s;Database=d;Encrypt=Strict;encrypt=Optional;Encrypt=Strict")]
    [TestCase("Server=s;Data Source=t;Database=d;Initial Catalog=e;User ID=a;Uid=b;Password=x;Pwd=y")]
    public void A_Key_Written_Twice_Ends_With_The_Value_The_Driver_Uses(string connectionString)
    {
        var driver = new SqlConnectionStringBuilder(connectionString);
        var built = new SqlConnectionStringBuilder(SqlServerSettings.FromConnectionString(connectionString).BuildConnectionString());

        Assert.Multiple(() =>
        {
            foreach (var key in new[] { "Data Source", "Initial Catalog", "User ID", "Password", "Encrypt", "Host Name In Certificate" })
            {
                if (driver.ShouldSerialize(key))
                {
                    Assert.That(built[key], Is.EqualTo(driver[key]), key);
                }
            }
        });
    }

    [Test]
    public void The_Options_Survive_A_Json_Round_Trip()
    {
        var settings = SqlServerSettings.FromConnectionString("Server=db1;Database=shop;Encrypt=Mandatory;HostNameInCertificate=db.example.com");

        var copy = System.Text.Json.JsonSerializer.Deserialize<SqlServerSettings>(System.Text.Json.JsonSerializer.Serialize(settings))!;

        Assert.That(new SqlConnectionStringBuilder(copy.BuildConnectionString()).HostNameInCertificate, Is.EqualTo("db.example.com"));
    }

    // the properties decide where the connection goes, as whom and how it is protected; an option naming the same with
    // another value is a setting the connection would silently not have
    [TestCase("Integrated Security", "true")]
    [TestCase("Server", "elsewhere")]
    [TestCase("Initial Catalog", "other")]
    [TestCase("Database", "other")]
    [TestCase("Uid", "admin")]
    [TestCase("Encrypt", "Optional")]
    [TestCase("Encrypt", "Strict")]
    [TestCase("TrustServerCertificate", "true")]
    public void An_Option_Naming_What_A_Property_Holds_With_Another_Value_Throws(string key, string value)
    {
        var settings = new SqlServerSettings("good", "shop", "app", "pw") { UseSecure = true, ConnectionOptions = { [key] = value } };

        var ex = Assert.Throws<ArgumentException>(() => settings.BuildConnectionString());

        Assert.That(ex!.Message, Does.Contain(key));
    }

    // the review's case: strict encryption asked for in the options of settings built by hand
    [Test]
    public void Strict_Encryption_Asked_For_In_The_Options_Is_Never_Built_As_Optional()
    {
        var settings = new SqlServerSettings("h", "d", "u", "p") { ConnectionOptions = { ["Encrypt"] = "Strict" } };

        Assert.Throws<ArgumentException>(() => settings.BuildConnectionString());
    }

    [TestCase("Integrated Security", "false")]
    [TestCase("Server", "good")]
    [TestCase("Initial Catalog", "shop")]
    [TestCase("Uid", "app")]
    [TestCase("Encrypt", "true")]
    [TestCase("Encrypt", "Mandatory")]
    [TestCase("TrustServerCertificate", "false")]
    public void An_Option_Naming_What_A_Property_Holds_With_The_Same_Value_Is_Accepted(string key, string value)
    {
        var settings = new SqlServerSettings("good", "shop", "app", "pw") { UseSecure = true, ConnectionOptions = { [key] = value } };

        var built = new SqlConnectionStringBuilder(settings.BuildConnectionString());

        Assert.Multiple(() =>
        {
            Assert.That(built.DataSource, Is.EqualTo("good"));
            Assert.That(built.InitialCatalog, Is.EqualTo("shop"));
            Assert.That(built.UserID, Is.EqualTo("app"));
            Assert.That(built.IntegratedSecurity, Is.False);
            Assert.That(built.Encrypt, Is.EqualTo(SqlConnectionEncryptOption.Mandatory));
            Assert.That(built.TrustServerCertificate, Is.False);
        });
    }
}

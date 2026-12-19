using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Npgsql;
using NUnit.Framework;
using Regira.DAL.PostgreSQL.Core;
using Regira.DAL.PostgreSQL.Services;
using Regira.IO.Extensions;
using Testcontainers.PostgreSql;

namespace DAL.PostgreSQL.Testing;

/// <summary>
/// <see cref="PgRestoreService"/> against a PostgreSQL server that accepts TLS connections only, with a certificate a
/// test CA signed: the restore's own connection follows the configured TLS settings, end to end. <c>pg_restore</c>
/// itself is stubbed (<see cref="CapturingProcessHelper"/>), so what it is told is checked as its environment.
/// </summary>
/// <remarks>
/// Gated like <see cref="PgDatabaseTests"/>: skipped unless <c>REGIRA_PROVIDER_TESTS=containers</c> is set, and skipped
/// rather than failed when Docker is unavailable.
/// </remarks>
[TestFixture]
[Category("Containers")]
public class PgTlsServerTests
{
    private PostgreSqlContainer? _container;
    private NpgsqlConnectionStringBuilder _server = null!;
    private string _directory = null!;
    private string _caPath = null!;
    private string _otherCaPath = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable(PgDatabaseTests.EnvVar), PgDatabaseTests.EnableValue, StringComparison.OrdinalIgnoreCase))
        {
            Assert.Ignore($"Skipped: set {PgDatabaseTests.EnvVar}={PgDatabaseTests.EnableValue} to run container-backed tests.");
        }

        _directory = Directory.CreateTempSubdirectory("pg-tls-").FullName;
        using var ca = CreateCa("Regira test CA");
        using var otherCa = CreateCa("Another CA");
        using var serverKey = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", serverKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var server = request.Create(ca, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), [1, 2, 3, 4]);
        _caPath = Path.Combine(_directory, "ca.pem");
        _otherCaPath = Path.Combine(_directory, "other-ca.pem");
        await File.WriteAllTextAsync(_caPath, ca.ExportCertificatePem());
        await File.WriteAllTextAsync(_otherCaPath, otherCa.ExportCertificatePem());

        // the server reads its key only when the postgres user owns it, readable by none other
        const string hba = "local all all trust\nhostssl all all all scram-sha-256\n";
        const string start = "cp /tls/* /tmp/ && chown postgres /tmp/server.key /tmp/server.crt /tmp/pg_hba.conf && chmod 600 /tmp/server.key && " +
                             "exec docker-entrypoint.sh postgres -c ssl=on -c ssl_cert_file=/tmp/server.crt -c ssl_key_file=/tmp/server.key -c hba_file=/tmp/pg_hba.conf";
        try
        {
            _container = new PostgreSqlBuilder("postgres:16-alpine")
                .WithResourceMapping(Encoding.ASCII.GetBytes(server.ExportCertificatePem()), "/tls/server.crt")
                .WithResourceMapping(Encoding.ASCII.GetBytes(serverKey.ExportPkcs8PrivateKeyPem()), "/tls/server.key")
                .WithResourceMapping(Encoding.ASCII.GetBytes(hba), "/tls/pg_hba.conf")
                .WithEntrypoint("sh", "-c", start)
                .Build();
            await _container.StartAsync();
        }
        catch (Exception ex)
        {
            Assert.Ignore($"PostgreSQL container could not start (Docker unavailable?): {ex.Message}");
        }
        _server = new NpgsqlConnectionStringBuilder(_container!.GetConnectionString());
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        if (_container != null) await _container.DisposeAsync();
        if (_directory != null) Directory.Delete(_directory, recursive: true);
    }

    private static X509Certificate2 CreateCa(string name)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(2));
    }

    private string ConnectionString(string database, string tls)
        => $"Host=localhost;Port={_server.Port};Database={database};Username={_server.Username};Password={_server.Password};{tls}";

    private static PgRestoreService Restore(string connectionString, CapturingProcessHelper processHelper)
        => new(new PgOptions { ConnectionString = connectionString, ToolsDirectory = Path.GetTempPath() }, processHelper);

    // the server takes TLS connections only: one without it is refused, so what follows reached it over TLS
    [Test]
    public async Task The_Server_Refuses_A_Connection_Without_Tls()
    {
        await using var cn = new NpgsqlConnection(ConnectionString("postgres", "SSL Mode=Disable"));

        await Assert.ThrowsAsync<PostgresException>(() => cn.OpenAsync());
    }

    [Test]
    public async Task A_Restore_Verifying_The_Certificate_Against_Its_Ca_Reaches_The_Server()
    {
        var processHelper = new CapturingProcessHelper();
        var database = $"tls_{Guid.NewGuid():N}";

        await Restore(ConnectionString(database, $"SSL Mode=VerifyFull;Root Certificate={_caPath}"), processHelper).Restore(new byte[] { 1, 2, 3 }.ToMemoryFile());

        Assert.Multiple(() =>
        {
            Assert.That(processHelper.EnvironmentVariables!["PGSSLMODE"], Is.EqualTo("verify-full"));
            Assert.That(processHelper.EnvironmentVariables!["PGSSLROOTCERT"], Is.EqualTo(_caPath));
        });
    }

    // the restore's connection asks for verification, so a certificate another CA signed is refused before anything is done
    [Test]
    public async Task A_Restore_Verifying_The_Certificate_Refuses_A_Ca_It_Was_Not_Given()
    {
        var processHelper = new CapturingProcessHelper();

        var ex = await Assert.CatchAsync(() => Restore(ConnectionString("restore_target", $"SSL Mode=VerifyFull;Root Certificate={_otherCaPath}"), processHelper)
            .Restore(new byte[] { 1, 2, 3 }.ToMemoryFile()));

        Assert.Multiple(() =>
        {
            Assert.That(ex, Is.InstanceOf<NpgsqlException>().Or.InstanceOf<System.Security.Authentication.AuthenticationException>());
            Assert.That(processHelper.FileName, Is.Null);
        });
    }
}

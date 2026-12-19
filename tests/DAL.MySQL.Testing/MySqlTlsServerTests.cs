using MySqlConnector;
using NUnit.Framework;
using Regira.DAL.MySQL.Models;
using Regira.DAL.MySQL.Services;
using Testcontainers.MySql;

namespace DAL.MySQL.Testing;

/// <summary>
/// <see cref="SQLDumpManager"/> against a MySQL server that refuses connections without TLS and presents the
/// self-signed certificate MySQL makes on first start: the configured TLS settings decide, end to end.
/// </summary>
/// <remarks>
/// Gated like <c>tests\DAL.PostgreSQL.Testing</c>: skipped unless <c>REGIRA_PROVIDER_TESTS=containers</c> is set, and
/// skipped rather than failed when Docker is unavailable.
/// </remarks>
[TestFixture]
[Category("Containers")]
public class MySqlTlsServerTests
{
    private MySqlContainer? _container;
    private string _connectionString = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("REGIRA_PROVIDER_TESTS"), "containers", StringComparison.OrdinalIgnoreCase))
        {
            Assert.Ignore("Skipped: set REGIRA_PROVIDER_TESTS=containers to run container-backed tests.");
        }
        try
        {
            _container = new MySqlBuilder("mysql:8.4")
                .WithUsername("root")
                .WithCommand("--require-secure-transport=ON")
                .Build();
            await _container.StartAsync();
        }
        catch (Exception ex)
        {
            Assert.Ignore($"MySQL container could not start (Docker unavailable?): {ex.Message}");
        }
        _connectionString = _container!.GetConnectionString();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        if (_container != null) await _container.DisposeAsync();
    }

    private static Task<SQLDumpManager.Result> Run(string connectionString)
        => new SQLDumpManager(MySqlSettings.FromConnectionString(connectionString), null).CorrectQuerySequence("CREATE TABLE t (id int);");

    // the server takes TLS connections only: one without it is refused, so what follows reached it over TLS
    [Test]
    public async Task The_Server_Refuses_A_Connection_Without_Tls()
    {
        await using var cn = new MySqlConnection($"{_connectionString};SslMode=None");

        await Assert.ThrowsAsync<MySqlException>(() => cn.OpenAsync());
    }

    // a server that requires TLS is reached, the dump manager's query connection included
    [TestCase("Required")]
    [TestCase("Preferred")]
    public async Task A_Server_Requiring_Tls_Is_Reached_With_The_Configured_Mode(string sslMode)
    {
        var result = await Run($"{_connectionString};SslMode={sslMode}");

        Assert.That(result.Failed, Is.Empty);
        Assert.That(result.Output, Does.Contain("CREATE TABLE t"));
    }

    // asked to verify the server's certificate, a self-signed one is refused
    [Test]
    public async Task Verification_Refuses_A_Certificate_It_Does_Not_Trust()
        => await Assert.ThrowsAsync<MySqlException>(() => Run($"{_connectionString};SslMode=VerifyCA"));
}

using MySqlConnector;
using NUnit.Framework;
using Regira.Entities.Keywords;
using Testcontainers.MySql;

namespace DAL.MySQL.Testing;

/// <summary>
/// The keyword patterns of <see cref="QKeywordHelper"/> on MySQL, which has no EF Core provider in this repository: a
/// keyword's own <c>%</c>, <c>_</c>, <c>[</c> and <c>\</c> match as text with <see cref="QKeyword.LikeEscape"/> as the
/// LIKE escape character, as an EF Core provider passes it.
/// </summary>
[TestFixture]
[Category("Containers")]
public class MySqlLikeEscapeTests
{
    private MySqlContainer? _container;
    private string _connectionString = null!;

    private static readonly string[] Titles = ["50% off", "500 off", "a_b", "axb", "[x] tag", "x tag", @"back\slash", "backslash", @"back\\slash"];

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("REGIRA_PROVIDER_TESTS"), "containers", StringComparison.OrdinalIgnoreCase))
        {
            Assert.Ignore("Skipped: set REGIRA_PROVIDER_TESTS=containers to run container-backed tests.");
        }
        try
        {
            _container = new MySqlBuilder("mysql:8.4").Build();
            await _container.StartAsync();
        }
        catch (Exception ex)
        {
            Assert.Ignore($"MySQL container could not start (Docker unavailable?): {ex.Message}");
        }
        _connectionString = _container!.GetConnectionString();
        await using var cn = new MySqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var create = new MySqlCommand("CREATE TABLE widgets (title varchar(64) NOT NULL)", cn);
        await create.ExecuteNonQueryAsync();
        foreach (var title in Titles)
        {
            await using var insert = new MySqlCommand("INSERT INTO widgets VALUES (@t)", cn);
            insert.Parameters.AddWithValue("@t", title);
            await insert.ExecuteNonQueryAsync();
        }
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        if (_container != null) await _container.DisposeAsync();
    }

    private async Task<List<string>> Like(string pattern)
    {
        await using var cn = new MySqlConnection(_connectionString);
        await cn.OpenAsync();
        await using var cmd = new MySqlCommand("SELECT title FROM widgets WHERE title LIKE @p ESCAPE @e", cn);
        cmd.Parameters.AddWithValue("@p", pattern);
        cmd.Parameters.AddWithValue("@e", QKeyword.LikeEscape);
        var titles = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            titles.Add(reader.GetString(0));
        }
        return titles;
    }

    [TestCase("50%*", "50% off")]
    [TestCase("a_b*", "a_b")]
    [TestCase("[x]*", "[x] tag")]
    [TestCase(@"back\slash*", @"back\slash")]
    [TestCase("*_b", "a_b")]
    public async Task A_Keywords_Own_Wildcards_Match_As_Text(string keyword, string expected)
    {
        var kw = new QKeywordHelper(new QKeywordHelperOptions { ApplyNormalize = false }).ParseKeyword(keyword);

        Assert.That(await Like(kw.TrimmedQ!), Is.EqualTo(new[] { expected }));
    }

    [Test]
    public async Task The_Documented_Wildcard_Still_Matches_Any_Text()
    {
        var kw = new QKeywordHelper(new QKeywordHelperOptions { ApplyNormalize = false }).ParseKeyword("*off");

        Assert.That(await Like(kw.TrimmedQ!), Is.EquivalentTo(new[] { "50% off", "500 off" }));
    }
}

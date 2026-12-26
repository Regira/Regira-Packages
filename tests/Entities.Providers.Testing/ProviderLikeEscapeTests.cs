using Entities.Providers.Testing.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Regira.Entities.Keywords;

namespace Entities.Providers.Testing;

/// <summary>
/// A keyword's own <c>%</c>, <c>_</c>, <c>[</c> and <c>\</c> match as text on every provider: the patterns
/// <see cref="QKeywordHelper"/> builds escape them with <see cref="QKeyword.LikeEscape"/>, and the query passes it as
/// the LIKE escape character. Only the <c>*</c> at a keyword's start or end is a wildcard.
/// </summary>
[TestFixtureSource(typeof(ProviderFixtureSource))]
[NonParallelizable]
public class ProviderLikeEscapeTests(DbProvider provider)
{
    private ProviderHarness _harness = null!;
    private ServiceProvider _serviceProvider = null!;
    private WidgetContext _dbContext = null!;

    private static readonly string[] Titles =
    [
        "50% off", "500 off", "a_b", "axb", "[x] tag", "x tag", @"back\slash", "backslash", "back\\\\slash"
    ];

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _harness = new ProviderHarness(provider);
        await _harness.InitializeAsync();
        _serviceProvider = _harness.BuildServiceProvider();
        _dbContext = _serviceProvider.GetRequiredService<WidgetContext>();
        await _dbContext.Database.EnsureCreatedAsync();
        _dbContext.Widgets.AddRange(Titles.Select(title => new Widget { Title = title, Created = DateTime.UtcNow }));
        await _dbContext.SaveChangesAsync();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        // Null when the container provider was skipped in OneTimeSetUp.
        if (_dbContext is not null)
        {
            await _dbContext.DisposeAsync();
        }
        if (_serviceProvider is not null)
        {
            await _serviceProvider.DisposeAsync();
        }
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    [TestCase("50%*", "50% off")]
    [TestCase("a_b*", "a_b")]
    [TestCase("[x]*", "[x] tag")]
    [TestCase(@"back\slash*", @"back\slash")]
    [TestCase("*_b", "a_b")]
    public async Task A_Keywords_Own_Wildcards_Match_As_Text(string keyword, string expected)
    {
        var kw = new QKeywordHelper(new QKeywordHelperOptions { ApplyNormalize = false }).ParseKeyword(keyword);

        var titles = await _dbContext.Widgets.Where(x => EF.Functions.Like(x.Title!, kw.TrimmedQ!, QKeyword.LikeEscape))
            .Select(x => x.Title).ToListAsync();

        Assert.That(titles, Is.EqualTo(new[] { expected }));
    }

    // the documented wildcard still works: a * at the start or end
    [Test]
    public async Task The_Documented_Wildcard_Still_Matches_Any_Text()
    {
        var kw = new QKeywordHelper(new QKeywordHelperOptions { ApplyNormalize = false }).ParseKeyword("*off");

        var titles = await _dbContext.Widgets.Where(x => EF.Functions.Like(x.Title!, kw.TrimmedQ!, QKeyword.LikeEscape))
            .Select(x => x.Title).ToListAsync();

        Assert.That(titles, Is.EquivalentTo(new[] { "50% off", "500 off" }));
    }

    // without escaping, the same keywords are patterns: what the option turns off
    [TestCase("50%*", 2)]
    [TestCase("a_b*", 2)]
    public async Task Unescaped_The_Keywords_Own_Wildcards_Act_As_Wildcards(string keyword, int expected)
    {
        var kw = new QKeywordHelper(new QKeywordHelperOptions { ApplyNormalize = false, EscapeLikeWildcards = false }).ParseKeyword(keyword);

        var count = await _dbContext.Widgets.CountAsync(x => EF.Functions.Like(x.Title!, kw.TrimmedQ!, QKeyword.LikeEscape));

        Assert.That(count, Is.EqualTo(expected));
    }
}

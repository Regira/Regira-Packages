using System.Linq.Expressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Regira.Entities.EFcore.Extensions;
using Regira.Entities.EFcore.QueryBuilders.GlobalFilterBuilders;
using Regira.Entities.Keywords;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Testing.Library.Contoso;
using Testing.Library.Data;

namespace Entities.Testing;

// Every keyword adds a predicate, and EF Core translates a query recursively: an unbounded keyword count overflows the
// stack, which no handler can catch. Parse refuses a search over the limits as invalid input (a 400 over HTTP), and the
// filters require all keywords in one balanced predicate, so a query's depth grows with log2 of the keyword count.
// The queries translated and run here hold at most 32 keywords, the default limit; the depth case builds the trees of
// longer ones but never translates them. The worst valid request, 32 search objects of 32 keywords, runs over HTTP in
// Entities.Web.Testing.
[TestFixture]
public class KeywordLimitTests
{
    private SqliteConnection _connection = null!;
    private ContosoContext _db = null!;
    private readonly QKeywordHelper _qHelper = new();

    private static string Keywords(int count) => string.Join(" ", Enumerable.Range(0, count).Select(i => $"k{i:00}"));

    [SetUp]
    public async Task Setup()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        _connection.Open();
        _db = new ContosoContext(new DbContextOptionsBuilder<ContosoContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();

        // normalized columns are populated explicitly: this fixture exercises the query, not the primers
        _db.Set<Department>().AddRange(
            new Department { Title = "Every term", NormalizedTitle = "Every term", NormalizedContent = Keywords(32) },
            new Department { Title = "All but the last", NormalizedTitle = "All but the last", NormalizedContent = Keywords(31) });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        _db.Dispose();
        _connection.Close();
    }

    [Test]
    public void Parse_Takes_32_Keywords_By_Default()
    {
        Assert.That(_qHelper.Parse(Keywords(32)), Has.Count.EqualTo(32));
    }

    [Test]
    public void Parse_Refuses_A_33rd_Keyword()
    {
        var ex = Assert.Throws<EntityInputException<ParsedKeywordCollection>>(() => _qHelper.Parse(Keywords(33)));

        Assert.That(ex!.Errors, Has.Count.EqualTo(1));
        Assert.That(ex.Errors[0].Key, Is.EqualTo("Q"));
        Assert.That(ex.Errors[0].Args!["max"], Is.EqualTo(32));
    }

    [Test]
    public void Parse_Counts_Keywords_Not_Spaces()
    {
        // repeated spaces split into no empty keywords, so they do not count towards the limit
        var spaced = string.Join("   ", Enumerable.Range(0, 32).Select(i => $"k{i:00}"));
        Assert.That(_qHelper.Parse(spaced), Has.Count.EqualTo(32));
    }

    [Test]
    public void Parse_Refuses_A_Search_Text_Over_1000_Characters()
    {
        Assert.That(_qHelper.Parse(new string('a', 1000)), Has.Count.EqualTo(1));

        var ex = Assert.Throws<EntityInputException<ParsedKeywordCollection>>(() => _qHelper.Parse(new string('a', 1001)));
        Assert.That(ex!.Errors[0].Key, Is.EqualTo("Q"));
        Assert.That(ex.Errors[0].Args!["max"], Is.EqualTo(1000));
    }

    [Test]
    public void Raised_Limits_Are_Honoured()
    {
        var qHelper = new QKeywordHelper(new QKeywordHelperOptions { MaxKeywords = 40, MaxLength = 2000 });

        Assert.That(qHelper.Parse(Keywords(40)), Has.Count.EqualTo(40));
        Assert.That(qHelper.Parse(new string('a', 2000)), Has.Count.EqualTo(1));
        var ex = Assert.Throws<EntityInputException<ParsedKeywordCollection>>(() => qHelper.Parse(Keywords(41)));
        Assert.That(ex!.Errors[0].Args!["max"], Is.EqualTo(40));
    }

    [Test]
    public async Task At_The_Limit_Every_Keyword_Must_Match()
    {
        var results = await _db.Set<Department>().FilterQ(_qHelper.Parse(Keywords(32))).ToListAsync();

        Assert.That(results.Select(x => x.Title), Is.EqualTo(new[] { "Every term" }));
    }

    [Test]
    public async Task Title_Filters_Require_Every_Keyword()
    {
        var keywords = _qHelper.Parse("Every term");

        var titled = await _db.Set<Department>().FilterTitle(_qHelper.Parse("Every* *term")).ToListAsync();
        var normalized = await _db.Set<Department>().FilterNormalizedTitle(keywords).ToListAsync();
        var none = await _db.Set<Department>().FilterNormalizedTitle(_qHelper.Parse("Every last")).ToListAsync();

        Assert.That(titled.Select(x => x.Title), Is.EqualTo(new[] { "Every term" }));
        Assert.That(normalized.Select(x => x.Title), Is.EqualTo(new[] { "Every term" }));
        Assert.That(none, Is.Empty);
    }

    [Test]
    public void One_Predicate_Matches_What_Chained_Wheres_Match()
    {
        var keywords = _qHelper.Parse(Keywords(5));
        var chained = _db.Set<Department>().AsQueryable();
        foreach (var q in keywords)
        {
            chained = chained.Where(x => EF.Functions.Like(x.NormalizedContent!, q.QW!, QKeyword.LikeEscape));
        }
        var combined = _db.Set<Department>().FilterQ(keywords);

        // same WHERE clause: every keyword AND-ed, each a LIKE on its own parameter
        Assert.That(Where(combined.ToQueryString()), Is.EqualTo(Where(chained.ToQueryString())));
    }

    [Test]
    public void The_Predicate_Deepens_With_Log2_Of_The_Keyword_Count()
    {
        // building the trees only: neither query is translated, so neither depth is put to the stack here
        var chained = _db.Set<Department>().AsQueryable();
        foreach (var q in _qHelper.Parse(Keywords(32)))
        {
            chained = chained.Where(x => EF.Functions.Like(x.NormalizedContent!, q.QW!, QKeyword.LikeEscape));
        }
        var one = Depth(_db.Set<Department>().FilterQ(_qHelper.Parse("k00")).Expression);
        var atLimit = Depth(_db.Set<Department>().FilterQ(_qHelper.Parse(Keywords(32))).Expression);
        var many = new ParsedKeywordCollection(Enumerable.Range(0, 1024).Select(i => _qHelper.ParseKeyword($"k{i}")), null);
        var atMany = Depth(_db.Set<Department>().FilterQ(many).Expression);

        Assert.That(atLimit, Is.LessThanOrEqualTo(one + 5), "32 keywords are 5 AndAlso levels");
        Assert.That(atMany, Is.LessThanOrEqualTo(one + 10), "1024 keywords are 10 AndAlso levels");
        Assert.That(atLimit, Is.LessThan(Depth(chained.Expression)));
    }

    [Test]
    public void Blank_Text_Parses_To_No_Keywords()
    {
        Assert.That(_qHelper.Parse(null), Is.Empty);
        Assert.That(_qHelper.Parse(""), Is.Empty);
        Assert.That(_qHelper.Parse("    "), Is.Empty);
    }

    [Test]
    public void Only_A_Space_Separates_Keywords()
    {
        // tabs and line breaks are part of a keyword, so they can only make fewer keywords, never more
        Assert.That(_qHelper.Parse("a\tb\nc"), Has.Count.EqualTo(1));
    }

    [Test]
    public void The_Normalized_Content_Filter_Matches_What_Chained_Wheres_Match()
    {
        var so = new SearchObject { Q = Keywords(5) };
        var chained = (IQueryable<IHasNormalizedContent>)_db.Set<Department>();
        foreach (var q in _qHelper.Parse(so.Q))
        {
            chained = chained.Where(x => EF.Functions.Like(x.NormalizedContent, q.QW, QKeyword.LikeEscape));
        }
        var built = new FilterHasNormalizedContentQueryBuilder(_qHelper).Build(_db.Set<Department>(), so);

        Assert.That(Where(built.ToQueryString()), Is.EqualTo(Where(chained.ToQueryString())));
    }

    [Test]
    public void Title_Filters_Match_What_Chained_Wheres_Match()
    {
        var keywords = _qHelper.Parse("Every* term *last");
        var title = _db.Set<Department>().AsQueryable();
        var normalizedTitle = _db.Set<Department>().AsQueryable();
        foreach (var q in keywords)
        {
            title = q.HasWildcard
                ? title.Where(x => EF.Functions.Like(x.Title!, q.Q!, QKeyword.LikeEscape))
                : title.Where(x => x.Title == q.Keyword);
            normalizedTitle = q.HasWildcard
                ? normalizedTitle.Where(x => EF.Functions.Like(x.NormalizedTitle!, q.Q!, QKeyword.LikeEscape))
                : normalizedTitle.Where(x =>
                    x.NormalizedTitle == q.Normalized || x.NormalizedTitle!.Contains($" {q.Normalized}") ||
                    x.NormalizedTitle!.Contains($"{q.Normalized} "));
        }

        Assert.That(Where(_db.Set<Department>().FilterTitle(keywords).ToQueryString()), Is.EqualTo(Where(title.ToQueryString())));
        Assert.That(Where(_db.Set<Department>().FilterNormalizedTitle(keywords).ToQueryString()), Is.EqualTo(Where(normalizedTitle.ToQueryString())));
    }

    private static string Where(string sql) => sql[sql.IndexOf("WHERE", StringComparison.Ordinal)..];

    private static int Depth(Expression expression)
    {
        var visitor = new DepthVisitor();
        visitor.Visit(expression);
        return visitor.Max;
    }

    private sealed class DepthVisitor : ExpressionVisitor
    {
        private int _current;
        public int Max { get; private set; }

        public override Expression? Visit(Expression? node)
        {
            if (node == null)
            {
                return null;
            }
            _current++;
            Max = Math.Max(Max, _current);
            var result = base.Visit(node);
            _current--;
            return result;
        }
    }
}

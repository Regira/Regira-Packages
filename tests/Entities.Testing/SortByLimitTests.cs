using System.Linq.Expressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.DependencyInjection.QueryBuilders;
using Regira.Entities.EFcore.Extensions;
using Regira.Entities.EFcore.QueryBuilders;
using Regira.Entities.EFcore.Services;
using Regira.Entities.Models;
using Regira.Entities.QueryBuilders.Abstractions;
using Testing.Library.Contoso;
using Testing.Library.Data;

namespace Entities.Testing;

// Every sort value adds an OrderBy or ThenBy call, and EF Core translates a query recursively: an unbounded sortBy list
// overflows the stack, which no handler can catch. The query builder refuses a list over EntityQueryOptions.MaxSortValues
// (16 unless the app sets it) as invalid input (a 400 over HTTP) before it calls the sort builder, so a direct caller of
// the entity service is covered too. No case here translates a deep query: the refused lists never reach the sort builder, and the depth case only
// builds an expression tree.
[TestFixture]
public class SortByLimitTests
{
    public enum DepartmentSortBy { Title, TitleDesc, Started, StartedDesc, Id }

    private SqliteConnection _connection = null!;
    private ContosoContext _db = null!;
    private int _sortCalls;

    [SetUp]
    public async Task Setup()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        _connection.Open();
        _db = new ContosoContext(new DbContextOptionsBuilder<ContosoContext>().UseSqlite(_connection).Options);
        await _db.Database.EnsureCreatedAsync();
        _db.Set<Department>().AddRange(
            new Department { Title = "Bravo", StartDate = new DateTime(2026, 1, 1) },
            new Department { Title = "Alpha", StartDate = new DateTime(2026, 1, 2) },
            new Department { Title = "Alpha", StartDate = new DateTime(2026, 1, 3) });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        _sortCalls = 0;
    }

    [TearDown]
    public void TearDown()
    {
        _db.Dispose();
        _connection.Close();
    }

    private QueryBuilder<Department, int, SearchObject<int>, DepartmentSortBy, EntityIncludes> CreateQueryBuilder(int? maxSortValues = null)
        => new([], sortedQueryBuilder: new SortedQueryBuilder<Department, int, DepartmentSortBy>((query, sortBy) =>
        {
            _sortCalls++;
            return sortBy switch
            {
                DepartmentSortBy.Title => query.OrderOrThenBy(x => x.Title),
                DepartmentSortBy.TitleDesc => query.OrderOrThenByDescending(x => x.Title),
                DepartmentSortBy.Started => query.OrderOrThenBy(x => x.StartDate),
                DepartmentSortBy.StartedDesc => query.OrderOrThenByDescending(x => x.StartDate),
                _ => query.OrderOrThenBy(x => x.Id)
            };
        }))
        {
            QueryOptions = maxSortValues == null ? null : new EntityQueryOptions { MaxSortValues = maxSortValues.Value }
        };

    private EntityReadService<ContosoContext, Department, int, SearchObject<int>, DepartmentSortBy, EntityIncludes> CreateService(int? maxSortValues = null)
        => new(_db, CreateQueryBuilder(maxSortValues), []);

    /// <summary>A consumer's own builder, constructed with the base constructor it always had.</summary>
    public class DerivedQueryBuilder(IEnumerable<IGlobalFilteredQueryBuilder> globalFilters)
        : QueryBuilder<Department, int, SearchObject<int>, DepartmentSortBy, EntityIncludes>(globalFilters);

    private static DepartmentSortBy[] SortBy(int count)
        => Enumerable.Range(0, count).Select(i => (DepartmentSortBy)(i % 5)).ToArray();

    [Test]
    public async Task At_The_Limit_The_Values_Order_Left_To_Right()
    {
        // Title, then StartedDesc decide the order; the 14 values after them change nothing
        var items = await CreateService().List([null], [DepartmentSortBy.Title, DepartmentSortBy.StartedDesc, .. SortBy(14)]);

        Assert.That(items.Select(x => (x.Title, x.StartDate.Day)), Is.EqualTo(new[] { ("Alpha", 3), ("Alpha", 2), ("Bravo", 1) }));
    }

    [Test]
    public async Task The_Entity_Service_Refuses_A_17th_Value()
    {
        var ex = await Assert.ThrowsAsync<EntityInputException<Department>>(() => CreateService().List([null], SortBy(17)));

        Assert.That(ex!.Errors, Has.Count.EqualTo(1));
        Assert.That(ex.Errors[0].Key, Is.EqualTo("sortBy"));
        Assert.That(ex.Errors[0].Message, Is.EqualTo("A request takes at most 16 sort values."));
        Assert.That(ex.Errors[0].Args!["max"], Is.EqualTo(16));
    }

    [TestCase(20)]
    [TestCase(2)]
    public async Task A_Configured_Limit_Replaces_The_Default(int max)
    {
        var service = CreateService(max);

        Assert.That(await service.List([null], SortBy(max)), Has.Count.EqualTo(3));
        var ex = await Assert.ThrowsAsync<EntityInputException<Department>>(() => service.List([null], SortBy(max + 1)));
        Assert.That(ex!.Errors[0].Args!["max"], Is.EqualTo(max));
        Assert.That(ex.Errors[0].Message, Is.EqualTo($"A request takes at most {max} sort values."));
    }

    [Test]
    public void The_Registration_Gives_The_Configured_Limit_To_A_Builder_That_Derives_From_QueryBuilder()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new EntityQueryOptions { MaxSortValues = 20 });
        services.AddDefaultQueryBuilder<Department, int, SearchObject<int>, DepartmentSortBy, EntityIncludes>();
        using var defaults = services.BuildServiceProvider();
        var derived = new ServiceCollection();
        derived.AddSingleton(new EntityQueryOptions { MaxSortValues = 20 });
        derived.UseQueryBuilder<Department, int, SearchObject<int>, DepartmentSortBy, EntityIncludes, DerivedQueryBuilder>();
        using var custom = derived.BuildServiceProvider();

        var fromDefault = (QueryBuilder<Department, int, SearchObject<int>, DepartmentSortBy, EntityIncludes>)defaults
            .GetRequiredService<IQueryBuilder<Department, int, SearchObject<int>, DepartmentSortBy, EntityIncludes>>();
        var fromDerived = (DerivedQueryBuilder)custom
            .GetRequiredService<IQueryBuilder<Department, int, SearchObject<int>, DepartmentSortBy, EntityIncludes>>();

        Assert.That(fromDefault.QueryOptions?.MaxSortValues, Is.EqualTo(20));
        Assert.That(fromDerived.QueryOptions?.MaxSortValues, Is.EqualTo(20));
    }

    [Test]
    public void A_Builder_Constructed_Without_Options_Takes_The_Default()
    {
        var queryBuilder = new DerivedQueryBuilder([]);

        Assert.That(queryBuilder.QueryOptions, Is.Null);
        var ex = Assert.Throws<EntityInputException<Department>>(() => queryBuilder.SortByList(_db.Set<Department>(), null, SortBy(EntityQueryOptions.DefaultMaxSortValues + 1), null));
        Assert.That(ex!.Errors[0].Args!["max"], Is.EqualTo(EntityQueryOptions.DefaultMaxSortValues));
    }

    [Test]
    public void The_Refusal_Comes_Before_The_Sort_Builder_Runs()
    {
        // a list long enough to overflow the stack if it were translated: refused without building one ordering call
        Assert.Throws<EntityInputException<Department>>(() => CreateQueryBuilder().Query(_db.Set<Department>(), [null], SortBy(10_000), null, null));

        Assert.That(_sortCalls, Is.Zero);
    }

    [Test]
    public void No_Value_Sorts_Once_With_Null()
    {
        CreateQueryBuilder().SortByList(_db.Set<Department>(), null, [], null);
        CreateQueryBuilder().SortByList(_db.Set<Department>(), null, null, null);

        Assert.That(_sortCalls, Is.EqualTo(2));
    }

    [Test]
    public void Each_Value_Deepens_The_Query_By_One_Call()
    {
        // building the trees only, never translating them: this is the chain the limit bounds
        var queryBuilder = CreateQueryBuilder();
        var one = Depth(queryBuilder.SortByList(_db.Set<Department>(), null, SortBy(1), null).Expression);
        var atLimit = Depth(queryBuilder.SortByList(_db.Set<Department>(), null, SortBy(16), null).Expression);

        Assert.That(atLimit - one, Is.EqualTo(15));
    }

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

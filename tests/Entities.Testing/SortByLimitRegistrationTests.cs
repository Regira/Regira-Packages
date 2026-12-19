using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.DependencyInjection.QueryBuilders;
using Regira.Entities.EFcore.QueryBuilders;
using Regira.Entities.Models;
using Regira.Entities.QueryBuilders.Abstractions;
using Testing.Library.Contoso;

namespace Entities.Testing;

/// <summary>
/// How the sort limit reaches a query builder through its registration, and how <c>UseEntities</c> calls combine the
/// query settings they make.
/// </summary>
[TestFixture]
public class SortByLimitRegistrationTests
{
    private interface IMissing;

    /// <summary>A consumer's builder with two public constructors: the container picks the longest it can satisfy.</summary>
    public class TwoCtorBuilder : QueryBuilder<Department, int, SearchObject<int>, EntitySortBy, EntityIncludes>
    {
        public bool Sorted { get; }
        public TwoCtorBuilder(IEnumerable<IGlobalFilteredQueryBuilder> globalFilters) : base(globalFilters) { }
        public TwoCtorBuilder(IEnumerable<IGlobalFilteredQueryBuilder> globalFilters, ISortedQueryBuilder<Department, int, EntitySortBy> sorted)
            : base(globalFilters, sortedQueryBuilder: sorted) => Sorted = true;
    }

    /// <summary>A consumer's builder whose dependency is not registered.</summary>
    private class NeedyBuilder(IEnumerable<IGlobalFilteredQueryBuilder> globalFilters, IMissing missing)
        : QueryBuilder<Department, int, SearchObject<int>, EntitySortBy, EntityIncludes>(globalFilters)
    {
        public IMissing Missing { get; } = missing;
    }

    private static IQueryBuilder<Department, int, SearchObject<int>, EntitySortBy, EntityIncludes> Resolve(IServiceProvider provider)
        => provider.GetRequiredService<IQueryBuilder<Department, int, SearchObject<int>, EntitySortBy, EntityIncludes>>();

    [Test]
    public void A_Builder_With_Two_Constructors_Is_Built_By_The_Container_And_Gets_The_Limit()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new EntityQueryOptions { MaxSortValues = 20 });
        services.AddSingleton<ISortedQueryBuilder<Department, int, EntitySortBy>>(new SortedQueryBuilder<Department, int, EntitySortBy>((q, _) => q));

        services.UseQueryBuilder<Department, int, SearchObject<int>, EntitySortBy, EntityIncludes, TwoCtorBuilder>();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
        var builder = (TwoCtorBuilder)Resolve(provider);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(builder.Sorted, Is.True);
            Assert.That(builder.QueryOptions?.MaxSortValues, Is.EqualTo(20));
        }
    }

    [Test]
    public void A_Builder_With_A_Missing_Dependency_Fails_The_Build()
    {
        var services = new ServiceCollection();
        services.UseQueryBuilder<Department, int, SearchObject<int>, EntitySortBy, EntityIncludes, NeedyBuilder>();

        var ex = Assert.Throws<AggregateException>(() => services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true }));
        Assert.That(ex!.ToString(), Does.Contain(nameof(IMissing)));
    }

    [Test]
    public void A_Factory_Builder_Gets_The_Limit()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new EntityQueryOptions { MaxSortValues = 20 });
        services.UseQueryBuilder<Department, int, SearchObject<int>, EntitySortBy, EntityIncludes, TwoCtorBuilder>(_ => new TwoCtorBuilder([]));
        using var provider = services.BuildServiceProvider();

        Assert.That(((TwoCtorBuilder)Resolve(provider)).QueryOptions?.MaxSortValues, Is.EqualTo(20));
    }

    // each UseEntities call changes only what it sets, in any order
    [Test]
    public void A_Later_Call_Setting_The_Archived_Filter_Keeps_The_Sort_Limit()
    {
        var services = new ServiceCollection();
        services.UseEntities(o => o.MaxSortValues = 32);
        services.UseEntities(o => o.DefaultArchivedFilter = ArchivedFilter.Included);

        var options = services.BuildServiceProvider().GetRequiredService<EntityQueryOptions>();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.MaxSortValues, Is.EqualTo(32));
            Assert.That(options.DefaultArchivedFilter, Is.EqualTo(ArchivedFilter.Included));
        }
    }

    [Test]
    public void A_Later_Call_Setting_The_Sort_Limit_Keeps_The_Archived_Filter()
    {
        var services = new ServiceCollection();
        services.UseEntities(o => o.DefaultArchivedFilter = ArchivedFilter.Included);
        services.UseEntities(o => o.MaxSortValues = 8);

        var options = services.BuildServiceProvider().GetRequiredService<EntityQueryOptions>();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.MaxSortValues, Is.EqualTo(8));
            Assert.That(options.DefaultArchivedFilter, Is.EqualTo(ArchivedFilter.Included));
        }
    }

    [Test]
    public void Three_Calls_Keep_What_Each_Set_And_The_Last_Value_Wins()
    {
        var services = new ServiceCollection();
        services.UseEntities(o => { o.MaxSortValues = 32; o.DefaultArchivedFilter = ArchivedFilter.Only; });
        services.UseEntities(o => o.DefaultArchivedFilter = ArchivedFilter.Included);
        services.UseEntities(o => o.SetPageSize(10));

        var options = services.BuildServiceProvider().GetRequiredService<EntityQueryOptions>();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.MaxSortValues, Is.EqualTo(32));
            Assert.That(options.DefaultArchivedFilter, Is.EqualTo(ArchivedFilter.Included));
            Assert.That(services.Count(s => s.ServiceType == typeof(EntityQueryOptions)), Is.EqualTo(1));
        }
    }

    // 0 takes no sort value from a request, while the default order still applies; below 0 is no limit at all
    [Test]
    public void A_Negative_Limit_Is_Refused_And_Zero_Is_Taken()
    {
        var services = new ServiceCollection();

        using (Assert.EnterMultipleScope())
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => services.UseEntities(o => o.MaxSortValues = -1));
            Assert.DoesNotThrow(() => services.UseEntities(o => o.MaxSortValues = 0));
            Assert.DoesNotThrow(() => new EntityQueryOptions { MaxSortValues = 0 }.ThrowIfTooManySortValues<Department>(0));
        }
    }
}

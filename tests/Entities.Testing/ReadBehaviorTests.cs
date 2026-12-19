using Entities.Testing.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Regira.DAL.Paging;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.Models;
using Regira.Entities.Services.Abstractions;
using Regira.Utilities;

namespace Entities.Testing;

[TestFixture]
public class ReadBehaviorTests
{
    private SqliteConnection _connection = null!;

    [SetUp]
    public void Setup()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        _connection.Open();
    }
    [TearDown]
    public void TearDown() => _connection.Close();

    private async Task<(ServiceProvider sp, int productId, List<EntityIncludes?> capturedIncludes)> BuildProvider(
        Action<Regira.Entities.DependencyInjection.ServiceCollections.Models.EntityServiceCollectionOptions>? configureOptions = null)
    {
        var captured = new List<EntityIncludes?>();
        var services = new ServiceCollection();
        services.AddDbContext<ProductContext>(db => db.UseSqlite(_connection));
        services.UseEntities<ProductContext>(o => configureOptions?.Invoke(o))
            .For<Product>(e =>
            {
                e.Includes((query, includes) =>
                {
                    captured.Add(includes);
                    return query;
                });
            });

        var sp = services.BuildServiceProvider();
        var dbContext = sp.GetRequiredService<ProductContext>();
        await dbContext.Database.EnsureCreatedAsync();
        var product = new Product { Title = "Read behavior test" };
        dbContext.Products.Add(product);
        await dbContext.SaveChangesAsync();
        return (sp, product.Id, captured);
    }

    [Test]
    public async Task Details_Applies_Max_Includes_By_Default()
    {
        var (sp, id, captured) = await BuildProvider();
        using var _ = sp;
        var service = sp.GetRequiredService<IEntityService<Product, int>>();

        var item = await service.Details(id);

        Assert.That(item, Is.Not.Null);
        Assert.That(captured, Has.Some.EqualTo(EnumUtility.GetMaxFlagValue<EntityIncludes>()));
    }

    // Shared paging clamp algorithm applied at the HTTP boundary (used by the MVC controllers)
    [TestCase(null, 10, 100, 10)]   // omitted → default
    [TestCase(0, 10, 100, 100)]     // explicit opt-out → max
    [TestCase(25, 10, 100, 25)]     // explicit within range
    [TestCase(999, 10, 100, 100)]   // explicit above max → clamped
    public void ApplyPagingDefaults_Clamps(int? requested, int? defaultSize, int? maxSize, int expected)
    {
        var pagingInfo = requested == null ? null : new PagingInfo { PageSize = requested };
        var result = pagingInfo.ApplyPagingDefaults(new EntityListOptions { DefaultPageSize = defaultSize, MaxPageSize = maxSize });
        Assert.That(result?.PageSize, Is.EqualTo(expected));
    }

    // a request is bounded even when nothing is configured: the built-in maximum
    [TestCase(null, null, null, EntityListOptions.DefaultMaxPageSize)]  // omitted, nothing configured → the built-in max
    [TestCase(0, null, null, EntityListOptions.DefaultMaxPageSize)]     // explicit opt-out → the built-in max
    [TestCase(1_000_000, null, null, EntityListOptions.DefaultMaxPageSize)]
    [TestCase(1_000_000, 10, null, EntityListOptions.DefaultMaxPageSize)] // only a default size: still capped
    [TestCase(5, null, null, 5)]
    [TestCase(1_000_000, null, int.MaxValue, 1_000_000)]               // the host lifts the cap explicitly
    public void ApplyPagingDefaults_Caps_A_Request_When_No_Maximum_Is_Configured(int? requested, int? defaultSize, int? maxSize, int expected)
    {
        var pagingInfo = requested == null ? null : new PagingInfo { PageSize = requested };
        var result = pagingInfo.ApplyPagingDefaults(new EntityListOptions { DefaultPageSize = defaultSize, MaxPageSize = maxSize });
        Assert.That(result?.PageSize, Is.EqualTo(expected));
    }

    // a maximum of 0 or below would read as "no maximum"; it is refused where it is configured, and int.MaxValue named
    [TestCase(0)]
    [TestCase(-1)]
    public void A_Maximum_Page_Size_Of_Zero_Or_Below_Is_Refused(int maxSize)
    {
        Assert.Multiple(() =>
        {
            Assert.That(() => new EntityListOptions { MaxPageSize = maxSize },
                Throws.InstanceOf<ArgumentOutOfRangeException>().With.Message.Contains("int.MaxValue"), "EntityListOptions");
            Assert.That(() => new Regira.Entities.DependencyInjection.ServiceCollections.Models.EntityServiceCollectionOptions(new ServiceCollection()).MaxPageSize = maxSize,
                Throws.InstanceOf<ArgumentOutOfRangeException>().With.Message.Contains("int.MaxValue"), "UseEntities options");
            Assert.That(() => new Regira.Entities.DependencyInjection.ServiceCollections.Models.EntityServiceCollectionOptions(new ServiceCollection()).SetPageSize(10, maxSize),
                Throws.InstanceOf<ArgumentOutOfRangeException>(), "SetPageSize");
        });
    }

    [Test]
    public void ApplyPagingDefaults_Without_Options_Caps_At_The_Built_In_Maximum()
    {
        Assert.That(((PagingInfo?)null).ApplyPagingDefaults(null)?.PageSize, Is.EqualTo(EntityListOptions.DefaultMaxPageSize));
        var pagingInfo = new PagingInfo { PageSize = 5, Page = 3 };
        Assert.That(pagingInfo.ApplyPagingDefaults(null), Is.EqualTo(new PagingInfo { PageSize = 5, Page = 3 }));
        Assert.That(new PagingInfo { PageSize = 5000 }.ApplyPagingDefaults(null)?.PageSize, Is.EqualTo(EntityListOptions.DefaultMaxPageSize));
    }
}

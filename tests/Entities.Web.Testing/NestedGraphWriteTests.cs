using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.Attributes;
using Regira.Entities.EFcore.Preppers;
using Regira.Entities.Preppers.Abstractions;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.Mapping.Abstractions;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Services.Abstractions;
using Regira.Entities.Web.Controllers.Abstractions;
using Regira.Entities.Web.Endpoints;
using Regira.Utilities;

namespace Entities.Web.Testing;

public class GraphSupplier : IEntity<int>
{
    public int Id { get; set; }
    public string? Title { get; set; }
}
public class GraphCategory : IEntity<int>
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public int? SupplierId { get; set; }
    public GraphSupplier? Supplier { get; set; }
}
public class GraphProduct : IEntity<int>
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public int? CategoryId { get; set; }
    public GraphCategory? Category { get; set; }
    /// <summary>Not declared with <c>Related()</c>.</summary>
    public ICollection<GraphLine>? Lines { get; set; }
    /// <summary>A many-to-many skip navigation, not declared.</summary>
    public ICollection<GraphTag>? Tags { get; set; }
}
public class GraphTag : IEntity<int>
{
    public int Id { get; set; }
    public string? Name { get; set; }
}
public class GraphLine : IEntity<int>
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public int GraphProductId { get; set; }
}
/// <summary>A child declared with <c>Related()</c> on <see cref="GraphOrder"/>, which itself refers to a category.</summary>
public class GraphOrderLine : IEntity<int>
{
    public int Id { get; set; }
    public int GraphOrderId { get; set; }
    public int? CategoryId { get; set; }
    public GraphCategory? Category { get; set; }
    /// <summary>Declared with a nested <c>Related()</c>, two levels below the order.</summary>
    public ICollection<GraphOrderLineNote>? Notes { get; set; }
}
public class GraphOrderLineNote : IEntity<int>
{
    public int Id { get; set; }
    public int GraphOrderLineId { get; set; }
    public string? Text { get; set; }
    public int? CategoryId { get; set; }
    public GraphCategory? Category { get; set; }
}
public class GraphOrder : IEntity<int>
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public ICollection<GraphOrderLine>? Lines { get; set; }
}
public class GraphAddress : IEntity<int>
{
    public int Id { get; set; }
    public string? Street { get; set; }
    public int? CountryId { get; set; }
    public GraphCountry? Country { get; set; }
}
public class GraphCountry : IEntity<int>
{
    public int Id { get; set; }
    public string? Name { get; set; }
}
/// <summary>Owned by <see cref="GraphAccount"/>, with a reference to a regular entity.</summary>
public class GraphPostal
{
    public string? Street { get; set; }
    public int? CountryId { get; set; }
    public GraphCountry? Country { get; set; }
}
public class GraphAccount : IEntity<int>
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public GraphPostal? Postal { get; set; }
}
/// <summary>The category's foreign key is a shadow property; the supplier's is not.</summary>
public class GraphShadowItem : IEntity<int>
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public GraphCategory? Category { get; set; }
    public int? SupplierId { get; set; }
    public GraphSupplier? Supplier { get; set; }
}
/// <summary>Mapped by constructor binding: no parameterless constructor. Counts its constructor calls.</summary>
public class GraphBrand : IEntity<int>
{
    public static int Constructed;
    public GraphBrand(int id, string? name)
    {
        Interlocked.Increment(ref Constructed);
        Id = id;
        Name = name;
    }
    public int Id { get; set; }
    public string? Name { get; set; }
}
/// <summary>The brand's foreign key is a shadow property.</summary>
public class GraphBrandedItem : IEntity<int>
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public GraphBrand? Brand { get; set; }
}
public enum GraphCodeKind { A, B }
/// <summary>A composite key the application assigns: <c>Kind.A</c> is 0, and a real key part.</summary>
public class GraphCode
{
    public GraphCodeKind Kind { get; set; }
    public int Number { get; set; }
    public string? Title { get; set; }
}
/// <summary>A key the application assigns, so a negative one names a real row.</summary>
public class GraphRegion
{
    public int Id { get; set; }
    public string? Name { get; set; }
}
public class GraphCodeRef : IEntity<int>
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public GraphCodeKind? CodeKind { get; set; }
    public int? CodeNumber { get; set; }
    public GraphCode? Code { get; set; }
    public int? RegionId { get; set; }
    public GraphRegion? Region { get; set; }
}
/// <summary>A one-to-one whose detail holds the person's key: the person is on the principal side.</summary>
public class GraphPerson : IEntity<int>
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public GraphPersonDetail? Detail { get; set; }
}
public class GraphPersonDetail : IEntity<int>
{
    public int Id { get; set; }
    public int PersonId { get; set; }
    public string? Bio { get; set; }
}
/// <summary>A one-to-one sharing the person's primary key: <c>Id</c> is also the foreign key.</summary>
public class GraphPassport : IEntity<int>
{
    public int Id { get; set; }
    public string? Number { get; set; }
    public GraphPerson? Person { get; set; }
}
/// <summary>Its items are written by a custom prepper that declares them.</summary>
public class GraphBasket : IEntity<int>
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public ICollection<GraphBasketItem>? Items { get; set; }
}
public class GraphBasketItem : IEntity<int>
{
    public int Id { get; set; }
    public int GraphBasketId { get; set; }
    public string? Title { get; set; }
    public int? CategoryId { get; set; }
    public GraphCategory? Category { get; set; }
}
/// <summary>An aggregate that declares its address as written with it.</summary>
public class GraphCustomer : IEntity<int>
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public int? AddressId { get; set; }
    [WriteNested]
    public GraphAddress? Address { get; set; }
}

public class GraphContext(DbContextOptions<GraphContext> options) : DbContext(options)
{
    public DbSet<GraphSupplier> Suppliers => Set<GraphSupplier>();
    public DbSet<GraphCategory> Categories => Set<GraphCategory>();
    public DbSet<GraphProduct> Products => Set<GraphProduct>();
    public DbSet<GraphLine> Lines => Set<GraphLine>();
    public DbSet<GraphOrder> Orders => Set<GraphOrder>();
    public DbSet<GraphOrderLine> OrderLines => Set<GraphOrderLine>();
    public DbSet<GraphAddress> Addresses => Set<GraphAddress>();
    public DbSet<GraphCustomer> Customers => Set<GraphCustomer>();
    public DbSet<GraphCountry> Countries => Set<GraphCountry>();
    public DbSet<GraphAccount> Accounts => Set<GraphAccount>();
    public DbSet<GraphShadowItem> ShadowItems => Set<GraphShadowItem>();
    public DbSet<GraphTag> Tags => Set<GraphTag>();
    public DbSet<GraphOrderLineNote> OrderLineNotes => Set<GraphOrderLineNote>();
    public DbSet<GraphCode> Codes => Set<GraphCode>();
    public DbSet<GraphRegion> Regions => Set<GraphRegion>();
    public DbSet<GraphCodeRef> CodeRefs => Set<GraphCodeRef>();
    public DbSet<GraphPerson> People => Set<GraphPerson>();
    public DbSet<GraphPersonDetail> PersonDetails => Set<GraphPersonDetail>();
    public DbSet<GraphPassport> Passports => Set<GraphPassport>();
    public DbSet<GraphBasket> Baskets => Set<GraphBasket>();
    public DbSet<GraphBasketItem> BasketItems => Set<GraphBasketItem>();
    public DbSet<GraphBrand> Brands => Set<GraphBrand>();
    public DbSet<GraphBrandedItem> BrandedItems => Set<GraphBrandedItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<GraphProduct>().HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.GraphProductId);
        modelBuilder.Entity<GraphProduct>().HasMany(x => x.Tags).WithMany();
        modelBuilder.Entity<GraphOrder>().HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.GraphOrderId);
        modelBuilder.Entity<GraphOrderLine>().HasMany(x => x.Notes).WithOne().HasForeignKey(x => x.GraphOrderLineId);
        modelBuilder.Entity<GraphAccount>().OwnsOne(x => x.Postal, postal => postal.HasOne(x => x.Country).WithMany().HasForeignKey(x => x.CountryId));
        modelBuilder.Entity<GraphShadowItem>().HasOne(x => x.Category).WithMany().HasForeignKey("CategoryId");
        modelBuilder.Entity<GraphCode>().HasKey(x => new { x.Kind, x.Number });
        modelBuilder.Entity<GraphRegion>().Property(x => x.Id).ValueGeneratedNever();
        modelBuilder.Entity<GraphCodeRef>().HasOne(x => x.Code).WithMany().HasForeignKey(x => new { x.CodeKind, x.CodeNumber });
        modelBuilder.Entity<GraphPerson>().HasOne(x => x.Detail).WithOne().HasForeignKey<GraphPersonDetail>(x => x.PersonId);
        modelBuilder.Entity<GraphPassport>().HasOne(x => x.Person).WithOne().HasForeignKey<GraphPassport>(x => x.Id);
        modelBuilder.Entity<GraphBasket>().HasMany(x => x.Items).WithOne().HasForeignKey(x => x.GraphBasketId);
        modelBuilder.Entity<GraphBrand>().Property(x => x.Id).ValueGeneratedNever();
        modelBuilder.Entity<GraphBrandedItem>().HasOne(x => x.Brand).WithMany().HasForeignKey("BrandId");
    }
}

/// <summary>Writes a basket's items itself, and declares them: the guard lets the navigation through.</summary>
public class GraphBasketItemsPrepper : IEntityPrepper<GraphBasket>, INestedWriteDeclaration
{
    public string NavigationName => nameof(GraphBasket.Items);
    public IEnumerable<INestedWriteDeclaration> ItemDeclarations => [];
    public Task Prepare(GraphBasket modified, GraphBasket? original, CancellationToken token = default) => Task.CompletedTask;
    public Task Prepare(object modified, object? original, CancellationToken token = default)
        => Prepare((GraphBasket)modified, original as GraphBasket, token);
}

/// <summary>Top-level and public because MVC only discovers controllers that are.</summary>
[Route("graph-products-controller")]
public class GraphProductsController : EntityControllerBase<GraphProduct>;

/// <summary>
/// A write saves its own entity and the navigations declared as written with it (<c>Related()</c>, the attachment
/// preppers, <see cref="WriteNestedAttribute"/>), nothing else: a nested object without a key is refused instead of
/// being inserted into its own table, an object with a key only sets the foreign key and leaves its row as it is, and
/// an undeclared collection leaves its rows alone. The same through the entity service, the mapped endpoints and a
/// controller, on add and on modify. <c>GraphCategory</c> has a prepper and a validator of its own, which a nested
/// write never runs.
/// </summary>
public class NestedGraphWriteTests
{
    private sealed class JsonMapper : IEntityMapper
    {
        public TTarget Map<TTarget>(object source) => JsonSerializer.Deserialize<TTarget>(JsonSerializer.Serialize(source))!;
        public TTarget Map<TSource, TTarget>(TSource source, TTarget target) => ObjectUtility.Fill(target, source!);
    }

    internal sealed class Counters
    {
        public int CategoryPrepped;
        public int CategoryValidated;
        /// <summary>What a prepper of the shadow-key item read with <c>Find(1)</c>.</summary>
        public string? CategoryFound;
        /// <summary>The category a validator saw on the item, as <c>id:title</c>.</summary>
        public string? CategorySeen;
    }

    private sealed class Host(WebApplication app, SqliteConnection connection) : IAsyncDisposable
    {
        public HttpClient Client { get; } = app.GetTestClient();
        public Counters Counters => app.Services.GetRequiredService<Counters>();
        public IServiceScope CreateScope() => app.Services.CreateScope();

        // seeded: supplier 1, category 1 "seeded" of supplier 1, product 1 "first" with line 1, product 2 "second" with
        // line 2, order 1 without lines. With controllers, GraphProduct is served by its controller: an entity with a
        // controller of its own is left off the mapped endpoints.
        public static async Task<Host> CreateAsync(bool controllers = false)
        {
            var connection = new SqliteConnection("Filename=:memory:");
            connection.Open();

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddDbContext<GraphContext>(db => db.UseSqlite(connection));
            builder.Services.AddSingleton<IEntityMapper, JsonMapper>();
            if (controllers)
            {
                builder.Services.AddControllers().AddApplicationPart(typeof(GraphProductsController).Assembly);
            }
            var counters = new Counters();
            builder.Services.AddSingleton(counters);
            builder.Services
                .UseEntities<GraphContext>(o => o.UseDefaults())
                .For<GraphProduct>(e =>
                {
                    e.Endpoints(o => o.UseDtos<GraphProduct, GraphProduct>());
                    e.Prepare(async (item, db) => await RepointCategory(item.Title, x => item.Category = x, db));
                    e.Prepare(item => RekeyCategory(item.Title, item.Category));
                    e.Validate(ctx => RefuseCategory2(ctx.Item.Title, ctx.Item.Category, (k, m) => ctx.AddError(k, m), counters));
                    // a rule written against the foreign key: clear-refuse1 may not use category 1
                    e.Validate(ctx =>
                    {
                        if (ctx.Item.Title == "clear-refuse1" && ctx.Item.CategoryId == 1)
                        {
                            ctx.AddError(nameof(GraphProduct.CategoryId), "Category 1 is not for this caller.");
                        }
                    });
                })
                .For<GraphOrder>(e =>
                {
                    e.Endpoints(o => o.UseDtos<GraphOrder, GraphOrder>());
                    e.Related<GraphOrderLine>(x => x.Lines, lines => lines.Related<GraphOrderLineNote>(x => x.Notes));
                })
                .For<GraphAccount>(e => e.Endpoints(o => o.Disable()))
                .For<GraphShadowItem>(e =>
                {
                    e.Endpoints(o => o.Disable());
                    e.Prepare(async (_, db) => counters.CategoryFound = (await db.Categories.FindAsync(1))?.Title);
                    e.Prepare(async (item, db) => await RepointCategory(item.Title, x => item.Category = x, db));
                    e.Prepare(item => RekeyCategory(item.Title, item.Category));
                    e.Validate(ctx => RefuseCategory2(ctx.Item.Title, ctx.Item.Category, (k, m) => ctx.AddError(k, m), counters));
                })
                .For<GraphBrandedItem>(e =>
                {
                    e.Endpoints(o => o.Disable());
                    e.Validate(ctx =>
                    {
                        if (ctx.Item.Brand?.Id == 2)
                        {
                            ctx.AddError(nameof(GraphBrandedItem.Brand), "Brand 2 is not for this caller.");
                        }
                    });
                })
                .For<GraphCodeRef>(e =>
                {
                    e.Endpoints(o => o.UseDtos<GraphCodeRef, GraphCodeRef>());
                    e.Includes((query, _) => query.Include(x => x.Code).Include(x => x.Region));
                })
                .For<GraphPerson>(e => e.Endpoints(o => o.Disable()))
                .For<GraphPassport>(e => e.Endpoints(o => o.Disable()))
                .For<GraphBasket>(e =>
                {
                    e.Endpoints(o => o.Disable());
                    e.AddPrepper<GraphBasketItemsPrepper>();
                })
                .For<GraphCustomer>(e => e.Endpoints(o => o.UseDtos<GraphCustomer, GraphCustomer>()))
                .For<GraphCategory>(e =>
                {
                    e.Endpoints(o => o.Disable());
                    e.Prepare(_ => counters.CategoryPrepped++);
                    e.Validate(_ => counters.CategoryValidated++);
                });

            var app = builder.Build();
            app.MapEntityEndpoints();
            if (controllers)
            {
                app.MapControllers();
            }

            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<GraphContext>();
                await db.Database.EnsureCreatedAsync();
                db.Suppliers.AddRange(new GraphSupplier { Id = 1, Title = "seeded" }, new GraphSupplier { Id = 2, Title = "other" });
                db.Categories.Add(new GraphCategory { Id = 1, Title = "seeded", SupplierId = 1 });
                db.Products.AddRange(
                    new GraphProduct { Id = 1, Title = "first", Lines = [new GraphLine { Id = 1, Title = "line of first" }] },
                    new GraphProduct { Id = 2, Title = "second", Lines = [new GraphLine { Id = 2, Title = "line of second" }] });
                db.Orders.Add(new GraphOrder { Id = 1, Title = "order" });
                db.Countries.Add(new GraphCountry { Id = 1, Name = "seeded" });
                db.Tags.Add(new GraphTag { Id = 1, Name = "seeded" });
                db.Codes.Add(new GraphCode { Kind = GraphCodeKind.A, Number = 5, Title = "seeded" });
                db.Regions.Add(new GraphRegion { Id = -5, Name = "seeded" });
                db.CodeRefs.Add(new GraphCodeRef { Id = 1, Title = "ref", CodeKind = GraphCodeKind.A, CodeNumber = 5, RegionId = -5 });
                db.People.AddRange(new GraphPerson { Id = 1, Name = "one", Detail = new GraphPersonDetail { Id = 1, Bio = "of one" } }, new GraphPerson { Id = 2, Name = "two" });
                db.Passports.Add(new GraphPassport { Id = 1, Number = "P1" });
                db.Brands.AddRange(new GraphBrand(1, "one"), new GraphBrand(2, "two"));
                await db.SaveChangesAsync();
            }

            await app.StartAsync();
            return new Host(app, connection);
        }

        public async Task<T> Read<T>(Func<GraphContext, Task<T>> query)
        {
            using var scope = app.Services.CreateScope();
            return await query(scope.ServiceProvider.GetRequiredService<GraphContext>());
        }

        /// <summary>Through <c>IEntityService</c>, as a direct caller (a job, a mediator handler) writes.</summary>
        public async Task<Exception?> Write<TEntity>(Func<IEntityService<TEntity>, Task> write)
            where TEntity : class, IEntity<int>
        {
            using var scope = app.Services.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IEntityService<TEntity>>();
            try
            {
                await write(service);
                await service.SaveChanges();
                return null;
            }
            catch (Exception ex)
            {
                return ex;
            }
        }

        public Task<string[]> Categories() => Read(db => db.Categories.AsNoTracking().OrderBy(x => x.Id).Select(x => $"{x.Id}:{x.Title}:{x.SupplierId}").ToArrayAsync());
        public Task<string[]> Suppliers() => Read(db => db.Suppliers.AsNoTracking().OrderBy(x => x.Id).Select(x => $"{x.Id}:{x.Title}").ToArrayAsync());
        public Task<string[]> Products() => Read(db => db.Products.AsNoTracking().OrderBy(x => x.Id).Select(x => $"{x.Id}:{x.Title}:{x.CategoryId}").ToArrayAsync());
        public Task<string[]> Countries() => Read(db => db.Countries.AsNoTracking().OrderBy(x => x.Id).Select(x => $"{x.Id}:{x.Name}").ToArrayAsync());
        public Task<string[]> Lines() => Read(db => db.Lines.AsNoTracking().OrderBy(x => x.Id).Select(x => $"{x.Id}:{x.Title}:{x.GraphProductId}").ToArrayAsync());

        public async ValueTask DisposeAsync()
        {
            await app.DisposeAsync();
            await connection.DisposeAsync();
        }
    }

    /// <summary>A prepper: <c>force</c> points the category at the stored row 1, <c>clear</c> takes it away.</summary>
    private static async Task RepointCategory(string? title, Action<GraphCategory?> set, GraphContext db)
    {
        switch (title)
        {
            case "force":
                set(await db.Categories.FindAsync(1));
                break;
            case "clear":
            case "clear-refuse1":
                set(null);
                break;
        }
    }

    /// <summary>A prepper that edits the key of the reference it was given: <c>rekey</c> turns category 2 into 1.</summary>
    private static void RekeyCategory(string? title, GraphCategory? category)
    {
        if (title == "rekey" && category is { Id: 2 })
        {
            category.Id = 1;
        }
    }

    /// <summary>A validator written against the navigation: <c>refuse</c> may not use category 2.</summary>
    private static void RefuseCategory2(string? title, GraphCategory? category, Action<string, string> addError, Counters counters)
    {
        counters.CategorySeen = category == null ? null : $"{category.Id}:{category.Title}";
        if (title == "refuse" && category?.Id == 2)
        {
            addError("Category", "Category 2 is not for this caller.");
        }
    }

    private static Task AddCategory2(Host host)
        => host.Read(async db =>
        {
            db.Categories.Add(new GraphCategory { Id = 2, Title = "second" });
            return await db.SaveChangesAsync();
        });

    private static Task<string[]> ShadowItems(Host host)
        => host.Read(db => db.ShadowItems.AsNoTracking().OrderBy(x => x.Id).Select(x => $"{x.Id}:{x.Title}:{EF.Property<int?>(x, "CategoryId")}").ToArrayAsync());

    private static readonly string[] SeededCategories = ["1:seeded:1"];
    private static readonly string[] SeededSuppliers = ["1:seeded", "2:other"];
    private static readonly string[] SeededProducts = ["1:first:", "2:second:"];
    private static readonly string[] SeededLines = ["1:line of first:1", "2:line of second:2"];

    private static async Task ShouldBeUntouched(Host host, bool products = true)
    {
        (await host.Categories()).ShouldBe(SeededCategories);
        (await host.Suppliers()).ShouldBe(SeededSuppliers);
        (await host.Lines()).ShouldBe(SeededLines);
        if (products)
        {
            (await host.Products()).ShouldBe(SeededProducts);
        }
        host.Counters.CategoryPrepped.ShouldBe(0);
        host.Counters.CategoryValidated.ShouldBe(0);
    }

    private static void ShouldBeRefusedAt(Exception? exception, string key)
    {
        var refused = exception.ShouldBeAssignableTo<EntityInputException>().ShouldNotBeNull();
        refused.Errors.Select(x => x.Key).ShouldBe([key]);
    }

    private static async Task ShouldBe400At(HttpResponseMessage response, string key)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        problem.RootElement.GetProperty("errors").EnumerateObject().Select(x => x.Name)
            .ShouldContain(name => string.Equals(name, key, StringComparison.OrdinalIgnoreCase));
    }

    // --- a nested reference without a key: a new row of another type ---------------------------------------------

    [Fact]
    public async Task Service_Add_With_A_New_Nested_Reference_Is_Refused()
    {
        await using var host = await Host.CreateAsync();

        var exception = await host.Write<GraphProduct>(s => s.Add(new GraphProduct { Title = "x", Category = new GraphCategory { Title = "injected" } }));

        ShouldBeRefusedAt(exception, "Category");
        await ShouldBeUntouched(host);
    }

    [Fact]
    public async Task Service_Modify_With_A_New_Nested_Reference_Is_Refused()
    {
        await using var host = await Host.CreateAsync();

        var exception = await host.Write<GraphProduct>(s => s.Modify(new GraphProduct { Id = 1, Title = "first", Category = new GraphCategory { Title = "injected" } }));

        ShouldBeRefusedAt(exception, "Category");
        await ShouldBeUntouched(host);
    }

    [Theory]
    [InlineData("/graph-products")]
    [InlineData("/graph-products-controller")]
    public async Task Http_Post_And_Put_With_A_New_Nested_Reference_Answer_400(string route)
    {
        await using var host = await Host.CreateAsync(controllers: route.EndsWith("controller"));

        await ShouldBe400At(await host.Client.PostAsJsonAsync(route, new { title = "x", category = new { title = "injected" } }), "Category");
        await ShouldBe400At(await host.Client.PutAsJsonAsync($"{route}/1", new { title = "first", category = new { title = "injected" } }), "Category");

        await ShouldBeUntouched(host);
    }

    [Fact]
    public async Task A_Client_Placeholder_Key_Counts_As_A_New_Row()
    {
        await using var host = await Host.CreateAsync();

        var exception = await host.Write<GraphProduct>(s => s.Add(new GraphProduct { Title = "x", Category = new GraphCategory { Id = -1, Title = "injected" } }));

        ShouldBeRefusedAt(exception, "Category");
        await ShouldBeUntouched(host);
    }

    // --- a nested reference with the key of an existing row: sets the foreign key, never changes the row ----------

    [Fact]
    public async Task Service_Add_With_An_Existing_Nested_Reference_Sets_The_Key_Only()
    {
        await using var host = await Host.CreateAsync();

        var exception = await host.Write<GraphProduct>(s => s.Add(new GraphProduct { Title = "x", Category = new GraphCategory { Id = 1, Title = "changed", SupplierId = 2 } }));

        exception.ShouldBeNull();
        (await host.Products()).ShouldBe([.. SeededProducts, "3:x:1"]);
        await ShouldBeUntouched(host, products: false);
    }

    [Theory]
    [InlineData("/graph-products")]
    [InlineData("/graph-products-controller")]
    public async Task Http_With_An_Existing_Nested_Reference_Sets_The_Key_Only(string route)
    {
        await using var host = await Host.CreateAsync(controllers: route.EndsWith("controller"));

        (await host.Client.PostAsJsonAsync(route, new { title = "x", category = new { id = 1, title = "changed" } })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await host.Client.PutAsJsonAsync($"{route}/2", new { title = "second", category = new { id = 1, title = "changed" } })).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await host.Products()).ShouldBe(["1:first:", "2:second:1", "3:x:1"]);
        await ShouldBeUntouched(host, products: false);
    }

    [Fact]
    public async Task An_Existing_Nested_Reference_That_Carries_A_New_Row_Is_Refused()
    {
        await using var host = await Host.CreateAsync();

        var exception = await host.Write<GraphProduct>(s => s.Modify(new GraphProduct
        {
            Id = 1,
            Title = "first",
            Category = new GraphCategory { Id = 1, Title = "seeded", Supplier = new GraphSupplier { Title = "injected" } }
        }));

        ShouldBeRefusedAt(exception, "Category.Supplier");
        await ShouldBeUntouched(host);
    }

    // A nested object with a key only names its row: what it carries (here a re-pointed supplier) is not written.
    [Fact]
    public async Task An_Existing_Nested_Reference_Cannot_Repoint_Its_Own_Reference()
    {
        await using var host = await Host.CreateAsync();

        var exception = await host.Write<GraphProduct>(s => s.Modify(new GraphProduct
        {
            Id = 1,
            Title = "first",
            Category = new GraphCategory { Id = 1, Title = "seeded", Supplier = new GraphSupplier { Id = 2, Title = "other" } }
        }));

        exception.ShouldBeNull();
        (await host.Products()).ShouldBe(["1:first:1", "2:second:"]);
        await ShouldBeUntouched(host, products: false);
    }

    // --- a nested reference with a key no row holds: the foreign key fails, nothing is inserted -------------------

    [Fact]
    public async Task A_Nested_Reference_With_An_Unknown_Key_Is_A_Constraint_Conflict()
    {
        await using var host = await Host.CreateAsync();

        var added = await host.Write<GraphProduct>(s => s.Add(new GraphProduct { Title = "x", Category = new GraphCategory { Id = 99, Title = "chosen" } }));
        var modified = await host.Write<GraphProduct>(s => s.Modify(new GraphProduct { Id = 1, Title = "first", Category = new GraphCategory { Id = 99, Title = "chosen" } }));

        added.ShouldBeOfType<EntityConstraintException>();
        modified.ShouldBeOfType<EntityConstraintException>();
        await ShouldBeUntouched(host);
    }

    // --- deeper graphs --------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_New_Nested_Reference_That_Nests_Another_Is_Refused()
    {
        await using var host = await Host.CreateAsync();

        var exception = await host.Write<GraphProduct>(s => s.Add(new GraphProduct
        {
            Title = "x",
            Category = new GraphCategory { Title = "c", Supplier = new GraphSupplier { Title = "s" } }
        }));

        ShouldBeRefusedAt(exception, "Category");
        await ShouldBeUntouched(host);
    }

    // --- a child collection not declared with Related() -----------------------------------------------------------

    [Fact]
    public async Task New_Items_Of_An_Undeclared_Collection_Are_Refused()
    {
        await using var host = await Host.CreateAsync();

        var added = await host.Write<GraphProduct>(s => s.Add(new GraphProduct { Title = "x", Lines = [new GraphLine { Title = "new" }] }));
        var modified = await host.Write<GraphProduct>(s => s.Modify(new GraphProduct { Id = 1, Title = "first", Lines = [new GraphLine { Title = "new" }] }));
        var put = await host.Client.PutAsJsonAsync("/graph-products/1", new { title = "first", lines = new[] { new { id = 0, title = "new" } } });

        ShouldBeRefusedAt(added, "Lines[0]");
        ShouldBeRefusedAt(modified, "Lines[0]");
        await ShouldBe400At(put, "Lines[0]");
        await ShouldBeUntouched(host);
    }

    [Fact]
    public async Task Existing_Items_Of_An_Undeclared_Collection_Are_Left_As_They_Are()
    {
        await using var host = await Host.CreateAsync();

        var ownChanged = await host.Write<GraphProduct>(s => s.Modify(new GraphProduct
        {
            Id = 1,
            Title = "first",
            Lines = [new GraphLine { Id = 1, Title = "changed", GraphProductId = 1 }]
        }));
        var othersOnModify = await host.Write<GraphProduct>(s => s.Modify(new GraphProduct
        {
            Id = 1,
            Title = "first",
            Lines = [new GraphLine { Id = 2, Title = "moved" }]
        }));
        var othersOnAdd = await host.Write<GraphProduct>(s => s.Add(new GraphProduct
        {
            Title = "x",
            Lines = [new GraphLine { Id = 2, Title = "moved", GraphProductId = 2 }]
        }));
        var put = await host.Client.PutAsJsonAsync("/graph-products/1", new { title = "first", lines = new[] { new { id = 2, title = "moved", graphProductId = 2 } } });

        ownChanged.ShouldBeNull();
        othersOnModify.ShouldBeNull();
        othersOnAdd.ShouldBeNull();
        put.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await host.Lines()).ShouldBe(SeededLines);
        (await host.Products()).ShouldBe([.. SeededProducts, "3:x:"]);
    }

    // --- declared relations keep writing ---------------------------------------------------------------------------

    [Fact]
    public async Task A_Related_Collection_Is_Written_But_Its_Items_Are_Checked_Too()
    {
        await using var host = await Host.CreateAsync();

        var written = await host.Write<GraphOrder>(s => s.Modify(new GraphOrder
        {
            Id = 1,
            Title = "order",
            Lines = [new GraphOrderLine { Category = new GraphCategory { Id = 1, Title = "changed" } }]
        }));
        var refused = await host.Write<GraphOrder>(s => s.Add(new GraphOrder
        {
            Title = "x",
            Lines = [new GraphOrderLine { Category = new GraphCategory { Title = "injected" } }]
        }));

        written.ShouldBeNull();
        (await host.Read(db => db.OrderLines.AsNoTracking().Select(x => $"{x.GraphOrderId}:{x.CategoryId}").ToArrayAsync())).ShouldBe(["1:1"]);
        ShouldBeRefusedAt(refused, "Lines[0].Category");
        await ShouldBeUntouched(host);
    }

    [Fact]
    public async Task A_Navigation_Marked_WriteNested_Is_Written_With_Its_Owner()
    {
        await using var host = await Host.CreateAsync();

        var exception = await host.Write<GraphCustomer>(s => s.Add(new GraphCustomer { Name = "c", Address = new GraphAddress { Street = "main" } }));
        var post = await host.Client.PostAsJsonAsync("/graph-customers", new { name = "d", address = new { street = "side" } });

        exception.ShouldBeNull();
        post.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await host.Read(db => db.Customers.AsNoTracking().OrderBy(x => x.Id).Select(x => $"{x.Name}:{x.Address!.Street}").ToArrayAsync()))
            .ShouldBe(["c:main", "d:side"]);
    }

    // A job that adds a row on the write's own context and links it: the application put it there, so it is written.
    [Fact]
    public async Task An_Object_The_Application_Tracks_Is_Left_To_It()
    {
        await using var host = await Host.CreateAsync();
        using var scope = host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GraphContext>();
        var service = scope.ServiceProvider.GetRequiredService<IEntityService<GraphProduct>>();

        var category = new GraphCategory { Title = "by the application" };
        db.Categories.Add(category);
        await service.Add(new GraphProduct { Title = "x", Category = category });
        await service.SaveChanges();

        (await host.Categories()).ShouldBe([.. SeededCategories, "2:by the application:"]);
        (await host.Products()).ShouldBe([.. SeededProducts, "3:x:2"]);
    }
    // --- what a declared navigation opens: that one navigation, not what lies below it ------------------------------

    [Fact]
    public async Task A_WriteNested_Target_That_Carries_A_New_Row_Of_A_Third_Type_Is_Refused()
    {
        await using var host = await Host.CreateAsync();

        var exception = await host.Write<GraphCustomer>(s => s.Add(new GraphCustomer
        {
            Name = "c",
            Address = new GraphAddress { Street = "main", Country = new GraphCountry { Name = "injected" } }
        }));

        ShouldBeRefusedAt(exception, "Address.Country");
        (await host.Countries()).ShouldBe(["1:seeded"]);
        (await host.Read(db => db.Addresses.CountAsync())).ShouldBe(0);
    }

    [Fact]
    public async Task A_Related_Collection_Two_Levels_Deep_Is_Written_And_Checked_Below()
    {
        await using var host = await Host.CreateAsync();

        var written = await host.Write<GraphOrder>(s => s.Add(new GraphOrder
        {
            Title = "x",
            Lines = [new GraphOrderLine { Notes = [new GraphOrderLineNote { Text = "note", Category = new GraphCategory { Id = 1, Title = "changed" } }] }]
        }));
        var refused = await host.Write<GraphOrder>(s => s.Add(new GraphOrder
        {
            Title = "y",
            Lines = [new GraphOrderLine(), new GraphOrderLine { Notes = [new GraphOrderLineNote { Text = "n", Category = new GraphCategory { Title = "injected" } }] }]
        }));

        written.ShouldBeNull();
        (await host.Read(db => db.OrderLineNotes.AsNoTracking().Select(x => $"{x.Text}:{x.CategoryId}").ToArrayAsync())).ShouldBe(["note:1"]);
        ShouldBeRefusedAt(refused, "Lines[1].Notes[0].Category");
        await ShouldBeUntouched(host);
    }

    [Fact]
    public async Task A_Custom_Prepper_That_Declares_A_Navigation_Opens_It()
    {
        await using var host = await Host.CreateAsync();

        var written = await host.Write<GraphBasket>(s => s.Add(new GraphBasket { Title = "b", Items = [new GraphBasketItem { Title = "item" }] }));
        var refused = await host.Write<GraphBasket>(s => s.Add(new GraphBasket
        {
            Title = "c",
            Items = [new GraphBasketItem { Title = "item", Category = new GraphCategory { Title = "injected" } }]
        }));

        written.ShouldBeNull();
        (await host.Read(db => db.BasketItems.AsNoTracking().Select(x => x.Title).ToArrayAsync())).ShouldBe(["item"]);
        ShouldBeRefusedAt(refused, "Items[0].Category");
        await ShouldBeUntouched(host);
    }

    // --- an owned type is part of its owner, and its references are checked ----------------------------------------

    [Fact]
    public async Task A_New_Row_Below_An_Owned_Type_Is_Refused()
    {
        await using var host = await Host.CreateAsync();

        var exception = await host.Write<GraphAccount>(s => s.Add(new GraphAccount
        {
            Name = "a",
            Postal = new GraphPostal { Street = "main", Country = new GraphCountry { Name = "injected" } }
        }));

        ShouldBeRefusedAt(exception, "Postal.Country");
        (await host.Countries()).ShouldBe(["1:seeded"]);
        (await host.Read(db => db.Accounts.CountAsync())).ShouldBe(0);
    }

    [Fact]
    public async Task An_Existing_Row_Below_An_Owned_Type_Sets_The_Key_Only()
    {
        await using var host = await Host.CreateAsync();

        var exception = await host.Write<GraphAccount>(s => s.Add(new GraphAccount
        {
            Name = "a",
            Postal = new GraphPostal { Street = "main", Country = new GraphCountry { Id = 1, Name = "changed" } }
        }));

        exception.ShouldBeNull();
        (await host.Read(db => db.Accounts.AsNoTracking().Select(x => $"{x.Postal!.Street}:{x.Postal.CountryId}").ToArrayAsync())).ShouldBe(["main:1"]);
        (await host.Countries()).ShouldBe(["1:seeded"]);
    }

    // --- a shadow foreign key: set on the entry, the client's object is never tracked ------------------------------

    [Fact]
    public async Task A_Shadow_Key_Reference_Sets_The_Key_And_A_Prepper_Finds_The_Stored_Row()
    {
        await using var host = await Host.CreateAsync();

        var exception = await host.Write<GraphShadowItem>(s => s.Add(new GraphShadowItem { Title = "x", Category = new GraphCategory { Id = 1, Title = "spoofed" } }));

        exception.ShouldBeNull();
        host.Counters.CategoryFound.ShouldBe("seeded");
        (await host.Read(db => db.ShadowItems.AsNoTracking().Select(x => EF.Property<int?>(x, "CategoryId")).ToArrayAsync())).ShouldBe([1]);
        await ShouldBeUntouched(host);
    }

    [Fact]
    public async Task A_Validator_Sees_The_Shadow_Key_Reference_And_Refuses_The_Add()
    {
        await using var host = await Host.CreateAsync();
        await AddCategory2(host);

        var exception = await host.Write<GraphShadowItem>(s => s.Add(new GraphShadowItem { Title = "refuse", Category = new GraphCategory { Id = 2, Title = "spoofed" } }));

        ShouldBeRefusedAt(exception, "Category");
        host.Counters.CategorySeen.ShouldBe("2:");
        (await ShadowItems(host)).ShouldBe([]);
    }

    [Fact]
    public async Task A_Validator_Sees_The_Shadow_Key_Reference_And_Refuses_The_Modify()
    {
        await using var host = await Host.CreateAsync();
        await AddCategory2(host);
        (await host.Write<GraphShadowItem>(s => s.Add(new GraphShadowItem { Title = "x", Category = new GraphCategory { Id = 1 } }))).ShouldBeNull();

        var exception = await host.Write<GraphShadowItem>(s => s.Modify(new GraphShadowItem { Id = 1, Title = "refuse", Category = new GraphCategory { Id = 2 } }));

        ShouldBeRefusedAt(exception, "Category");
        (await ShadowItems(host)).ShouldBe(["1:x:1"]);
    }

    [Theory]
    [InlineData("force", 1)]
    [InlineData("clear", null)]
    public async Task A_Prepper_Overrides_The_Shadow_Key_Reference(string title, int? stored)
    {
        await using var host = await Host.CreateAsync();
        await AddCategory2(host);

        var exception = await host.Write<GraphShadowItem>(s => s.Add(new GraphShadowItem { Title = title, Category = new GraphCategory { Id = 2 } }));

        exception.ShouldBeNull();
        (await ShadowItems(host)).ShouldBe([$"1:{title}:{stored}"]);
    }

    [Fact]
    public async Task A_Prepper_Overrides_The_Shadow_Key_Reference_On_Modify()
    {
        await using var host = await Host.CreateAsync();
        await AddCategory2(host);
        (await host.Write<GraphShadowItem>(s => s.Add(new GraphShadowItem { Title = "x" }))).ShouldBeNull();

        var exception = await host.Write<GraphShadowItem>(s => s.Modify(new GraphShadowItem { Id = 1, Title = "force", Category = new GraphCategory { Id = 2 } }));

        exception.ShouldBeNull();
        (await ShadowItems(host)).ShouldBe(["1:force:1"]);
    }

    [Fact]
    public async Task A_Validator_Written_Against_The_Navigation_Refuses_A_Foreign_Key_Reference()
    {
        await using var host = await Host.CreateAsync();
        await AddCategory2(host);

        var added = await host.Write<GraphProduct>(s => s.Add(new GraphProduct { Title = "refuse", Category = new GraphCategory { Id = 2, Title = "spoofed" } }));
        var modified = await host.Write<GraphProduct>(s => s.Modify(new GraphProduct { Id = 1, Title = "refuse", Category = new GraphCategory { Id = 2 } }));

        ShouldBeRefusedAt(added, "Category");
        ShouldBeRefusedAt(modified, "Category");
        host.Counters.CategorySeen.ShouldBe("2:");
        (await host.Products()).ShouldBe(SeededProducts);
    }

    [Theory]
    [InlineData("force", 1)]
    [InlineData("clear", null)]
    public async Task A_Prepper_Overrides_A_Foreign_Key_Reference(string title, int? stored)
    {
        await using var host = await Host.CreateAsync();
        await AddCategory2(host);

        var exception = await host.Write<GraphProduct>(s => s.Add(new GraphProduct { Title = title, Category = new GraphCategory { Id = 2 } }));

        exception.ShouldBeNull();
        (await host.Products()).ShouldBe([.. SeededProducts, $"3:{title}:{stored}"]);
    }

    [Fact]
    public async Task After_The_Write_The_Input_Holds_The_Key_And_No_Copy()
    {
        await using var host = await Host.CreateAsync();
        var shadow = new GraphShadowItem { Title = "x", Category = new GraphCategory { Id = 1, Title = "spoofed" } };
        var product = new GraphProduct { Title = "x", Category = new GraphCategory { Id = 1, Title = "spoofed" } };

        (await host.Write<GraphShadowItem>(s => s.Add(shadow))).ShouldBeNull();
        (await host.Write<GraphProduct>(s => s.Add(product))).ShouldBeNull();

        // the prepper of the shadow-key item loaded category 1, which EF's fixup then puts in the navigation: never the copy
        Assert.True(shadow.Category == null || shadow.Category.Title == "seeded");
        product.Category.ShouldBeNull();
        product.CategoryId.ShouldBe(1);
        (await host.Categories()).ShouldBe(SeededCategories);
    }

    [Fact]
    public async Task Two_Shadow_Key_References_To_One_Row_On_One_Context_Are_Written()
    {
        await using var host = await Host.CreateAsync();

        var exception = await host.Write<GraphShadowItem>(async s =>
        {
            await s.Add(new GraphShadowItem { Title = "x", Category = new GraphCategory { Id = 1 } });
            await s.Add(new GraphShadowItem { Title = "y", Category = new GraphCategory { Id = 1 } });
        });
        var modified = await host.Write<GraphShadowItem>(s => s.Modify(new GraphShadowItem { Id = 1, Title = "x2", Category = new GraphCategory { Id = 1 } }));

        exception.ShouldBeNull();
        modified.ShouldBeNull();
        (await host.Read(db => db.ShadowItems.AsNoTracking().OrderBy(x => x.Id).Select(x => $"{x.Title}:{EF.Property<int?>(x, "CategoryId")}").ToArrayAsync()))
            .ShouldBe(["x2:1", "y:1"]);
    }

    [Fact]
    public async Task A_Refused_Write_Leaves_Nothing_Tracked_And_The_Input_As_It_Was()
    {
        await using var host = await Host.CreateAsync();
        using var scope = host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GraphContext>();
        var service = scope.ServiceProvider.GetRequiredService<IEntityService<GraphShadowItem>>();
        var category = new GraphCategory { Id = 1, Title = "spoofed" };
        var supplier = new GraphSupplier { Title = "injected" };
        var item = new GraphShadowItem { Title = "x", Category = category, Supplier = supplier };

        var exception = await Record.ExceptionAsync(() => service.Add(item));

        ShouldBeRefusedAt(exception, "Supplier");
        db.ChangeTracker.Entries().ShouldBe([]);
        Assert.Same(category, item.Category);
        Assert.Same(supplier, item.Supplier);
        item.SupplierId.ShouldBe(null);
    }

    [Fact]
    public async Task A_Refused_Write_Leaves_The_Keyed_References_And_Collections_It_Would_Reduce()
    {
        await using var host = await Host.CreateAsync();
        var category = new GraphCategory { Id = 1 };
        var line = new GraphLine { Id = 1 };
        var item = new GraphProduct { Title = "x", Category = category, Lines = [line, new GraphLine { Title = "new" }] };

        var exception = await host.Write<GraphProduct>(s => s.Add(item));

        ShouldBeRefusedAt(exception, "Lines[1]");
        Assert.Same(category, item.Category);
        item.CategoryId.ShouldBe(null);
        item.Lines!.Count.ShouldBe(2);
    }

    // --- the validators judge the key that is written ----------------------------------------------------------------

    // R3: a prepper clears the reference; the client's own foreign key is what the validators see, and what is written
    [Fact]
    public async Task A_Prepper_That_Clears_The_Reference_Leaves_The_Validators_The_Key_That_Is_Written()
    {
        await using var host = await Host.CreateAsync();
        await AddCategory2(host);

        var added = await host.Write<GraphProduct>(s => s.Add(new GraphProduct { Title = "clear-refuse1", CategoryId = 1, Category = new GraphCategory { Id = 2 } }));
        var modified = await host.Write<GraphProduct>(s => s.Modify(new GraphProduct { Id = 1, Title = "clear-refuse1", CategoryId = 1, Category = new GraphCategory { Id = 2 } }));

        ShouldBeRefusedAt(added, "CategoryId");
        ShouldBeRefusedAt(modified, "CategoryId");
        (await host.Products()).ShouldBe(SeededProducts);
    }

    // R4: a prepper edits the key of the copy; the key it set is what the validators saw, and what is written
    [Fact]
    public async Task A_Prepper_That_Edits_The_Key_Of_The_Reference_Writes_That_Key()
    {
        await using var host = await Host.CreateAsync();
        await AddCategory2(host);

        var shadow = await host.Write<GraphShadowItem>(s => s.Add(new GraphShadowItem { Title = "rekey", Category = new GraphCategory { Id = 2 } }));
        var product = await host.Write<GraphProduct>(s => s.Add(new GraphProduct { Title = "rekey", Category = new GraphCategory { Id = 2 } }));
        var modified = await host.Write<GraphProduct>(s => s.Modify(new GraphProduct { Id = 1, Title = "rekey", Category = new GraphCategory { Id = 2 } }));

        shadow.ShouldBeNull();
        product.ShouldBeNull();
        modified.ShouldBeNull();
        (await ShadowItems(host)).ShouldBe(["1:rekey:1"]);
        (await host.Products()).ShouldBe(["1:rekey:1", "2:second:", "3:rekey:1"]);
    }

    [Fact]
    public async Task A_Prepper_That_Edits_The_Key_Of_A_Shadow_Reference_On_Modify_Writes_That_Key()
    {
        await using var host = await Host.CreateAsync();
        await AddCategory2(host);
        (await host.Write<GraphShadowItem>(s => s.Add(new GraphShadowItem { Title = "x" }))).ShouldBeNull();

        var exception = await host.Write<GraphShadowItem>(s => s.Modify(new GraphShadowItem { Id = 1, Title = "rekey", Category = new GraphCategory { Id = 2 } }));

        exception.ShouldBeNull();
        (await ShadowItems(host)).ShouldBe(["1:rekey:1"]);
    }

    // R5: a type without a parameterless constructor gets a copy too, and its constructor does not run for it
    [Fact]
    public async Task A_Constructor_Bound_Reference_Is_Seen_By_The_Validators_Without_Running_Its_Constructor()
    {
        await using var host = await Host.CreateAsync();
        var input = new GraphBrandedItem { Title = "x", Brand = new GraphBrand(2, "spoofed") };
        var accepted = new GraphBrandedItem { Title = "y", Brand = new GraphBrand(1, "spoofed") };
        var constructed = GraphBrand.Constructed;

        var refused = await host.Write<GraphBrandedItem>(s => s.Add(input));
        var written = await host.Write<GraphBrandedItem>(s => s.Add(accepted));

        ShouldBeRefusedAt(refused, "Brand");
        written.ShouldBeNull();
        (await host.Read(db => db.BrandedItems.AsNoTracking().Select(x => $"{x.Title}:{EF.Property<int?>(x, "BrandId")}").ToArrayAsync())).ShouldBe(["y:1"]);
        (await host.Read(db => db.Brands.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Name).ToArrayAsync())).ShouldBe(["one", "two"]);
        // neither the writes nor the projections above construct a brand
        Assert.Equal(constructed, GraphBrand.Constructed);
    }

    // --- keys the application assigns ------------------------------------------------------------------------------

    [Fact]
    public async Task A_Composite_Key_With_A_Zero_Part_And_A_Negative_Assigned_Key_Name_Existing_Rows()
    {
        await using var host = await Host.CreateAsync();

        var exception = await host.Write<GraphCodeRef>(s => s.Modify(new GraphCodeRef
        {
            Id = 1,
            Title = "changed",
            Code = new GraphCode { Kind = GraphCodeKind.A, Number = 5, Title = "spoofed" },
            Region = new GraphRegion { Id = -5, Name = "spoofed" }
        }));

        exception.ShouldBeNull();
        (await host.Read(db => db.CodeRefs.AsNoTracking().Select(x => $"{x.Title}:{x.CodeKind}:{x.CodeNumber}:{x.RegionId}").ToArrayAsync()))
            .ShouldBe(["changed:A:5:-5"]);
        (await host.Read(db => db.Codes.AsNoTracking().Select(x => x.Title).ToArrayAsync())).ShouldBe(["seeded"]);
        (await host.Read(db => db.Regions.AsNoTracking().Select(x => x.Name).ToArrayAsync())).ShouldBe(["seeded"]);
    }

    // The merge base is the stored row with its includes: a reference with such a key comes back in it.
    [Fact]
    public async Task Patch_Of_An_Entity_With_Included_References_Keeps_Them()
    {
        await using var host = await Host.CreateAsync();

        var response = await host.Client.PatchAsync("/graph-code-refs/1", JsonContent.Create(new { title = "patched" }));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await host.Read(db => db.CodeRefs.AsNoTracking().Select(x => $"{x.Title}:{x.CodeKind}:{x.CodeNumber}:{x.RegionId}").ToArrayAsync()))
            .ShouldBe(["patched:A:5:-5"]);
    }

    // --- one-to-one and many-to-many ------------------------------------------------------------------------------

    [Fact]
    public async Task A_One_To_One_Detail_On_The_Principal_Side_Is_Refused_Or_Left_Alone()
    {
        await using var host = await Host.CreateAsync();

        var added = await host.Write<GraphPerson>(s => s.Add(new GraphPerson { Name = "three", Detail = new GraphPersonDetail { Bio = "new" } }));
        var moved = await host.Write<GraphPerson>(s => s.Modify(new GraphPerson { Id = 2, Name = "two", Detail = new GraphPersonDetail { Id = 1, PersonId = 1, Bio = "taken" } }));

        ShouldBeRefusedAt(added, "Detail");
        moved.ShouldBeNull();
        (await host.Read(db => db.PersonDetails.AsNoTracking().Select(x => $"{x.Id}:{x.PersonId}:{x.Bio}").ToArrayAsync())).ShouldBe(["1:1:of one"]);
        (await host.Read(db => db.People.CountAsync())).ShouldBe(2);
    }

    [Fact]
    public async Task A_Reference_Whose_Key_Is_The_Primary_Key_Cannot_Move_The_Row()
    {
        await using var host = await Host.CreateAsync();

        var exception = await host.Write<GraphPassport>(s => s.Modify(new GraphPassport { Id = 1, Number = "P1", Person = new GraphPerson { Id = 2 } }));

        ShouldBeRefusedAt(exception, "Person");
        (await host.Read(db => db.Passports.AsNoTracking().Select(x => $"{x.Id}:{x.Number}").ToArrayAsync())).ShouldBe(["1:P1"]);
    }

    [Fact]
    public async Task A_Many_To_Many_Skip_Navigation_Refuses_New_Rows_And_Adds_No_Link()
    {
        await using var host = await Host.CreateAsync();

        var added = await host.Write<GraphProduct>(s => s.Add(new GraphProduct { Title = "x", Tags = [new GraphTag { Name = "injected" }] }));
        var linked = await host.Write<GraphProduct>(s => s.Modify(new GraphProduct { Id = 1, Title = "first", Tags = [new GraphTag { Id = 1, Name = "changed" }] }));

        ShouldBeRefusedAt(added, "Tags[0]");
        linked.ShouldBeNull();
        (await host.Read(db => db.Tags.AsNoTracking().Select(x => $"{x.Id}:{x.Name}").ToArrayAsync())).ShouldBe(["1:seeded"]);
        (await host.Read(db => db.Products.Where(x => x.Id == 1).SelectMany(x => x.Tags!).CountAsync())).ShouldBe(0);
        await ShouldBeUntouched(host);
    }

    // --- a Modify that finds no row is checked too ------------------------------------------------------------------

    [Fact]
    public async Task Modify_Of_A_Missing_Row_Is_Checked_Too()
    {
        await using var host = await Host.CreateAsync();

        var exception = await host.Write<GraphOrder>(s => s.Modify(new GraphOrder
        {
            Id = 99,
            Title = "missing",
            Lines = [new GraphOrderLine { Category = new GraphCategory { Title = "injected" } }]
        }));

        ShouldBeRefusedAt(exception, "Lines[0].Category");
        await ShouldBeUntouched(host);
    }

    /// <summary>The caller may add the item after all: a key-only copy left on it would be inserted as a category.</summary>
    [Fact]
    public async Task Modify_Of_A_Missing_Row_Leaves_The_Key_Of_A_Reference_And_No_Copy()
    {
        await using var host = await Host.CreateAsync();
        var item = new GraphProduct { Id = 99, Title = "missing", Category = new GraphCategory { Id = 1, Title = "changed" } };

        var exception = await host.Write<GraphProduct>(async s => (await s.Modify(item)).ShouldBeNull());

        exception.ShouldBeNull();
        item.CategoryId.ShouldBe(1);
        item.Category.ShouldBeNull();
        await ShouldBeUntouched(host);
    }

    /// <summary>A shadow foreign key has no other place on the item than the reference itself.</summary>
    [Fact]
    public async Task Add_After_A_Modify_That_Found_No_Row_Keeps_A_Shadow_Reference()
    {
        await using var host = await Host.CreateAsync();
        var item = new GraphShadowItem { Id = 99, Title = "x", Category = new GraphCategory { Id = 1, Title = "changed" } };

        var exception = await host.Write<GraphShadowItem>(async s =>
        {
            (await s.Modify(item)).ShouldBeNull();
            await s.Add(item);
        });

        exception.ShouldBeNull();
        (await host.Read(db => db.ShadowItems.Where(x => x.Id == 99).Select(x => EF.Property<int?>(x, "CategoryId")).SingleAsync())).ShouldBe(1);
        await ShouldBeUntouched(host);
    }
}

/// <summary>The few assertions these tests read as sentences, over xUnit's <see cref="Assert"/>.</summary>
file static class Expectations
{
    public static void ShouldBe<T>(this T actual, T expected) => Assert.Equal(expected, actual);
    public static void ShouldBeNull(this object? actual) => Assert.Null(actual);
    public static T ShouldBeOfType<T>(this object? actual) => Assert.IsType<T>(actual);
    public static T ShouldBeAssignableTo<T>(this object? actual) => Assert.IsAssignableFrom<T>(actual);
    public static T ShouldNotBeNull<T>(this T? actual) where T : class => Assert.IsAssignableFrom<T>(actual);
    public static void ShouldContain<T>(this IEnumerable<T> actual, Predicate<T> match) => Assert.Contains(actual, match);
}

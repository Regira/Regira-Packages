using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Services.Abstractions;

namespace Entities.Testing;

/// <summary>
/// The single-type-argument <c>Related&lt;TRelated&gt;</c> for an int-keyed child is on every builder, the plain
/// <c>For&lt;TEntity, TKey&gt;()</c> one included: a Guid-keyed parent registers its int-keyed children — nested
/// ones too — without naming the key type, and a second lambda binds as <c>configure</c> or <c>prepareFunc</c>
/// by what its body does.
/// </summary>
[TestFixture]
public class RelatedIntShortcutTests
{
    public class Order : IEntity<Guid>
    {
        public Guid Id { get; set; }
        public string? Title { get; set; }
        public int LineCount { get; set; }
        public ICollection<OrderLine>? Lines { get; set; }
    }
    public class OrderLine : IEntity<int>
    {
        public int Id { get; set; }
        public Guid OrderId { get; set; }
        public string? Product { get; set; }
        public ICollection<OrderLineNote>? Notes { get; set; }
    }
    public class OrderLineNote : IEntity<int>
    {
        public int Id { get; set; }
        public int OrderLineId { get; set; }
        public string? Text { get; set; }
    }
    public class OrderContext(DbContextOptions<OrderContext> options) : DbContext(options)
    {
        public DbSet<Order> Orders => Set<Order>();
    }

    private SqliteConnection _connection = null!;
    [SetUp]
    public void Setup() { _connection = new SqliteConnection("Filename=:memory:"); _connection.Open(); }
    [TearDown]
    public void TearDown() => _connection.Close();

    private async Task<ServiceProvider> Build(Action<Regira.Entities.DependencyInjection.ServiceBuilders.EntityServiceBuilder<OrderContext, Order, Guid>> configure)
    {
        var sp = new ServiceCollection()
            .AddDbContext<OrderContext>(db => db.UseSqlite(_connection))
            .UseEntities<OrderContext>()
            .For<Order, Guid>(configure)
            .Services
            .BuildServiceProvider();
        await sp.GetRequiredService<OrderContext>().Database.EnsureCreatedAsync();
        return sp;
    }

    private static Order NewOrder() => new()
    {
        Title = "Order",
        Lines = [new OrderLine { Product = "Desk", Notes = [new OrderLineNote { Text = "oak" }] }, new OrderLine { Product = "Chair" }],
    };

    /// <summary>
    /// Adds <see cref="NewOrder"/>, then saves it again without the chair and without the desk's note. The add inserts
    /// the lines and notes the registrations declare; only the related sync deletes what the second save leaves out.
    /// </summary>
    private static async Task<Order> AddThenDropTheChairAndTheNote(ServiceProvider sp)
    {
        var order = NewOrder();
        using (var scope = sp.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IEntityService<Order, Guid>>();
            await service.Add(order);
            await service.SaveChanges();
        }

        var added = await Read(sp, order.Id);
        Assert.Multiple(() =>
        {
            Assert.That(added.Lines!.Select(x => x.Product), Is.EquivalentTo(new[] { "Desk", "Chair" }));
            Assert.That(added.Lines!.Single(x => x.Product == "Desk").Notes!.Select(x => x.Text), Is.EqualTo(new[] { "oak" }));
        });

        var desk = order.Lines!.Single(x => x.Product == "Desk");
        using (var scope = sp.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IEntityService<Order, Guid>>();
            await service.Modify(new Order
            {
                Id = order.Id,
                Title = order.Title,
                Lines = [new OrderLine { Id = desk.Id, OrderId = order.Id, Product = "Desk", Notes = [] }]
            });
            await service.SaveChanges();
        }

        return await Read(sp, order.Id);
    }

    private static async Task<Order> Read(ServiceProvider sp, Guid id)
    {
        using var readScope = sp.CreateScope();
        return await readScope.ServiceProvider.GetRequiredService<OrderContext>().Orders
            .Include(x => x.Lines!).ThenInclude(x => x.Notes)
            .SingleAsync(x => x.Id == id);
    }

    [Test]
    public async Task A_Guid_Parent_Registers_Nested_Int_Children_Without_Key_Type_Arguments()
    {
        var sp = await Build(e => e.Related(x => x.Lines, lines => lines.Related(x => x.Notes)));

        var stored = await AddThenDropTheChairAndTheNote(sp);

        Assert.Multiple(() =>
        {
            Assert.That(stored.Lines!.Select(x => x.Product), Is.EqualTo(new[] { "Desk" }));
            Assert.That(stored.Lines!.Single().Notes, Is.Empty);
        });
    }

    public record OrderSearchObject : SearchObject<Guid>;
    public enum OrderSortBy { Default, Title }
    [Flags] public enum OrderIncludes { Default = 0, Lines = 1 }

    [Test]
    public async Task A_Complex_Guid_Parent_Keeps_Its_Builder_Type_After_Related()
    {
        // Related returns the complex builder, so the typed SortBy / Includes chain on after it
        var sp = new ServiceCollection()
            .AddDbContext<OrderContext>(db => db.UseSqlite(_connection))
            .UseEntities<OrderContext>()
            .For<Order, Guid, OrderSearchObject, OrderSortBy, OrderIncludes>(e => e
                .Related(x => x.Lines, lines => lines.Related(x => x.Notes))
                .SortBy((query, sortBy) => sortBy == OrderSortBy.Title ? query.OrderBy(x => x.Title) : query)
                .Includes((query, includes) => includes?.HasFlag(OrderIncludes.Lines) == true ? query.Include(x => x.Lines) : query))
            .Services
            .BuildServiceProvider();
        await sp.GetRequiredService<OrderContext>().Database.EnsureCreatedAsync();

        var stored = await AddThenDropTheChairAndTheNote(sp);

        Assert.Multiple(() =>
        {
            Assert.That(stored.Lines!.Select(x => x.Product), Is.EqualTo(new[] { "Desk" }));
            Assert.That(stored.Lines!.Single().Notes, Is.Empty);
        });
    }

    [Test]
    public async Task Undeclared_Notes_Below_A_Related_Collection_Refuse_The_Add()
    {
        var sp = await Build(e => e.Related(x => x.Lines));

        using var scope = sp.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IEntityService<Order, Guid>>();
        var refused = await Assert.ThrowsAsync<EntityInputException<Order>>(() => service.Add(NewOrder()));

        Assert.That(refused!.Errors.Select(x => x.Key), Is.EqualTo(new[] { "Lines[0].Notes[0]" }));
        Assert.That(await scope.ServiceProvider.GetRequiredService<OrderContext>().Orders.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task A_Second_Lambda_On_The_Parent_Binds_As_Its_Prepare_Function()
    {
        var sp = await Build(e => e.Related(x => x.Lines, o => o.LineCount = o.Lines?.Count ?? 0));

        // this test is about the prepare function: the notes, which this registration does not declare, stay out
        var order = NewOrder();
        foreach (var line in order.Lines!)
        {
            line.Notes = null;
        }
        using (var scope = sp.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IEntityService<Order, Guid>>();
            await service.Add(order);
            await service.SaveChanges();
        }

        using var readScope = sp.CreateScope();
        var stored = await readScope.ServiceProvider.GetRequiredService<OrderContext>().Orders.SingleAsync(x => x.Id == order.Id);
        Assert.That(stored.LineCount, Is.EqualTo(2));
    }
}

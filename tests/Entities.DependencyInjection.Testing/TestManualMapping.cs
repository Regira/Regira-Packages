using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.Attachments.Models;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.DependencyInjection.Mapping;
using Regira.Entities.Mapping.Abstractions;
using Regira.Entities.Mapping.Models;
using Regira.Entities.Models.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Entities.DependencyInjection.Testing;

/// <summary><c>UseManualMapping()</c>: the maps an app wrote are what runs, and nothing maps by convention.</summary>
[TestFixture]
public class TestManualMapping
{
    public class Order : IEntity<int>
    {
        public int Id { get; set; }
        public string? Title { get; set; }
        public ICollection<OrderLine>? Lines { get; set; }
    }
    public class RushOrder : Order;
    public class OrderLine { public int Id { get; set; } public int Quantity { get; set; } }
    public class Customer : IEntity<int> { public int Id { get; set; } public string? Name { get; set; } }

    // no settable member needed: the map calls the constructor
    public record OrderLineDto(int Id, int Qty);
    public record OrderDto(int Id, string Label, IReadOnlyList<OrderLineDto> Lines) { public string? Note { get; set; } }
    public record OrderInputDto(int Id, string? Title);
    public record OrderSummaryDto(int Id);
    public record CustomerDto(int Id);
    public record CustomerInputDto(int Id);

    public class OrderContext(DbContextOptions<OrderContext> options) : DbContext(options);
    public class CustomerContext(DbContextOptions<CustomerContext> options) : DbContext(options);

    private static OrderDto ToDto(Order order)
        => new(order.Id, $"#{order.Id} {order.Title}", [.. (order.Lines ?? []).Select(l => new OrderLineDto(l.Id, l.Quantity))]);
    private static Order ToEntity(OrderInputDto input) => new() { Id = input.Id, Title = input.Title };

    private static IEntityMapper BuildMapper()
    {
        var services = new ServiceCollection();
        services.UseEntities<OrderContext>(o => o.UseManualMapping())
            .For<Order>(e =>
            {
                e.UseMapping<OrderDto, OrderInputDto>(ToDto, ToEntity).After((order, dto) => dto.Note = $"after {order.Id}");
                e.AddMapping((Order order) => new OrderSummaryDto(order.Id));
            });
        return services.BuildServiceProvider().GetRequiredService<IEntityMapper>();
    }

    [Test]
    public void Runs_The_Maps_And_Then_The_AfterMappers()
    {
        var mapper = BuildMapper();

        var dto = mapper.Map<OrderDto>(new Order { Id = 7, Title = "desk", Lines = [new OrderLine { Id = 1, Quantity = 3 }] });
        var entity = mapper.Map<Order>(new OrderInputDto(7, "input"));

        Assert.Multiple(() =>
        {
            Assert.That((dto.Id, dto.Label, dto.Note), Is.EqualTo((7, "#7 desk", "after 7")));
            Assert.That(dto.Lines, Is.EqualTo(new[] { new OrderLineDto(1, 3) }));
            Assert.That((entity.Id, entity.Title), Is.EqualTo((7, "input")));
            Assert.That(mapper.Map<OrderSummaryDto>(new Order { Id = 7 }), Is.EqualTo(new OrderSummaryDto(7)));
        });
    }

    [Test]
    public void An_AfterMapper_Leaves_Another_Dto_Of_The_Same_Entity_Alone()
        => Assert.That(BuildMapper().Map<List<OrderSummaryDto>>(new List<Order> { new() { Id = 7 } }), Is.EqualTo(new[] { new OrderSummaryDto(7) }));

    [Test]
    public void Maps_A_List_Item_By_Item()
    {
        var mapper = BuildMapper();
        var orders = new List<Order> { new() { Id = 1 }, new() { Id = 2 } };

        Assert.Multiple(() =>
        {
            Assert.That(mapper.Map<List<OrderDto>>(orders).Select(d => (d.Id, d.Note)), Is.EqualTo(new[] { (1, "after 1"), (2, "after 2") }));
            Assert.That(mapper.Map<IReadOnlyList<OrderDto>>(orders).Select(d => d.Id), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(mapper.Map<OrderDto[]>(orders).Select(d => d.Id), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(mapper.Map<List<OrderDto>>(new List<Order>()), Is.Empty);
        });
    }

    [Test]
    public void A_Map_For_An_Entity_Serves_Its_Derived_Types()
        => Assert.That(BuildMapper().Map<OrderDto>(new RushOrder { Id = 3, Title = "rush" }).Label, Is.EqualTo("#3 rush"));

    [Test]
    public void An_Entity_That_Is_Its_Own_Dto_Passes_Through()
    {
        var order = new Order { Id = 1 };
        var mapper = BuildMapper();

        Assert.Multiple(() =>
        {
            Assert.That(mapper.Map<Order>(order), Is.SameAs(order));
            Assert.That(mapper.Map<List<Order>>(new[] { order }), Is.EqualTo(new[] { order }));
        });
    }

    [Test]
    public void A_Pair_Without_A_Map_Throws_And_Names_It()
    {
        var mapper = BuildMapper();

        Assert.Multiple(() =>
        {
            Assert.That(() => mapper.Map<CustomerDto>(new Customer()), Throws.InvalidOperationException.With.Message.Contains("No map from Customer to CustomerDto"));
            Assert.That(() => mapper.Map<List<CustomerDto>>(new List<Customer> { new() }), Throws.InvalidOperationException.With.Message.Contains("No map from Customer to CustomerDto"));
            Assert.That(() => mapper.Map(new OrderInputDto(1, null), new Order()), Throws.TypeOf<NotSupportedException>());
        });
    }

    [Test]
    public void Several_UseEntities_Calls_Share_The_Maps()
    {
        var services = new ServiceCollection();
        services.UseEntities<OrderContext>(o => o.UseManualMapping()).For<Order>(e => e.UseMapping<OrderDto, OrderInputDto>(ToDto, ToEntity));
        services.UseEntities<CustomerContext>(o => o.UseManualMapping())
            .For<Customer>(e => e.UseMapping((Customer c) => new CustomerDto(c.Id), (CustomerInputDto i) => new Customer { Id = i.Id }));
        var mapper = services.BuildServiceProvider().GetRequiredService<IEntityMapper>();

        Assert.Multiple(() =>
        {
            Assert.That(mapper.Map<OrderDto>(new Order { Id = 1 }).Id, Is.EqualTo(1));
            Assert.That(mapper.Map<CustomerDto>(new Customer { Id = 2 }).Id, Is.EqualTo(2));
        });
    }

    [Test]
    public void A_Map_Needs_UseManualMapping()
    {
        var services = new ServiceCollection();

        Assert.Multiple(() =>
        {
            Assert.That(() => services.UseEntities<OrderContext>(_ => { }).For<Order>(e => e.UseMapping<OrderDto, OrderInputDto>(ToDto, ToEntity)),
                Throws.InvalidOperationException.With.Message.Contains("UseManualMapping()"));
            Assert.That(() => services.UseEntities<OrderContext>(o => o.EntityMapConfiguratorFactory = _ => new Infrastructure.NullMapConfigurator())
                    .For<Order>(e => e.AddMapping((Order order) => new OrderSummaryDto(order.Id))),
                Throws.InvalidOperationException.With.Message.Contains("UseManualMapping()"));
        });
    }

    [Test]
    public void The_Shared_Attachment_Is_Mapped_By_The_Library()
    {
        var services = new ServiceCollection();
        services.UseEntities<OrderContext>(o => o.UseManualMapping()).WithAttachments(_ => null!);
        var mapper = services.BuildServiceProvider().GetRequiredService<IEntityMapper>();

        var dto = mapper.Map<AttachmentDto>(new Attachment { Id = 4, FileName = "a.txt", ContentType = "text/plain", Length = 2 });

        Assert.That((dto.Id, dto.FileName, dto.ContentType, dto.Length), Is.EqualTo((4, "a.txt", "text/plain", 2L)));
    }
}

# Entity Mapping

## EntityMapper

- A custom mapper should implement interface `IEntityMapper`
- A base class `EntityMapperBase` is provided with support for AfterMappers
- Built-in support for **AutoMapper** and **Mapster**, and for [maps you write yourself](#hand-written-maps) without a mapping library.


## AfterMapper

- They can be configured **globally** (interface based) or for specific **entity** types
- After mappers decorate DTOs **after the mapping engine** completes
- A base class `EntityAfterMapperBase` is provided

<!-- no-compile -->
```csharp
// interface
public interface IEntityAfterMapper
{
    bool CanMap(object source);
    void AfterMap(object source, object target);
}
public interface IEntityAfterMapper<in TSource, in TTarget> : IEntityAfterMapper
{
    void AfterMap(TSource source, TTarget target);
}
// base class
public abstract class EntityAfterMapperBase<TSource, TTarget> : IEntityAfterMapper<TSource, TTarget>
{
    public abstract void AfterMap(TSource source, TTarget target);
    public bool CanMap(object source)
}
```

## Convention-based mapping (Mapster)

When using **Mapster** (`options.UseMapsterMapping()`), the explicit `UseMapping<>()` and `AddMapping<>()` statements can be **omitted**. Mapster maps entities to and from their DTOs by convention, so as long as the entity and its DTOs share a **similar structure** (matching property names and types), the DTO type arguments on the controller are enough — no per-entity mapping registration is required.

You only need the explicit statements when:

- attaching an **AfterMapper** — `e.UseMapping<TDto, TInputDto>().After(...)` / `.AfterInput(...)`, or
- the Mapster config sets `RequireExplicitMapping` — `e.AddMapping<TSource, TTarget>()` registers a nested pair explicitly. It adds no member rule, so it does not change what the pair maps to.

A type pair whose shape differs from its entity, with a renamed or computed member, needs a **rule** in the engine's configuration (below). The rule applies wherever the pair is mapped, nested inside another DTO included; an AfterMapper runs for the read root only.

> **AutoMapper** (`options.UseAutoMapper()`) does **not** map by convention: every entity ↔ DTO pair must be registered explicitly (each `UseMapping<>()` / `AddMapping<>()` call performs a `CreateMap`). Without it, AutoMapper throws a missing-type-map error. A pair with a rule in the callback below is the exception: it gets no `UseMapping<>()` or `AddMapping<>()`, since that later, plain `CreateMap` of the same pair replaces the rule without an error. Its input pair then goes in the callback too, and mapped endpoints need the entity's DTOs declared with `e.Endpoints(o => o.UseDtos<TDto, TInputDto>())`: with neither `UseMapping` nor `UseDtos`, `MapEntityEndpoints` throws.

## Configuring the mapping engine

Both `UseMapsterMapping(...)` and `UseAutoMapper(...)` accept an optional callback to configure the underlying engine globally:

<!-- no-compile -->
```csharp
// Mapster — receives the shared TypeAdapterConfig
options.UseMapsterMapping(config =>
{
    config.Default.IgnoreNullValues(true);
    config.NewConfig<Order, OrderDto>()
        .Map(dto => dto.Total, order => order.Lines.Sum(l => l.Price));
});

// AutoMapper — receives the IServiceProvider and the IMapperConfigurationExpression
options.UseAutoMapper((sp, cfg) =>
{
    cfg.AddProfile<OrderMappingProfile>();
    cfg.CreateMap<Order, OrderDto>()
        .ForMember(dto => dto.Total, opt => opt.MapFrom(o => o.Lines.Sum(l => l.Price)));
});
```

Defaults applied by Regira (don't re-set these unless you mean to):

- **Mapster** enables `PreserveReference(true)` on the default config to prevent infinite recursion on circular references.
- **AutoMapper** sets `AllowNullCollections = true` and scans **no** profile assemblies automatically — register profiles and maps through this callback or the per-entity `UseMapping<>()` / `AddMapping<>()` statements.

> **Multiple `UseEntities<TContext>()` stacks** each calling `UseMapsterMapping()` share **one** `TypeAdapterConfig`, so every context's entity ↔ DTO mappings apply regardless of registration order. The `configure` delegates run eagerly in call order — the last call wins on conflicting settings.

## Hand-written maps

`options.UseManualMapping()` maps with your own code and needs no mapping package. Each entity passes its maps to
`UseMapping`, as lambdas, static methods or methods a source generator wrote. Nothing maps by convention, and it is the
one mapper of the whole application: every entity with DTOs passes its maps, in each `UseEntities()` call.

```csharp
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.DependencyInjection.Mapping;

public class Order : IEntity<int>
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public ICollection<OrderLine>? Lines { get; set; }
}
public class OrderLine : IEntity<int>
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int Quantity { get; set; }
}

public record OrderLineDto(int Id, int Quantity);
public record OrderDto(int Id, string? Name, IReadOnlyList<OrderLineDto>? Lines);
public record OrderInputDto(int Id, string? Name, IReadOnlyList<OrderLineDto>? Lines);

public static class OrderMaps
{
    public static OrderDto ToDto(Order order)
        => new(order.Id, order.Title, order.Lines?.Select(ToDto).ToList());
    public static OrderLineDto ToDto(OrderLine line)
        => new(line.Id, line.Quantity);

    // a new entity: set the Id and every member the input carries
    public static Order ToEntity(OrderInputDto input) => new()
    {
        Id = input.Id,
        Title = input.Name,
        Lines = input.Lines?.Select(l => new OrderLine { Id = l.Id, Quantity = l.Quantity }).ToList()
    };

    // what a PATCH merges into; needed here because Name is called Title on the entity
    public static OrderInputDto ToInput(Order order)
        => new(order.Id, order.Title, order.Lines?.Select(ToDto).ToList());
}

public class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

public static class OrderRegistration
{
    public static IServiceCollection AddOrders(this IServiceCollection services)
    {
        services
            .UseEntities<ShopContext>(o =>
            {
                o.UseDefaults();
                o.UseManualMapping();
            })
            .For<Order>(e =>
            {
                e.UseMapping<OrderDto, OrderInputDto>(OrderMaps.ToDto, OrderMaps.ToEntity, OrderMaps.ToInput);
                e.Related(x => x.Lines);
            });
        return services;
    }
}
```

- **Nested DTOs** are part of the entity's own map. A list response maps item by item, and a map for an entity also
  serves its derived types.
- **A member `toEntity` leaves out** is saved as its default on every update, unless it is `[ServerOwned]`. Without the
  `Id`, `POST /save` inserts a new row instead of updating.
- **`toInput`** is optional. A `PATCH` merges the sent members into the entity's JSON by member name; when an input
  member has another name than its entity member, a patch that leaves it out clears it, unless `toInput` supplies the
  input DTO instead. A related collection is the exception: left out, its rows stay. Set every other member in
  `toInput`: one it forgets is cleared by each patch that leaves it out. The row it receives is read without the related
  data `Includes()` loads behind a flag, so build a reference from its foreign key, not from the navigation.
- **After-mappers** run after your map, as with the mapping engines.
- **Attachments:** the library maps the default DTOs of `int`-keyed attachments and sets their `Uri`; attachments with
  another key type need maps of your own. An owner's map calls
  `attachment.ToDto()` and `input.ToEntity<OrderAttachment>()` (`using Regira.Entities.Mapping;`) for its `Attachments`.
  Attachment DTOs of your own take their maps on the attachment builder:
  `e.HasAttachments(x => x.Attachments, a => a.UseMapping<MyDto, MyInputDto>(toDto, toEntity))`.
- **`e.AddMapping<TSource, TTarget>(map)`** adds a map for a pair you map through `IEntityMapper` yourself.
  `Map(source, target)` onto an existing object is not supported.
- **At startup** (Development by default) a DTO pair of an entity, a controller or a mapped endpoint without a map stops
  the application with an error that names it, and so does a mapping engine registered after `UseManualMapping()`.
  An `IEntityMapper` of your own that wraps the manual one by replacing its registration turns both checks off.

### Maps generated by Mapperly

[Mapperly](https://mapperly.riok.app) (Apache-2.0) generates mapping code at compile time and warns about each member
it cannot map. Reference `Riok.Mapperly` in the project that holds the mapper, and pass its methods to `UseMapping`:

```csharp
using Riok.Mapperly.Abstractions;

public class Category : IEntity<int>
{
    public int Id { get; set; }
    public string? Title { get; set; }
}
public class CategoryDto
{
    public int Id { get; set; }
    public string? Name { get; set; }
}
public class CategoryInputDto
{
    public int Id { get; set; }
    public string? Name { get; set; }
}

[Mapper]
public static partial class CategoryMapper
{
    [MapProperty(nameof(Category.Title), nameof(CategoryDto.Name))]
    public static partial CategoryDto ToDto(Category category);
    [MapProperty(nameof(CategoryInputDto.Name), nameof(Category.Title))]
    public static partial Category ToEntity(CategoryInputDto input);
    [MapProperty(nameof(Category.Title), nameof(CategoryInputDto.Name))]
    public static partial CategoryInputDto ToInput(Category category);
}
```

<!-- no-compile -->
```csharp
e.UseMapping<CategoryDto, CategoryInputDto>(CategoryMapper.ToDto, CategoryMapper.ToEntity, CategoryMapper.ToInput);
```

Turn the warnings for unmapped members into errors in `.editorconfig`, so a new column cannot be forgotten:

```ini
dotnet_diagnostic.RMG012.severity = error
dotnet_diagnostic.RMG020.severity = error
```

## Dependency Injection

<!-- no-compile -->
```csharp   
services
    .UseEntities<MyDbContext>(options => {
        // ...

        options.UseMapsterMapping();
        // or
        options.UseAutoMapper();
        // or, without a mapping library:
        options.UseManualMapping();

        // global AfterMapper — register a class implementing IEntityAfterMapper<TSource, TTarget>
        options.AddAfterMapper<MyAfterMapper>();
        // ...or inline, without a dedicated class:
        options.AfterMap<MyModel, MyDto>((source, dto) => { /*...*/ });
    })
    .For<Order>(e =>
    {
        // ...

        // With Mapster this UseMapping<>() is only needed for the After/AfterInput hooks;
        // the Order <-> OrderDto/OrderInputDto mapping itself works by convention.
        e.UseMapping<OrderDto, OrderInputDto>()
            .After((item, dto) => { /*...*/ })
            .AfterInput((dto, item) => { /*...*/ });
        
        // AutoMapper needs every nested pair registered; with Mapster these only make the pairs explicit.
        // A pair whose shape differs needs a rule in UseMapsterMapping(...) / UseAutoMapper(...).
        e.AddMapping<OrderItem, OrderItemDto>();
        e.AddMapping<OrderItemInputDto, OrderItem>();
    });

```

## Overview

1. [Index](../README.md) — Overview of Regira Entities
1. [Entity Models](models.md) — Creating and structuring entity models
1. [Services](services.md) — Implementing entity services, repositories and the write pipeline
1. **[Mapping](mapping.md)** — Mapping Entities to and from DTOs
1. [Web Endpoints](web-endpoints.md) — Exposing entity operations as HTTP endpoints
1. [Normalizing](normalizing.md) — Data normalization techniques
1. [Attachments](attachments.md) — Managing file attachments
1. [Built-in Features](built-in-features.md) — Ready to use components
1. [Checklist](checklist.md) — Step-by-step guide for common tasks
1. [Practical Examples](examples.md) — Complete implementation examples

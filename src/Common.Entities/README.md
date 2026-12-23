# Regira Entities

Regira Entities is a generic, extensible framework for managing **data entities** in .NET applications. 
It provides a **standardized** way to handle CRUD operations, filtering, sorting, and includes, 
while allowing **customization** through generic type parameters, interfaces and specialized helper services.

## Installation

The core abstractions ship as `Regira.Entities`. The setup below additionally requires the DI, EF Core, and Web sibling packages:

```xml
<!-- Core abstractions and base types -->
<PackageReference Include="Regira.Entities" Version="6.*" />

<!-- Required for the sample below -->
<PackageReference Include="Regira.Entities.DependencyInjection" Version="6.*" />
<PackageReference Include="Regira.Entities.EFcore" Version="6.*" />
<PackageReference Include="Regira.Entities.Web" Version="6.*" />
```

## Core Concepts

### Generic Type Parameters

Understanding the generic type system is crucial:

| Type | Required | Purpose | Default (when omitted) | Example |
|------|----------|---------|---------|---------|
| TEntity | ✓ | The entity class | - | `Product` |
| TKey | ○ | Primary key type | `int` | `Guid`, `int` |
| TSearchObject | ○ | Advanced filtering | `SearchObject` | `ProductSearchObject` |
| TSortBy | ○ | Sorting enum | `EntitySortBy` | `ProductSortBy` |
| TInclude | ○ | Navigation properties enum | `EntityIncludes` | `ProductIncludes` |
| TDto | ○ | Read/display model (details & lists) | `TEntity` | `ProductDto` |
| TInputDto | ○ | Create/update model | `TEntity` | `ProductInputDto` |

### Architecture

- `IEntityService` is the central contract of this framework. Register an implementation for it — and all CRUD operations, filtering, sorting, and includes are handled through that single interface.
- `EntityRepository` provides the default implementation, but any custom class can be used instead.
- For APIs, using `EntityControllerBase` is sufficient: it registers the `IEntityService` automatically, requiring no additional wiring. The controller's generic type arguments must match those used when configuring the entity (see example below).

Main **functionality** of the service:

| Action  | Purpose |
|---------|---------|
| Details | Get a single item by ID, with all registered Navigation properties included (`RefetchAfterSave`, globally or via `SetReadBehavior(...)` per entity, tunes the save endpoints' response re-fetch, the includes it loads included) |
| List    | Get a (filtered, sorted & paged) collection of items, usually with limited or no Navigation properties |
| Save    | Create or Update an item, usually Navigation properties are excluded (when updating). However, child collections can be included |
| Remove  | Delete an item |

### Processing Pipeline

Assuming a `Repository` with a `DbContext` is being used.

**Read Pipeline:**

1. DbSet
1. QueryBuilders 
   1. Filters
   1. Sorting
   1. Paging
   1. Includes
1. Processors
1. Mapping (+AfterMappers)*

**Write Pipeline:**

1. Input (+DataAnnotations of the input DTO)*
1. Mapping (+AfterInput)*
1. Preppers (Repository)
1. Validators (Repository)
1. SaveChanges (DbContext)
   1. Primers (Interceptors)
   1. Normalizers (Interceptors)
   1. Submit changes
1. Reactors (after the commit)

*\*: only executed by the entity operations — the API controllers, or a request sent through `IEntitySender` (`Regira.Entities.Mediator`)*

**Pipeline Details:**
- **QueryBuilders**: Build IQueryable based on SearchObject, SortBy & Includes
- **Processors**: Modify entities after fetching (e.g. setting non-mapped properties)
- **Preppers**: Executed by the Repository before saving to prepare entities
- **Validators**: Executed by the Repository after every prepper, and on delete, to refuse a write with one 400 holding every error — the rules the input alone cannot tell, on the prepared entity, the stored row or other rows (FluentValidation plugs in through `Regira.Entities.Validation.FluentValidation`)
- **Primers**: run by an EF Core `SaveChangesInterceptor` when the DbContext executes SaveChanges
- **Normalizers**: fill the normalized search columns, in the same SaveChanges
- **Reactors**: Run once the save is committed, in a DI scope of their own (e.g. sending mail, starting a follow-up workflow when a status changes)
- **AfterMapper**: Decorates DTOs or Entities after Mapper completes (e.g. calculating URIs)

Diagrams of both pipelines and of the services behind them: [Services → Service Layer Architecture](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/services.html#service-layer-architecture).

## Dependency Injection

basic sample setup which whill register a `IEntityService` for Category, Product and Order entities, using the default `EntityRepository` implementation.

<!-- no-compile -->
```csharp
builder.Services
    .UseRegira(LICENSE) // optional; see the licensing note below
    .UseEntities<MyDbContext>(options =>
    {
        options.UseDefaults();
        options.UseMapsterMapping(); // the controllers map entities to DTOs (Regira.Entities.Mapping.Mapster)
    })
    .For<Category>()
    .For<Product, int, ProductSearchObject>(item => {
        // inline configuration
        item.SortBy(query => query.OrderBy(x => x.Title));
        item.Includes((query, _) => query.Include(x => x.Category));
        item.Filter((query, so) =>
        {
            if (so?.CategoryId?.Any() == true)
              query = query.Where(x => so.CategoryId.Contains(x.CategoryId));
            return query;
        });
    })
    .For<Order, int, OrderSearchObject, OrderSortBy, OrderIncludes>(item => {
        // external classes for configuration
        item.AddSortBy<OrderSortedBuilder>();
        item.AddIncludes<OrderIncludableBuilder>();
        item.AddFilter<OrderQueryFilter>();
        // the repository syncs the OrderItems collection on save
        item.Related(c => c.OrderItems);
    });

// controllers: an output and an input DTO per entity decide what a client reads and writes
[ApiController, Route("categories")]
public class CategoryController : EntityControllerBase<Category, CategoryDto, CategoryInputDto>;
[ApiController, Route("products")]
public class ProductController : EntityControllerBase<Product, int, ProductSearchObject, ProductDto, ProductInputDto>;
[ApiController, Route("orders")]
public class OrderController : EntityControllerBase<Order, int, OrderSearchObject, OrderSortBy, OrderIncludes, OrderDto, OrderInputDto>;
```

> **DTOs and authorization:** a controller base without DTOs (`EntityControllerBase<TEntity>`) returns every column of the entity and of what it includes, and its `POST`, `PUT`, `PATCH` and `save` set every column of the entity a client sends, and the generated endpoints are anonymous until the host requires authorization. See [Web Endpoints → Entity-typed controller bases](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/web-endpoints.html#entity-typed-controller-bases) and [Notes](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/web-endpoints.html#notes).

> **Nested objects in a write:** a write saves its own entity and the navigations declared as written with it (`Related()`, the attachments, `[WriteNested]`). A nested object without a key elsewhere answers 400, and one with a key only sets the foreign key. See [Services → Write Operations](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/services.html#write-operations).

> **Licensing:** this package (`Regira.Entities`) is Apache-2.0 — the abstractions are free to reference anywhere. The implementation packages (`Regira.Entities.EFcore`, `Regira.Entities.DependencyInjection`, `Regira.Entities.Mediator`, `Regira.Entities.Web`, the mapping and FluentValidation packages) carry the Regira Commercial License: free under the Community terms for individuals, open-source projects, education, non-profits and small organizations, and a plan for other organizations. Nothing is limited at runtime. Without a key that covers the release, Production logs a warning at startup and other environments an information line. Register a key with `services.UseRegira(configuration)` (reads `Regira:LicenseKeys`) **before** calling `UseEntities()`; keys and plans are at [regira.com/licensing](https://regira.com/licensing), and the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html) has the details.

> **Paging defaults:** set `options.DefaultPageSize` / `options.MaxPageSize` in the `UseEntities()` callback (or per entity with `e.SetPageSize(...)`) so List/Search endpoints page automatically; without a maximum, a request gets at most 1,000 rows. See [Web Endpoints → Paging](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/web-endpoints.html#paging).

> **AI-assisted setup:** connect the hosted Regira MCP server (`https://mcp.regira.com/mcp`) and your coding agent can search these docs, fetch examples, and scaffold entities end-to-end — see the [setup guide](https://regira.github.io/Regira-Packages/#using-regira-in-your-project).

## Overview

1. **[Index](https://regira.github.io/Regira-Packages/src/Common.Entities/)** — Overview of Regira Entities
1. [Entity Models](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/models.html) — Creating and structuring entity models
1. [Services](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/services.html) — Implementing entity services, repositories and the write pipeline
1. [Mapping](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/mapping.html) — Mapping Entities to and from DTOs
1. [Web Endpoints](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/web-endpoints.html) — Exposing entity operations as HTTP endpoints
1. [Normalizing](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/normalizing.html) — Data normalization techniques
1. [Attachments](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/attachments.html) — Managing file attachments
1. [Built-in Features](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/built-in-features.html) — Ready to use components
1. [Checklist](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/checklist.html) — Step-by-step guide for common tasks
1. [Practical Examples](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/examples.html) — Complete implementation examples

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).

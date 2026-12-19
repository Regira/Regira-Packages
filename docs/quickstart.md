# Quickstart — a CRUD API in five minutes

This walkthrough goes from an empty folder to a working entity CRUD/REST API on the Regira Entities stack. It needs no license key: outside Production a missing key is an information line (see [licensing](../licensing.md)).

> Prefer AI-assisted setup? Connect the [MCP server](../README.md#connect-the-mcp-server-recommended) and ask your agent to scaffold this instead — `get_bootstrap_guide` serves the full workflow.

## 1. Create the project and install packages

```sh
dotnet new webapi -n Shop.Api
cd Shop.Api
dotnet add package Regira.Entities.Web
dotnet add package Regira.Entities.Mapping.Mapster
dotnet add package Microsoft.EntityFrameworkCore.Sqlite --version "10.*"   # the TFM's major (net10.0)
```

`--version "10.*"` writes the range `10.*` into the `.csproj`. Replace it with the patch restore resolved (`dotnet list package` shows it), so every restore gets the same version.

`Regira.Entities.Web` transitively brings `Regira.Entities`, `Regira.Entities.DependencyInjection`, and `Regira.Entities.EFcore`. `Regira.Entities.Mapping.Mapster` maps entities to the DTOs the API sends and receives.

## 2. Define entities and a DbContext

Entities are plain classes implementing `IEntity<TKey>`:

```csharp
using Regira.Entities.Models.Abstractions;

public class Category : IEntity<int>
{
    public int Id { get; set; }
    public string Title { get; set; } = null!;
}

public class Product : IEntity<int>
{
    public int Id { get; set; }
    public string Title { get; set; } = null!;
    public decimal Price { get; set; }
    public int CategoryId { get; set; }
    public Category? Category { get; set; }
}
```

The DbContext stays a plain EF Core context — no Regira calls required in it:

```csharp
using Microsoft.EntityFrameworkCore;

public class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
}
```

## 3. Wire it up in Program.cs

```csharp
using Microsoft.EntityFrameworkCore;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.Mapping.Mapster;
using Regira.Licensing.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

builder.Services
    .AddDbContext<ShopContext>(db => db.UseSqlite("Data Source=shop.db;Foreign Keys=True"))
    .UseRegira(builder.Configuration)                  // license keys from Regira:LicenseKeys; optional
    .UseEntities<ShopContext>(o =>
    {
        o.UseDefaults();                               // interceptors + conventions auto-wired
        o.UseMapsterMapping();                         // entity <-> DTO mapping by property name
    })
    .For<Category>()
    .For<Product>();

var app = builder.Build();

// create the SQLite file on first run — no migrations in a quickstart. Delete shop.db after a model change.
using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<ShopContext>().Database.EnsureCreated();
}

app.MapControllers();
app.Run();
```

## 4. Add DTOs and controllers

A DTO pair per entity decides what the API exposes: the output DTO holds the columns a client may read, the input DTO
the ones it may write. The entity itself never crosses the wire, so a column added to it later stays private until a
DTO names it ([why](../src/Common.Entities/docs/web-endpoints.md#entity-typed-controller-bases)).

```csharp
public class CategoryDto
{
    public int Id { get; set; }
    public string Title { get; set; } = null!;
}
public class CategoryInputDto
{
    public string Title { get; set; } = null!;
}

public class ProductDto
{
    public int Id { get; set; }
    public string Title { get; set; } = null!;
    public decimal Price { get; set; }
    public int CategoryId { get; set; }
}
public class ProductInputDto
{
    public string Title { get; set; } = null!;
    public decimal Price { get; set; }
    public int CategoryId { get; set; }
}
```

One line per entity — `EntityControllerBase` registers list, details, search, save, and remove endpoints with filtering, sorting, and paging:

```csharp
using Microsoft.AspNetCore.Mvc;
using Regira.Entities.Web.Controllers.Abstractions;

[ApiController, Route("categories")]
public class CategoryController : EntityControllerBase<Category, CategoryDto, CategoryInputDto>;

[ApiController, Route("products")]
public class ProductController : EntityControllerBase<Product, ProductDto, ProductInputDto>;
```

The endpoints are anonymous until the host requires authorization, for example with
`app.MapControllers().RequireAuthorization()` ([Web endpoints → Notes](../src/Common.Entities/docs/web-endpoints.md#notes)).

## 5. Run it

```sh
dotnet run
```

Your API now serves CRUD endpoints at `/categories` and `/products`. Add the OpenAPI UI of your choice to explore them, or start from the runnable reference implementation in this repo — [`tests/Entities.TestApi`](../tests/Entities.TestApi) — which adds search objects, sorting/include enums, DTO mapping, attachments, and the Scalar UI.

## Where next

- [Entity models](../src/Common.Entities/docs/models.md) — keys, timestamps, archiving, normalization
- [Web endpoints](../src/Common.Entities/docs/web-endpoints.md) — the generated API surface, paging defaults
- [Practical examples](../src/Common.Entities/docs/examples.md) — a full webshop scenario
- [Samples & demos](../README.md#samples--demos) — sample repos and live apps built on these packages
- [Licensing](../licensing.md) — Community and Commercial, and what each key state logs

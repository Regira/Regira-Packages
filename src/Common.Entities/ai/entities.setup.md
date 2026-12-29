# Regira Entities — Project Setup

> **AI Agent Rule**: Follow this guide to scaffold a new Regira Entities API project from scratch.
> Start from the **`BasicApi`** template in the shared project setup guide — `get_package(id: "Regira.Setup", section: "project.setup")` — and apply the Entities-specific additions below.
> In consumer repositories, prefer extracted `.regira/instructions/project.setup.md` when it exists locally. If it is not available yet, use the fallback baseline in this guide and keep the API surface aligned with `app.MapOpenApi()` plus `app.MapScalarApiReference()`, both mapped inside `if (app.Environment.IsDevelopment())`.
> When available, combine with [`entities.namespaces.md`](./entities.namespaces.md) for exact `using` directives
> and [`entities.examples.md`](./entities.examples.md) for complete working code.
>
> The numbered **P-steps** below (P1–P4) are the one-time project bootstrap — distinct from the per-entity **Steps 1–14** in [`entities.instructions.md`](./entities.instructions.md#entity-implementation-workflow).

---

## Defaults

**Defaults (unless instructed otherwise):**
- **Database**: SQLite (`Microsoft.EntityFrameworkCore.Sqlite`)
- **Database initialization**: prefer `Database.EnsureCreated()` for the default SQLite starter/test setup; keep the local database disposable and do not scaffold an initial migration unless the user explicitly asks for migrations or chooses a more mature database
- **Mapping**: Mapster (`Regira.Entities.Mapping.Mapster`)
- **Project structure**: Per-entity folders in a single project; the layered solution once one of its triggers applies (§Project Structure)
- **Service layer**: Default `EntityRepository` (unless complex logic requires wrapping)
- **Many-to-many relationships**: prefer option A
- **Web endpoints**: Controllers inheriting from `EntityControllerBase`

---

## Project Structure

Two layouts, one file set. An entity is always the same files under the same names — model, DTOs, search object, `SortBy`/`Includes` enums, query builder, normalizer, manager/processor, `{Entity}ServiceConfiguration.cs` — and the two layouts differ only in which project and folder each file lives in. Start with the single project; move to the layered solution when one of its triggers applies.

**One type per file, named after it, by default.** The trees below are literal: `Order.cs` holds `Order`, `OrderDto.cs` holds `OrderDto`, and each controller has a file of its own. The guides' examples often put several types in one code block so they read together; that is not a file layout, so split the block when you copy it. Be pragmatic, but weigh what a shared file costs:

- **Review:** a change to one type should read as one file's diff, under that type's name.
- **Parallel work:** developers or agents who edit different types in the same file get merge conflicts; separate files merge cleanly.
- **Growth:** the layered solution below moves each file into a layer project (DTOs to `Models`, processors to `Services`), and a file that mixes layers has to be split first.
- **Finding and editing:** a type is found by its file name, and an agent reads and changes a small file without loading or touching its neighbours.

Types that are small and always change together may share a file: an entity's DTOs and enums in a small app (up to about seven registered entities, Checklist 0), or an enum only one class uses. Controllers and services keep a file each, and a larger app keeps one type per file throughout, since it is built to grow and be reviewed. Nested types and `file`-scoped types stay in their file, as C# requires. Whatever the app chooses, it chooses once: every folder follows the same layout.

### Single project (default)

The recommended **per-entity folder structure** — one folder per entity under `Entities/`, keeping its model, DTOs, search object, processor/manager, and service configuration together. Controllers live under `Controllers/` (one per entity), the DbContext under `Data/`, and DI wiring under `Extensions/`:

```
Webshop.API/
├── Controllers/
│   ├── CategoryController.cs
│   ├── CustomerController.cs
│   ├── OrderController.cs
│   └── ProductController.cs
├── Data/
│   └── WebshopDbContext.cs
├── Entities/
│   ├── Categories/
│   │   ├── Category.cs
│   │   ├── CategoryDto.cs
│   │   ├── CategoryInputDto.cs
│   │   ├── CategoryProcessor.cs
│   │   ├── CategorySearchObject.cs
│   │   ├── CategoryServiceConfiguration.cs
│   │   ├── RelatedCategory.cs
│   │   ├── RelatedCategoryDto.cs
│   │   └── RelatedCategoryInputDto.cs
│   ├── Customers/
│   │   ├── Customer.cs
│   │   ├── CustomerDto.cs
│   │   ├── CustomerInputDto.cs
│   │   └── CustomerServiceConfiguration.cs
│   ├── Orders/
│   │   ├── Order.cs
│   │   ├── OrderDto.cs
│   │   ├── OrderIncludes.cs
│   │   ├── OrderInputDto.cs
│   │   ├── OrderLine.cs
│   │   ├── OrderLineDto.cs
│   │   ├── OrderLineInputDto.cs
│   │   ├── OrderManager.cs
│   │   ├── OrderNormalizer.cs
│   │   ├── OrderQueryBuilder.cs
│   │   ├── OrderSearchObject.cs
│   │   ├── OrderServiceConfiguration.cs
│   │   └── OrderStatus.cs
│   └── Products/
│       ├── Product.cs
│       ├── ProductCategory.cs
│       ├── ProductCategoryDto.cs
│       ├── ProductCategoryInputDto.cs
│       ├── ProductDto.cs
│       ├── ProductInputDto.cs
│       ├── ProductQueryBuilder.cs
│       ├── ProductSearchObject.cs
│       ├── ProductServiceConfiguration.cs
│       └── ProductSortBy.cs
├── Extensions/
│   └── ServiceCollectionExtensions.cs
└── Program.cs
```

#### Beyond entities (larger apps)

A small app needs nothing more. Once an app carries code that belongs to no single entity — workflow services,
security filters, background jobs, seeders, helpers — give each kind its own folder beside `Entities/`, so an
entity folder keeps only its entity's files (the set above, plus that entity's own prepper, processor and query
builder):

```
Webshop.API/
├── Data/
│   └── Seeding/        # seeders
├── Infrastructure/     # host and cross-cutting concerns, e.g. HostingExtensions.cs
│   ├── Security/       # role constants, row-scope and write filters, claims factory
│   └── Jobs/           # background services
├── Services/           # domain services spanning entities: workflows, notifications, code generators, a scoped WorkflowContext
└── Utilities/          # helpers that reference no app type: formatting, date and string math
```

`Utilities/` holds no app type — a helper that needs an entity or the `DbContext` is a service. Don't reuse
Regira's own `*Utility` names there (`DateTimeUtility`): with both namespaces imported the simple name is
ambiguous (CS0104).

### Layered solution

The shape of a large application. A small domain (up to about seven registered entities — Checklist 0) fits a single project: none of the triggers below pays for a split at that size, and dividing a small app into layer projects adds `.csproj` files and buys nothing.

Split the single project into one project per **technical layer** once the domain has outgrown that size **and** one of these applies:

- more than one host shares the domain — a second API, a worker, or a console tool that must stay independent of the web host (a seeding console alone does not qualify: the default setup seeds in the web host between `Build()` and `Run()`, and a console can reference the API project directly);
- a second `DbContext` (accounts/identity in a context of their own — Identity in the domain's own `DbContext` is not a second context and does not call for a split);
- several domains, each with many entities;
- the domain is consumed by more than one application.

Two principles decide every file's home:

1. **Projects by layer, mirroring the package stack.** Each layer project references only the package its layer needs, so the project graph is the package graph of §Packages: `Models` → `Data` → `Services` → `DependencyInjection` → host. Abstractions two stacks share — and no entities — go in an optional `Webshop.Core` any layer may reference.
2. **Domain folders repeat across layers.** Inside every layer project the folders are per domain, then per entity — a folder per entity where it has several files (`Models`, `Services`), one file per entity where it has one (`DependencyInjection`). The same path recurs in every layer, and namespaces follow the folders (`Webshop.Models.Catalog.Products`).

Layer projects live under `src/`, hosts and tools under `app/`. The Webshop example with two domains — `Catalog` (Products, Categories) and `Sales` (Customers, Orders):

```
src/
├── Webshop.Models/                    → Regira.Entities
│   ├── Catalog/
│   │   ├── Categories/                Category.cs · CategoryDto.cs · CategoryInputDto.cs · CategorySearchObject.cs · RelatedCategory*.cs
│   │   └── Products/                  Product.cs · ProductDto.cs · ProductInputDto.cs · ProductSearchObject.cs · ProductSortBy.cs · ProductCategory*.cs
│   └── Sales/
│       ├── Customers/                 Customer.cs · CustomerDto.cs · CustomerInputDto.cs
│       └── Orders/                    Order.cs · OrderDto.cs · OrderInputDto.cs · OrderSearchObject.cs · OrderIncludes.cs · OrderStatus.cs · OrderLine*.cs
├── Webshop.Data/                      → Regira.Entities.EFcore + the EF Core provider; references Models
│   └── WebshopDbContext.cs
├── Webshop.Services/                  references Data + Models (Regira.Entities.EFcore arrives through Data)
│   ├── Catalog/
│   │   ├── Categories/                CategoryProcessor.cs
│   │   └── Products/                  ProductQueryBuilder.cs
│   └── Sales/
│       └── Orders/                    OrderQueryBuilder.cs · OrderNormalizer.cs · OrderManager.cs
└── Webshop.DependencyInjection/       → Regira.Entities.DependencyInjection + Regira.Entities.Mapping.Mapster; references Services
    ├── Catalog/                       CatalogServiceConfiguration.cs · CategoryServiceConfiguration.cs · ProductServiceConfiguration.cs
    ├── Sales/                         SalesServiceConfiguration.cs · CustomerServiceConfiguration.cs · OrderServiceConfiguration.cs
    └── Extensions/
        └── ServiceCollectionExtensions.cs
app/
├── Webshop.API/                       → Regira.Entities.Web; references DependencyInjection
│   ├── Controllers/                   CategoryController.cs · CustomerController.cs · OrderController.cs · ProductController.cs
│   ├── Infrastructure/
│   │   └── HostingExtensions.cs
│   ├── Program.cs
│   └── appsettings.json
└── Webshop.Seeder/                    console (`ConsoleWithLogging`); references DependencyInjection only — no Regira.Entities.Web
    └── Program.cs
```

DI has three levels, each a file in `Webshop.DependencyInjection`. The root also owns the license registration and `AddDbContext` — in the single project P3 and P4 put both in `Program.cs` — so every host, API or console, gets the same license, context and provider from one call:

<!-- no-compile -->
```csharp
// Extensions/ServiceCollectionExtensions.cs — root: the one call every host makes
public static IServiceCollection AddEntityServices(this IServiceCollection services, IConfiguration configuration)
    => services
        .UseRegira(configuration)   // Regira.Licensing.DependencyInjection — the license keys under Regira:LicenseKeys
        .AddDbContext<WebshopDbContext>(o => o.UseSqlite(configuration.GetConnectionString("Default")))
        .UseEntities<WebshopDbContext>(options =>
        {
            options.UseDefaults();
            options.UseMapsterMapping();
        })
        .AddCatalog()
        .AddSales();

// Catalog/CatalogServiceConfiguration.cs — domain aggregator: one chain per domain
public static EntityServiceCollection<WebshopDbContext> AddCatalog(this IEntityServiceCollection<WebshopDbContext> services)
    => services
        .AddProducts()
        .AddCategories();

// Catalog/ProductServiceConfiguration.cs — per entity: identical to the single-project file
public static EntityServiceCollection<WebshopDbContext> AddProducts(this IEntityServiceCollection<WebshopDbContext> services)
    => services.For<Product, ProductSearchObject, ProductSortBy, EntityIncludes>(e =>
    {
        e.AddFilter<ProductQueryBuilder>();
        // …
    });
```

**What does not change**

- Every per-entity file keeps its name, content and `.For<>()` registration. Single project → layered is a move by suffix, not a rewrite: the entity and its plain domain enums (`OrderStatus.cs`), `*Dto.cs`, `*SearchObject.cs`, `*SortBy.cs`, `*Includes.cs` to `Models`; `*QueryBuilder.cs`, `*Normalizer.cs`, `*Manager.cs`, `*Processor.cs` to `Services`; `*ServiceConfiguration.cs` to `DependencyInjection`; `*Controller.cs` stays in the host.
- The P4 signature rule (`this IEntityServiceCollection<TContext>` in, `EntityServiceCollection<TContext>` out) holds at all three levels, and the simple/complex classification (Checklist 0) covers the same entities.
- P2–P4 apply as written: the web host still calls `ConfigureDefaultJsonOptions()` and keeps its controllers; a console host references only `DependencyInjection` (§Packages, console row) and seeds per [`entities.instructions.md`](./entities.instructions.md#seeding-via-ientityservice) — §Seeding via IEntityService.

Controllers stay in the host; when a second host must serve the same endpoints, move `Controllers/` into a `Webshop.Web` class library (references `Regira.Entities.Web` + `DependencyInjection`) that both hosts reference.

The folders of *Beyond entities* map onto the layers: cross-entity domain services into `Webshop.Services` (under
their domain folder), helpers into a `Utilities/` folder of `Webshop.Core`, seeders beside the host that runs
them, and `Infrastructure/` stays in each host — except role constants, which move to `Webshop.Core` once a
layer below the host needs them.

---

## Checklist

0. **Plan the simple/complex split first.** Mark every entity *simple* or *complex* **before** scaffolding — it sets each entity's endpoints and controller generics. Definitions, the decision table, and a worked example: [entities.instructions §Step 0](./entities.instructions.md#step-0--classify-every-entity-before-scaffolding).
0.5. **Pin your EF Core provider to your target framework.** Regira's EF Core packages multi-target, so the provider you add (`Microsoft.EntityFrameworkCore.Sqlite`/`.SqlServer`/`Npgsql.EntityFrameworkCore.PostgreSQL`/…) **must match the EF Core major for your TFM**: **`net8.0`/`net9.0` → 9.x**, **`net10.0` → 10.x**, **`net11.0` → 11.x**. A mismatch builds cleanly but crashes on the first query — see [Troubleshooting](./entities.instructions.md#troubleshooting). For MySQL on `net10.0`, pick a provider with a 10.x release, such as `MySql.EntityFrameworkCore` 10.x (`options.UseMySQL(connectionString)`). It cannot read `DateOnly` or `TimeOnly` columns: store those through value converters in `ConfigureConventions` (`configurationBuilder.Properties<DateOnly>().HaveConversion<DateOnlyConverter>()`, with a `ValueConverter<DateOnly, DateTime>` of your own). `Regira.DAL.MySQL` (Dapper) and `Regira.DAL.MySQL.MySqlBackup` (dump and restore) are not EF Core providers.
1. Create an ASP.NET Core Web API project — use the **`BasicApi`** template in the shared project setup guide (`get_package(id: "Regira.Setup", section: "project.setup")`) as the starting point.
2. Add required packages to `.csproj`.
3. Create `YourDbContext` deriving from `DbContext`.
4. Configure `Program.cs`.
5. Create the DI extension method (`AddEntityServices`).
6. Add entities — see [Entity Implementation Workflow](./entities.instructions.md#entity-implementation-workflow).

---

## Packages

Each package references the one below it, so installing the top of the stack pulls the rest in
transitively. **A Web API needs only two references: `Regira.Entities.Web` + a mapper.**

```
Regira.Entities.Web                       ← Web API entry point — EntityControllerBase + HTTP endpoints
├─ Regira.Entities.Mediator               the requests the endpoints send (IEntitySender) — for jobs too
└─ Regira.Entities.DependencyInjection    ← non-web entry point — UseEntities() / .For<>()
   └─ Regira.Entities.EFcore              EntityRepository (EF Core)
      └─ Regira.Entities                  abstractions / interfaces

Regira.Entities.Mapping.Mapster           ← add separately — DTO mapping (NOT pulled transitively)
Regira.Entities.Validation.FluentValidation ← optional — AbstractValidator rules as entity validators
```

| Host | Install |
|---|---|
| **Web API** (default) | `Regira.Entities.Web` + `Regira.Entities.Mapping.Mapster` |
| **Console / worker** (no HTTP) | `Regira.Entities.DependencyInjection` + `Regira.Entities.Mapping.Mapster` |

> `Regira.Entities.Mapping.AutoMapper` is the alternative for an app that already maps with AutoMapper; Mapster
> stays the default for any other. Its AutoMapper floor is pinned to 14.0.0 — the last MIT-licensed release —
> which restores with three **NU1903 high-severity advisories**
> (GHSA-rvv3-g6hj-g44x, GHSA-6vhm-j9h7-f9gh, GHSA-gpwp-5797-mjff). AutoMapper 16.3.0 fixes all three, under its
> vendor's RPL-1.5 or paid licence: reference AutoMapper 16.3.0 in the app under that licence, or accept the
> advisories consciously. 7.0 is planned to require AutoMapper 17, and with it one of those two licences.

> **EF Core provider** (e.g. `Microsoft.EntityFrameworkCore.Sqlite`): pin its major to your TFM — see **Checklist 0.5**.
>
> | Your TFM | EF Core provider major |
> |---|---|
> | `net8.0` / `net9.0` | **9.x** |
> | `net10.0` | **10.x** |
> | `net11.0` | **11.x** — MySQL has no stable EF Core 11 provider yet (`MySql.EntityFrameworkCore` 11 is a preview, Pomelo stops at 9.x), so a MySQL app stays on `net10.0` |
>
> A mismatch (e.g. an EF Core 10 provider on `net8.0`) **restores and builds cleanly, then throws on the first
> query at runtime** — the hardest variant to diagnose. Pin the provider major explicitly.
>
> 7.0 drops the `net8.0` build: an app on `net8.0` or `net9.0` moves to `net10.0` before it takes 7.0.

**Optional — entity attachments:** `Regira.IO.Storage` (local file system / SFTP) or
`Regira.IO.Storage.Azure` (Azure Blob Storage).

> **NuGet advisory on a transitive dependency (NU1902 / NU1903).** A package can pull in a version that carries a
> security advisory. The SQLite provider is the common case: GHSA-2m69-gcr7-jv3q (CVE-2025-6965, moderate, so
> **NU1902**) affects `SQLitePCLRaw.lib.e_sqlite3` up to **2.1.11**, which `Microsoft.EntityFrameworkCore.Sqlite`
> brings on every **8.0.x** and on **10.0.10 and earlier**. From **10.0.11** on it brings 2.1.12, past the
> advisory, and needs nothing. Options:
> - **Float the transitive up** by referencing the bundle directly at a version past the advisory — the same
>   `2.1.x` line the provider was built against:
>   ```xml
>   <PackageReference Include="SQLitePCLRaw.bundle_e_sqlite3" Version="2.1.12" />
>   ```
>   Then verify the advisory is gone: `dotnet list package --vulnerable --include-transitive`.
> - **Or accept/suppress it** when no fixed version is available and the advisory does not affect your usage:
>   ```xml
>   <PropertyGroup>
>     <NoWarn>$(NoWarn);NU1903</NoWarn>
>   </PropertyGroup>
>   ```
>   Re-check on each restore and drop the suppression once a patched version ships.

**Known-good package versions.** What these guides assume, so nothing resolves from `*`. Two kinds of row: an **exact pin** you copy verbatim, and a **major constraint** where the patch is whatever `dotnet add package` resolves today — never invent a patch number for those.

| Package | Version |
|---|---|
| `Regira.Entities.*` | major **6**; resolve the patch at add time. Take the version `dotnet add package` resolves for each `Regira.*` package: a release ships only the packages it changes, so `Regira.Entities.Web` and `Regira.Entities.Mapping.Mapster` may differ by patch. Never pin one below what another `Regira.*` package requires, or restore reports NU1605 |
| `Microsoft.OpenApi` | **no direct reference** — it arrives through `Microsoft.AspNetCore.OpenApi`, whose range is the compatible one by definition — from **10.0.11** on it is past the 2.x advisory (10.0.12 → `[2.12.0, 3.0.0)`); 10.0.10 and earlier pull the vulnerable 2.0.0, one more reason that package is added first (below). It must stay on **2.x**: 3.x breaks the .NET 10 OpenAPI source generator, and `dotnet add package Microsoft.OpenApi` resolves 3.x with at most an NU1608 warning. Overriding it anyway? Pin by hand the version restore already resolves (`dotnet list package --include-transitive`) — anything lower fails restore with NU1605 |
| `SQLitePCLRaw.bundle_e_sqlite3` | **no direct reference** on EF Core Sqlite **10.0.11** or later, which brings 2.1.12, past GHSA-2m69-gcr7-jv3q; on net8 or 10.0.10 and earlier pin **2.1.12** (the advisory note above) |
| `System.Security.Cryptography.Pkcs` | **no direct reference** on `Microsoft.EntityFrameworkCore.SqlServer` **10.0.15** or later (and 11.x), which brings 10.0.13, past GHSA-846f-f764-76mx; on 10.0.14 and earlier the provider's `Microsoft.Data.SqlClient` 6.1.7 brings 9.0.11 (NU1903), so update the provider, or pin **10.0.13**. `Regira.DAL.SqlServer` brings the patched line itself (10.0.16, 11.0.1 on `net11.0`): beside it, add no pin of your own, since a lower one fails restore with NU1605 |
| `Microsoft.Bcl.Cryptography` | **no direct reference** beside `Regira.Security.Authentication` **6.7.0** or later, which brings **10.0.16** on `net10.0` and **11.0.1** on `net11.0`, past GHSA-jhxf-6qff-p2jg (`net8.0`'s graph does not contain it). Without it, `Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.15 or 11.0.0 brings 10.0.2 through `Microsoft.IdentityModel.Tokens` 8.19.2 (NU1903): pin **10.0.16** (**11.0.1** on `net11.0`). Beside Regira, add no pin of your own, since a lower one fails restore with NU1605 |
| `Microsoft.EntityFrameworkCore.*` (+ provider) | major must equal the TFM's EF Core major (`net10.0` → **10.x**, `net11.0` → **11.x**, see Checklist 0.5); resolve the patch at add time |
| `Microsoft.AspNetCore.OpenApi` | major must equal your TFM (`net10.0` → **10.x**, `net11.0` → **11.x**); resolve the patch at add time. ⚠️ `dotnet new webapi` pins the patch its SDK shipped with, which can sit below the floor **`Regira.Security.Authentication.Web`** sets (SDK 10.0.400 writes `10.0.11`; the floor is `10.0.15` on `net10.0`, `11.0.0` on `net11.0`) — adding sign-in then trips NU1605 until you raise the pin |
| `Scalar.AspNetCore` | major **2**; resolve the patch at add time |
| `Serilog.AspNetCore`, `Serilog.Settings.Configuration` | major = the TFM's (`net10.0` → **10.x**, `net11.0` → **11.x**) — never a preview; resolve the patch at add time. Unversioned, `dotnet add package` takes the newest major, which on `net10.0` lifts the app onto .NET 11's packages |
| `Serilog.Sinks.Console`, `Serilog.Sinks.File` | latest **stable** major — never a preview. They arrive transitively with `Serilog.AspNetCore`, so add them explicitly only if you pin them |

**Add them as commands, not as hand-written XML.** Which rows you may type by hand is then structural rather than a rule to remember: only the conditional pin below is XML, and every major-constraint row resolves its own patch.

```bash
dotnet add package Microsoft.AspNetCore.OpenApi --version "10.*"   # first — lifts the template's pin, so adding auth later can't downgrade (see below)
dotnet add package Regira.Entities.Web            # resolves the newest stable as a concrete pin; check it's a 6.x
dotnet add package Regira.Entities.Mapping.Mapster    # its own newest 6.x; the patch may differ from the row above
dotnet add package Microsoft.EntityFrameworkCore.Sqlite --version "10.*"   # the TFM's major; unversioned it takes 11.x → NU1202
dotnet add package Scalar.AspNetCore --version "2.*"   # the table's major; unversioned it takes 3.x
dotnet add package Serilog.AspNetCore --version "10.*"   # the TFM's major, as EF Core above
dotnet add package Serilog.Settings.Configuration --version "10.*"
```

A `Microsoft.AspNetCore.*` or `Microsoft.EntityFrameworkCore.*` package, or another EF Core provider (Npgsql, MySql), is added with the TFM's major (`--version "10.*"` on `net10.0`, `"11.*"` on `net11.0`): unversioned, it takes the newest major once that ships, and .NET 11's packages restore into `net10.0` silently (OpenApi) or fail with NU1202 (EF Core, Identity). Then pin the patch restore resolved (`dotnet list package`), so nothing resolves from `*`.

> **⚠️ Adding sign-in later?** `Regira.Security.Authentication.Web` is the only `Regira.*` package that
> floors `Microsoft.AspNetCore.OpenApi`, so referencing it while `dotnet new webapi`'s stale pin is still in
> place fails restore with **NU1605**. Raising the pin first (above) avoids it. If you hit it anyway,
> `dotnet add package Microsoft.AspNetCore.OpenApi --version "10.*"` clears it — that command still lands while the downgrade
> is live, and no hand-editing is needed.

```xml
<!-- only on net8, or EF Core Sqlite 10.0.10 and earlier: the one row that is pinned rather than resolved -->
<PackageReference Include="SQLitePCLRaw.bundle_e_sqlite3" Version="2.1.12" />
```

⚠️ A patch number you invent restores with **NU1603** ("*x.y.z was not found; x.y.z+n was resolved instead*") — or **NU1605** when a sibling package pulls a higher version of the same dependency. NU1603 is a warning, so a hand-authored `.csproj` can carry a version that does not exist and still build; **NU1605 is an error by default** and stops the restore dead.

---

## P1: Project Files

> Start from the **`BasicApi`** template in the shared project setup guide and apply the Entities-specific additions below.
> **Needs sign-in?** Stay on `BasicApi` and layer `SelfHostingApiWithAuth`'s auth registrations onto it — the
> selection guide's *Standard hosted API with auth* row spells out which parts to take. Hosting and auth are
> separate choices; this combination is ordinary, not a deviation.
> - **Via MCP:** call `get_package(id: "Regira.Setup", section: "project.setup")` to read the template.
> - **Via local extraction:** read `.regira/instructions/project.setup.md` if it exists.
> - **Fallback (if neither is available):** ASP.NET Core Web API project, thin `Program.cs`, DI via extension methods, `app.MapOpenApi()` (requires `Microsoft.AspNetCore.OpenApi`), `app.MapScalarApiReference()` (requires `Scalar.AspNetCore` + `using Scalar.AspNetCore;`), both mapped inside `if (app.Environment.IsDevelopment())`, `builder.Services.AddProblemDetails()` with `app.UseExceptionHandler()` right after `builder.Build()` (an unhandled exception answers a problem with a `traceId`, not an empty 500), and no `UseSwaggerUI()`.

> **⚠️ Source encoding — keep `.cs` files ASCII-only.** A `.cs` file saved as UTF-8 *without* a BOM that
> contains non-ASCII characters (`→`, `×`, `é`, an em dash, smart quotes — in comments, seed data or string
> literals) is misread by the C# compiler/tooling on Windows as Windows-1252, producing mojibake
> (`Lille Studio â€” Meeting rooms`) that survives into the database and out through the API.
>
> **Write plain ASCII and use `\uXXXX` escapes for any non-ASCII literal** (`\UXXXXXXXX` above U+FFFF — every
> emoji; a `@"..."` or raw string literal processes no escapes, so keep such text in a regular string). That is the only remedy that
> holds when files are written by a tool: an `.editorconfig` configures *editors*, so a process writing bytes
> directly ignores it and every file it creates is BOM-less regardless. Non-ASCII prose in comments is the
> norm, so this bites early and the fix is a full reseed.
>
> Audit and escape an existing file without improvising a script — this reads first and writes once, so a
> failure mid-way cannot truncate the source; it drops a BOM, and it holds no backslash for a shell to mangle
> (`chr(92)`), so it runs unchanged from bash and PowerShell:
> ```bash
> # report every non-ASCII character, with its line number
> grep -nP "[^\x00-\x7F]" Data/SeedCatalog.cs
> # rewrite the file with \uXXXX / \UXXXXXXXX escapes in place of them
> python -c "import sys,io; p=sys.argv[1]; s=io.open(p,encoding='utf-8-sig').read(); e=lambda c: chr(92)+('u%04x'%ord(c) if ord(c)<65536 else 'U%08x'%ord(c)); io.open(p,'w',encoding='ascii').write(''.join(c if ord(c)<128 else e(c) for c in s))" Data/SeedCatalog.cs
> ```
>
> If you do write non-ASCII, the file must carry a UTF-8 BOM — verify it after writing, per file, and pin the
> editor default with an `.editorconfig` at the repo root:
>
> ```ini
> root = true
>
> [*.cs]
> charset = utf-8-bom
> indent_style = space
> indent_size = 4
> ```

---

## P2: Create DbContext

> **→ See:** [`entities.examples.md`](./entities.examples.md) — DbContext

- Call `modelBuilder.SetDecimalPrecisionConvention()` in `OnModelCreating` for global decimal precision (default `(18, 4)`) — on the default SQLite add no value converter for decimals: which aggregates and sorts translate on which target is in `entities.patterns` → *Cross-entity aggregates & report endpoints*
- UTC dates need no configuration here: the UTC date convention is auto-wired by `UseEntities(e => e.UseDefaults())` (see P3), so all `DateTime` values round-trip as UTC and JSON gets the ISO 8601 `Z` suffix. (Standalone EF without the entities stack: `configurationBuilder.SetUtcDateTimeConvention()` in `ConfigureConventions`, or `.AddUtcDateTimeConvention()` in `AddDbContext`.)
- Soft delete needs no configuration here either: the archived query filter (`e => !e.IsArchived` on every `IArchivable` entity) is auto-wired by `UseEntities<TContext>(e => e.UseDefaults())` (see P3) and applied after everything `OnModelCreating` configured. ⚠️ A `DbContext` you construct yourself — `new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()…Options)` in tests, a design-time factory, a seeding tool — bypasses that wiring: add `.AddArchivedQueryFilter()` to those options, or call `modelBuilder.SetArchivedQueryFilter()` at the end of `OnModelCreating` (after your own `HasQueryFilter(...)` calls, exactly once). Startup validation errors out on a model that ends up without it. Round-trip: [`entities.patterns.md`](./entities.patterns.md) → Soft Delete.
- **Consequence (`net10.0` and later, where a real query filter is installed):** EF then logs one `PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning` per relationship whose required principal is `IArchivable`. ⚠️ **Check what the principal is before suppressing it.** For an aggregate parent (`Order` → its lines) it is the intent, and the golden path's startup-warning checkpoint expects it. For **reference data** — a category/status/type that separately-registered entities point at through a required FK — it is a silent data bug: the filter propagates into `Include(...)` as an inner join, so those rows vanish from `items` while `/search` still counts them. Such an entity should not be `IArchivable` at all (real `DELETE` + `OnDelete(Restrict)` → 409), or its FK should be optional; startup validation warns on the shape. See [`entities.patterns.md`](./entities.patterns.md) → Soft Delete. Once confirmed benign, ignore it on the **`AddDbContext` options builder** (P3 below, not here in `OnModelCreating`) with `using Microsoft.EntityFrameworkCore.Diagnostics;` + `.ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning))` — the ignore covers every such pair in the context, while Regira's startup validation still reports each separately registered dependent behind a required foreign key without a query filter of its own — and add a matching `HasQueryFilter(x => !x.Parent!.IsArchived)` for any dependent you query *directly* rather than through its parent.

```csharp
using Regira.DAL.EFcore.Extensions;      // SetDecimalPrecisionConvention

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    // public DbSet<Product> Products => Set<Product>();   // add per entity

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.SetDecimalPrecisionConvention(); // global decimal precision, default (18, 4)
        // configure relationships per entity here
    }
}
```

---

## P3: Program.cs

**Changes to BasicApi**
<!-- no-compile -->
```csharp
// ... usings from BasicApi
using Microsoft.EntityFrameworkCore;

// HTTP contract: ignore reference cycles + nulls, serialize enums as names, read DateTimes as UTC — applied to BOTH the MVC
// options and Http.Json.JsonOptions, the set AddOpenApi() and minimal-API results read, so the generated
// schema matches the wire format — plus the entity-exception filter (400 / 403 / 404 / 409) for every action.
builder.Services.AddControllers();
builder.Services.ConfigureDefaultJsonOptions();   // Regira.Entities.Web.DependencyInjection

// add DbContext — only the provider is needed here: UseEntities(e => e.UseDefaults()) (inside
// AddEntityServices) auto-wires the primer/normalizer/auto-truncate interceptors and the UTC date
// convention (DateTime values round-trip as UTC → Z suffix in JSON) into these options
builder.Services.AddDbContext<AppDbContext>(options =>
    // use DB provider at wish
    options.UseSqlite(builder.Configuration.GetConnectionString("Default")));

// add entity services (repositories) and configurations
builder.Services.AddEntityServices(builder.Configuration);

// ...
// build app and configure as in BasicApi
```

> **Mapped entity endpoints only?** An app that serves its entities through `app.MapEntityEndpoints()` and has no
> controller drops `AddControllers()` and `app.MapControllers()`: `ConfigureDefaultJsonOptions()` configures the
> options alone and needs no MVC, and the mapped endpoints carry their own exception filter
> (`entities.patterns` → *Mapped entity endpoints (no controllers)*). `AddControllers()` also registered the
> authorization services, so add `builder.Services.AddAuthorization()` in its place: without it
> `app.UseAuthorization()` throws `InvalidOperationException` at start-up, and a group's `.RequireAuthorization()`
> needs both. Keep both while any controller remains — a
> hand-written one, or the account controllers of `Regira.Security.Authentication.Web`, whose mapped form is
> `MapAccountEndpoints<TUser>()` and `MapUserEndpoints<TUser>("policy")`.

> **⚠️ SQLite ignores foreign keys unless the connection string enables them.** `Microsoft.Data.Sqlite` leaves
> `PRAGMA foreign_keys` **off**, so `DeleteBehavior.Restrict` never fires, cascades don't run, and orphan rows
> are accepted — no error, no 409. Enable it per connection:
> ```json
> "ConnectionStrings": { "Default": "Data Source=app.db;Foreign Keys=True" }
> ```

> **⚠️ Why the one-liner, not `AddJsonOptions`.** All three settings are required once entities have related
> entities or enums: without `ReferenceHandler.IgnoreCycles` a cyclic graph (`Order → Customer → Orders`)
> throws a `JsonException` at request time; without `JsonStringEnumConverter` enums serialize as `0/1/2`
> instead of names. Configuring only `AddControllers().AddJsonOptions(...)` fixes the controller wire format
> but **not** `Http.Json.JsonOptions` — the set `AddOpenApi()` and minimal-API results (`Results.Ok(...)`)
> read — so the generated schema types enums as integers while the API sends names, a mismatch nothing
> reports that reaches the SPA as wrong types. `ConfigureDefaultJsonOptions()` applies all three to both — plus
> a UTC read of request-body `DateTime` properties (a local offset converted, an offset-less value taken as UTC)
> that leaves the schema and the wire format alone; its
> `configure` / `configureHttp` callbacks target the two sets separately (a converter added to only one
> re-creates the mismatch).
>
> **The second reason to call it: the entity exceptions.** It also registers `EntityExceptionFilter`, which
> maps `EntityInputException` → **400** (its `Errors` as a `ValidationProblemDetails`), `EntityForbiddenException` →
> **403**, `EntityNotFoundException` → **404**, `EntityConstraintException` → **409** and `EntityConcurrencyException` →
> **409** ("Concurrency conflict") for *every* MVC action. The entity controller bases carry the same mapping (`[EntityConstraintConflict]`),
> so their actions answer a rule breach with a 400 without it, a hand-written domain action such as
> `POST {id}/approve` included; on any other controller, a `ControllerExtensions` helper (`this.Save(…)`) answers it
> with a 500 and a stack trace unless the filter is registered. `MapEntityExceptions()` registers the filter on its
> own for a host that configures its JSON itself.

> **DbContext wiring is automatic.** `UseEntities<TContext>(e => e.UseDefaults())` contributes the
> primer/normalizer/auto-truncate interceptors, the UTC date convention, the archived query filter and the
> concurrency-token convention to the context's options itself
> (via EF's `IDbContextOptionsConfiguration<TContext>`), regardless of `AddDbContext` ↔ `UseEntities()` call
> order — `AddDbContext<AppDbContext>(options => …)` only needs the provider. The match is by assignability,
> so `UseEntities<AppContextBase>()` (abstract base) also wires derived provider-specific contexts
> (`AddDbContext<SqlServerAppContext>()`). Control the wiring with
> `e.WireDbContext(...)` (`DbContextWiring` flags): `DbContextWiring.None` opts out entirely; without
> `UseDefaults()` pick pieces à la carte, e.g.
> `e.WireDbContext(DbContextWiring.PrimerInterceptors | DbContextWiring.UtcDateTimeConvention)`.
> ⚠️ It reaches contexts EF builds from the service collection. A `DbContext` you construct yourself
> (`new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()…Options)`) gets none of it — add what that
> context needs to its own options builder (`.AddArchivedQueryFilter()`, `.AddConcurrencyTokenConvention()`,
> `.AddUtcDateTimeConvention()`, …).

> **ValidateOnBuild:** turn it on — a `.For<>()` with a wrong generic argument, or one never added at all, then throws when the host builds instead of on some later request.
>
> ```csharp
> builder.Host.UseDefaultServiceProvider(o =>
> {
>     o.ValidateOnBuild = true;
>     o.ValidateScopes = true;
> });
> ```
>
> ⚠️ It only sees **constructor-injected** dependencies. `EntityControllerBase<>` resolves its `IEntityService<>` from `HttpContext.RequestServices`, so a controller ↔ `.For<>()` arity mismatch is invisible to it — that one is caught by Regira's own startup validation (§Startup validation in [`entities.instructions.md`](./entities.instructions.md)) and by the error message in `ControllerExtensions.GetRequiredEntityService`.

> **OpenAPI/UI note:** If the shared project guide is not available locally yet, keep the API surface aligned with the Regira baseline here as well: use `app.MapOpenApi()` plus `app.MapScalarApiReference()`, in Development only, and do not add `Swashbuckle.AspNetCore` or `UseSwaggerUI()`.

> **SQLite starter note:** For the default SQLite starter/test setup, do not scaffold an initial EF migration. After `app = builder.Build()`, create a scope and call `Database.EnsureCreated()` instead:

<!-- no-compile -->
```csharp
using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    dbContext.Database.EnsureCreated();
    // seed here, in the same scope — see entities.instructions §Seeding via IEntityService
}
```

> ⚠️ **This block, and any seeding, must sit between `builder.Build()` and `app.Run()`.** `app.Run()` blocks
> until shutdown, so anything written after it never executes and the app simply starts up empty — no
> exception, no log line.
>
> Startup validation is a hosted service that runs at `app.Run()`, after this block: a first run seeds before a
> registration error stops the host, so after fixing one, reseed (delete the database or reset it).

> **⚠️ Reset the database after any model change — `EnsureCreated()` does not migrate.** It creates the
> schema only when the database is absent, so any model change after the first run stays invisible — a new
> table/column simply won't exist — until the database is dropped and re-created (and re-seeded). Treat the
> SQLite database as disposable; adopt explicit migrations only once the schema stabilizes. A switch in the
> startup block beats deleting the file by hand, which a running host or an open viewer may still hold:
>
> <!-- no-compile -->
> ```csharp
> if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("ResetDatabase"))
> {
>     dbContext.Database.EnsureDeleted();          // dotnet run -- --ResetDatabase=true
>     // with file-system storage, also delete the uploads folder the attachments' BinaryFileService writes to
>     if (Directory.Exists(uploadsFolder))
>         Directory.Delete(uploadsFolder, recursive: true);
> }
> dbContext.Database.EnsureCreated();
> ```
>
> Dropping the database leaves the stored files behind, named by no row (`entities.instructions` → *Attachments*,
> step 6).
>
> **SQL Server, PostgreSQL.** `EnsureCreated()` with this switch suits a disposable development database. For a
> database you keep, use migrations: `dotnet ef migrations add Initial` (the `dotnet-ef` tool, with
> `Microsoft.EntityFrameworkCore.Design` in the project), then `await dbContext.Database.MigrateAsync();` in this block
> in place of `EnsureCreated()`. Never call both: `EnsureCreated()` writes no migrations history, so a later `Migrate()`
> fails on the tables it finds.
>
> **Stop the running app before rebuilding.** The host holds its own DLL, so `dotnet build` fails with
> `MSB3027`/`MSB3021` — not an `error CS…`, which is what a build log is usually searched for — and the next
> start runs the previous binary. A seeder or model fix that "has no effect" is this, until proven otherwise.

> **Don't judge seeding by the `.db` file size — query through the app.** SQLite's default is rollback journaling, so committed rows land directly in the `.db` (only a transient `<db>.db-journal` appears mid-transaction). Under WAL (`<db>.db-wal` present — treat it as expected, not as something you must have configured), freshly-committed rows instead sit in the WAL file until a checkpoint, so the `.db` can look empty (a few KB) while the data is really there.

> **Quiet SQL logging:** EF Core logs every command at `Information`. Set `Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command` to `Warning` in `appsettings.json`. Code-configured Serilog ignores that section unless you call `ReadFrom.Configuration(...)`; otherwise add `.MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)`.

### API route prefix

Keep controller routes resource-relative and **spell the resource** — `[Route("products")]` — then apply a shared `api` base **once** at the host/app level so it stays configurable. Avoid the `[controller]` token: it expands to the class-name stem, so a `SupplierController` serves `/Supplier` instead of the `/suppliers` the SPA calls. Either host under that base path (IIS virtual directory / reverse proxy, or `app.UsePathBase("/api")`, which leaves every route answering without the base as well), or register a global route prefix with `UseCentralRoutePrefix`. It comes from `Regira.Web`, which `Regira.Entities.Web` already brings transitively, so it needs no other reference — and no convention class of your own. It configures `MvcOptions`, so call it where those are built:

```csharp
using Microsoft.AspNetCore.Mvc;
using Regira.Web.Routing;

// Program.cs — every controller is served under /api/...; the prefix can come from configuration
builder.Services.AddControllers(o => o.UseCentralRoutePrefix(new RouteAttribute("api")));
```

How it combines with each route, and the absolute template (`/x` or `~/x`) that skips it: `web.instructions` →
*Central Route Prefix*.

Spell a multi-word resource in **kebab-case plural**: `InterventionType` → `[Route("intervention-types")]`, `FacetGroup` → `[Route("facet-groups")]`. The SPA's `IConfig.api` must match it character-for-character, so a flattened `interventiontypes` or a camelCase `interventionTypes` costs a 404 on every call to that entity.

**Mapped entity endpoints** (`app.MapEntityEndpoints()`, no controllers) are not reached by an MVC convention, so `UseCentralRoutePrefix` leaves them at the root. Give them the base where they are mapped — `app.MapEntityEndpoints(o => o.Prefix = "api")` — and keep it equal to the controllers' prefix when the app has both; `app.UsePathBase("/api")` covers both alike, though both keep answering without the base too. Their routes are already the kebab-case plurals above (`entities.patterns` → *Mapped entity endpoints (no controllers)*).

> **Building the paired SPA?** This prefix is one of four settings that must line up — SPA axios base,
> entity `IConfig.api`, the Vite dev proxy, and this route prefix. The front-end guide resolves them as one
> contract: `regira_modules.vue.entities` → `entities.setup` → *The URL contract — four owners, one request*.

### Local development vs production (HTTPS + a dev SPA)

`app.UseHttpsRedirection()` 307-redirects every HTTP request to HTTPS. That is correct in production, but it
breaks a browser SPA dev server (Vite, etc.) that proxies API calls over plain HTTP — the preflight/redirect
chain fails and requests never reach the API. Two safe options:

- **Proxy to the HTTPS origin** from the SPA dev server and disable cert verification in dev. In `vite.config.ts`:
  ```ts
  server: { proxy: { '/api': { target: 'https://localhost:7xxx', changeOrigin: true, secure: false, xfwd: true } } }
  ```
  Absolute URLs the API builds (an attachment's `uri`) take the scheme and host it received — the target's,
  behind a proxy — so downloads leave the SPA's origin. `xfwd: true` forwards the SPA's; honour it in
  Development, **after** `app.UseHttpsRedirection()` (placed first, the forwarded `http` scheme triggers the
  redirect):
  <!-- no-compile -->
  ```csharp
  using Microsoft.AspNetCore.HttpOverrides;

  if (app.Environment.IsDevelopment())
      app.UseForwardedHeaders(new() { ForwardedHeaders = ForwardedHeaders.XForwardedHost | ForwardedHeaders.XForwardedProto });
  ```
- **Or skip the redirect in Development** so the SPA can talk to the API over HTTP:
  <!-- no-compile -->
  ```csharp
  if (!app.Environment.IsDevelopment())
  {
      app.UseHttpsRedirection();
  }
  ```

**CORS for a dev SPA on a different origin.** When the SPA is served from its own dev origin (e.g.
`http://localhost:5173`) rather than proxied, the browser needs CORS. This is a general web concern the
consumer owns — the front-end guide wires it as part of the dev SPA setup (`regira_modules.vue.entities` →
`entities.setup`). Two constraints an agent must not get wrong when writing the policy: use
`SetIsOriginAllowed(...)` (e.g. accepting any loopback origin in dev), **not** `AllowAnyOrigin()` — the latter
throws at runtime when combined with `AllowCredentials()`; and place `app.UseCors(...)` **before**
`UseAuthorization()`/`MapControllers()`.

---

## P4: Create the DI Extension Method

Create `Extensions/ServiceCollectionExtensions.cs`. The complete wiring pattern is below; for a real
`Add{Entities}()` body see [`entities.examples.md`](./entities.examples.md) — **Order + OrderLine entities**
(`OrderServiceConfiguration.cs`).

- *(optional)* Call `services.UseRegira(configuration)` **before** `UseEntities()` to register license keys; nothing is limited without one. See [§License requirement](./entities.instructions.md#license-requirement).
- Call `options.UseDefaults()` to register primers, global query filters, and normalizer services
- Call `options.UseMapsterMapping()` (default) or `options.UseAutoMapper()` for DTO mapping, or `options.UseManualMapping()` for maps the app writes itself (no mapping package; [`entities.instructions.md`](./entities.instructions.md) §Step 10)
- *(web apps with attachments)* Call `options.UseAttachmentUris()` (namespace `Regira.Entities.Web.Attachments.DependencyInjection`, package `Regira.Entities.Web`) and register `AddHttpContextAccessor()` so attachment DTOs get a resolved `Uri`. `Regira.Entities.DependencyInjection` does not reference ASP.NET Core, so this resolution is opt-in; without it the `Uri` is `null` (not an error). The `Uri` links to the owner's mapped download when `MapEntityEndpoints()` serves it, else to the `GetFile` action on the attachment entity's controller, so keep one of the two in place — a custom/replacement download route is not auto-discovered (the `Uri` stays `null`; use the download endpoint directly).
- *(optional)* Set `options.DefaultPageSize` / `options.MaxPageSize` to cap what List/Search controller endpoints return by default — see [Paging defaults](./entities.instructions.md#paging-defaults)
- Create one `Add{EntityNameInPlural}()` extension method per entity — take `this IEntityServiceCollection<TContext>` as the parameter and **return `EntityServiceCollection<TContext>`** (the concrete type every `For<>()` returns). This keeps chains composable and assignable to `IServiceCollection` without extra unwrapping.

**Complete wiring pattern — callback vs. return value:**

<!-- no-compile -->
```csharp
// Program.cs — optional: register the license keys once, before any module setup
using Regira.Licensing.DependencyInjection; // UseRegira

services.UseRegira(configuration);

// Extensions/ServiceCollectionExtensions.cs
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.Mapping.Mapster;

public static IServiceCollection AddEntityServices(this IServiceCollection services, IConfiguration configuration)
    => services
        .UseEntities<AppDbContext>(options =>
        {
            // ↑ options is EntityServiceCollectionOptions — global settings only
            // a paid license is resolved from the UseRegira() registration — no license key here
            options.UseDefaults();
            options.UseMapsterMapping();
        })
        // ↑ UseEntities returns EntityServiceCollection<AppDbContext>
        // Chain per-entity registrations
        .AddProducts()
        .AddCategories();
```

> **First-build usings quick-reference** — the most commonly missed extension-method namespaces:
>
> | `using` | Enables |
> |---|---|
> | `Regira.Licensing.DependencyInjection` | `services.UseRegira(configuration)` in `Program.cs` (comes transitively via `Regira.Entities.DependencyInjection`) |
> | `Regira.Entities.Mapping.Mapster` | `options.UseMapsterMapping()` |
> | `Regira.Entities.DependencyInjection.ServiceCollections.Models` | `DbContextWiring` flags for `e.WireDbContext(...)` *(à-la-carte wiring without `UseDefaults()`)* |
> | `Regira.DAL.EFcore.Services` | `options.AddAutoTruncateInterceptors()` in `AddDbContext` *(standalone EF — auto-wired by `UseDefaults()`)* |
> | `Microsoft.EntityFrameworkCore` | `.Include(...)` / `.ThenInclude(...)` inside an `e.Includes((q, _) => ...)` registration — plain EF Core, needed in the service-config file |
> | `Regira.Entities.DependencyInjection.Extensions` | `.GetServices()` on a `UseEntities` or `For<>()` chain. Without it the call binds to `ServiceProviderServiceExtensions.GetServices<T>`, and CS0411 names that method |
> | `Regira.Entities.Extensions` | `SetSortOrder()` in `e.Related(x => x.Lines, item => item.Lines?.SetSortOrder())`. Without it the lambda binds to the `configure` overload, and CS1061 names the collection (`Lines`), not `SetSortOrder` |
>
> These are all extension methods — the compiler error "does not contain a definition for X" means the `using` is missing, not that the method doesn't exist.

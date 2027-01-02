# Regira Entities AI Agent Instructions

> A generic, extensible framework for managing data entities in .NET with standardized CRUD operations, filtering, sorting, and includes.

## Projects

| Project | Package | Purpose |
|---|---|---|
| `Common.Entities` | `Regira.Entities` | Shared abstractions and interfaces |
| `Entities.EFcore` | `Regira.Entities.EFcore` | EF Core `EntityRepository` |
| `Entities.Web` | `Regira.Entities.Web` | ASP.NET Core Endpoints |
| `Entities.DependencyInjection` | `Regira.Entities.DependencyInjection` | `UseEntities()` / `.For<>()` DI builder |
| `Entities.Mapping.Mapster` | `Regira.Entities.Mapping.Mapster` | Mapster integration |
| *`Entities.Mapping.AutoMapper`* | *`Regira.Entities.Mapping.AutoMapper`* | *AutoMapper integration, for an app that already uses AutoMapper* |
| `Entities.Validation.FluentValidation` | `Regira.Entities.Validation.FluentValidation` | FluentValidation rules in the write pipeline (§Step 8 → Validators) |
| `Entities.Mediator` | `Regira.Entities.Mediator` | The requests the endpoints send through `IEntitySender`, for any other caller too (brought by `Regira.Entities.Web`) |

Always prefer clear, conventional patterns over clever solutions. Default to the more feature-rich options when in doubt. Use the latest .NET version (net10) unless instructed otherwise.

---

## License requirement

`Regira.Entities.DependencyInjection` reads an optional license key at startup (product code `regira.entities`) and
**limits nothing**: no number of registrations and no key state stops the application. Development, tests and CI need
no key and no `UseRegira()` call. Who needs a key in Production, under the free Community terms or a Commercial plan, is
on [regira.com/licensing](https://regira.com/licensing). To register keys, call `UseRegira()` **once**, before
`UseEntities()`:

<!-- no-compile -->
```csharp
// Program.cs — before UseEntities
using Regira.Licensing.DependencyInjection; // UseRegira

services.UseRegira(configuration); // optional: the keys under Regira:LicenseKeys

services.UseEntities<AppDbContext>(options =>
{
    // no license key here — resolved from the registered License
    options.UseDefaults();
});
```

Store keys under `Regira:LicenseKeys` in configuration: user-secrets in development, the environment or a key vault in production. A single key can cover multiple products; add more keys to the array to combine them. A key with an expiry date covers every release built on or before that date, whatever its major version; a key without one (a lifetime key) covers its own major version. When several keys cover `regira.entities`, one that covers the running release wins, then a Commercial key, then a Community key, then the latest expiry. A key that cannot be read is logged as an error and ignored, never thrown. A trial key grants no license and covers no release: Production warns as it does without a key. Obtain a key at [https://regira.com/licensing](https://regira.com/licensing).

```json
{ "Regira": { "LicenseKeys": [ "<your-license-key>" ] } }
```

```bash
dotnet user-secrets set "Regira:LicenseKeys:0" "<key>"   # Regira__LicenseKeys__0 in the environment
```

A key that does not load — a misspelled section, a single string under `LicenseKeys`, which must be an array, user secrets that were not loaded (an assembly built before `dotnet user-secrets init`, started with `--no-build`) — counts as no key.

`UseRegira` reports each registered key in one line, on the console when it runs and through `ILogger` (category `Regira.Licensing`, `Information`) when the host starts, so a file sink holds it too: `[Regira] License — Customer: … | Products: … | Version: 6 | Issued: … | Expires: … | Limits: …`. `Version` is the major version in the key, which binds only a lifetime key: `any` for a key without a version, `unreadable` for a version that cannot be read. When the host starts, `UseEntities` logs the registrations as `Information` (category `Regira.Entities`), `Regira.Entities: 3 simple / 1 complex registered (simple: …; complex: …)`, and the license state (category `Regira.Licensing`), such as `Regira.Entities: paid license. The license key is valid until 2027-12-31.` Only Production warns: when no key covers the running release, once at startup and every 24 hours after; every other environment logs that as `Information`. `services.AddHealthChecks().AddRegiraLicense()` (namespace `Regira.Entities.DependencyInjection.Extensions`) reports the same state as a check named `regira-license` (pass a name to change it), never Unhealthy: in Production it is Degraded when no key covers the running release, and every other environment reports it Healthy. Its description is the license line, and its data holds `state` (`Missing`, `Expired`, `Valid`, …), plus `tier` and `expiresAt` when the key has them. ASP.NET Core's default writer prints only the overall status: give `MapHealthChecks` a `ResponseWriter` to show them, on an endpoint kept off public access (`.RequireAuthorization()`, or a second endpoint beside an anonymous one that shows the status alone).

---

## Quick Agent Playbook

**Create project:** → [`entities.setup.md`](./entities.setup.md)

**Add entity:** → §Step 0, then §Entity Implementation Workflow

**Modify entity:** update the entity + `DbSet`/relationships, then propagate to whatever the change touches — DTOs/mapping, `SearchObject`/enums/query builders (filters & sorting), processors/preppers/normalizers (behavior).

**Reading guide:** read §Step 0 and §Entity Implementation Workflow before the first entity, then §Steps 1–5 / §Steps 6–10 / §Steps 11–15 as the happy path sends you into them. Everything from §Custom Entity Services on is a lookup table — fetch a section when you have the symptom, not up front. The one exception is §Security & Authorization: **if any row belongs to a user or tenant, read it before you design entities** — row scoping constrains DTOs, preppers and query builders, and retrofitting it is expensive. Exact signatures: `get_type` / [`entities.signatures.md`](./entities.signatures.md), never guessed.

**Something looks wrong at runtime** — a short page, an empty search, a value that reset: → §Troubleshooting first. It is grouped by symptom, and each row names the section that owns the rule. Most of those failures build clean and answer 200.

---

## References

**Namespaces:** [`entities.namespaces.md`](./entities.namespaces.md) — never guess, invent, or assume a namespace.

**Signatures:** [`entities.signatures.md`](./entities.signatures.md) — never guess method names, parameter types, or return types; always verify here.

---

## Core Understanding

**The moving parts:** POCO entity (`IEntity<TKey>`) → `IEntityService` (default `EntityRepository`, DbContext-backed) → `EntityControllerBase`, with a read `TDto` / write `TInputDto` pair and seven pipeline extension points: **QueryBuilders, Processors, Preppers, Validators, Primers, Reactors, AfterMappers**.

### Generic Type System

| Type | Required | Purpose | Default (when omitted) | Example |
|---|---|---|---|---|
| TEntity | ✓ | The entity class | - | `Product` |
| TKey | ○ | Primary key type | `int` | `Guid`, `int` |
| TSearchObject | ○ | Advanced filtering | `SearchObject` | `ProductSearchObject` |
| TSortBy | ○ | Sorting enum | `EntitySortBy` | `ProductSortBy` |
| TInclude | ○ | Navigation properties enum | `EntityIncludes` | `ProductIncludes` |
| TDto | ○ | Read/display model (details & lists) | `TEntity` | `ProductDto` |
| TInputDto | ○ | Create/update model | `TEntity` | `ProductInputDto` |

> **`EntitySortBy`/`EntityIncludes` are the default *types*, not request-driven behavior on simple entities.** A **simple** registration applies one **fixed** `SortBy(q => q.OrderBy(...))` order and ignores the request's `?sortBy=`; `?includes=` is likewise not bound on simple List/Search. A gated `Includes(...)` navigation therefore loads only on `Details` (which passes `EntityIncludes.All`) — on List/Search it stays off unless you eager-load it *unconditionally*. To let a client pick the sort key or opt into individual navigations per request, promote to the **complex** `For<…, TSortBy, TIncludes>()` path (`SortBy((q, key) => key switch { … })` + typed `[Flags]` includes) — only complex bases bind `?sortBy=`/`?includes=`.

### Processing Pipelines

**Read Pipeline:**
```
DbSet → QueryBuilders (Filters → Sorting → Paging → Includes) → Processors → Mapping → AfterMappers*
```
*AfterMappers run only in API controllers

**Write Pipeline:**
```
Input → Mapping* → AfterInput* → Preppers → Validators → SaveChanges → Interceptors (Primers → Normalizers → Auto-truncate) → Submit → Commit → Reactors
```
*Only executed in API controllers

**`SaveChanges()` is explicit.** Base controllers call it for you; direct `IEntityService` callers (seeding, jobs, custom services) must `await service.SaveChanges()` themselves.

---

## Decision-Making Guidelines

**Inline vs separate class.** Inline for simple (<10 lines), entity-specific, non-reusable logic. Separate class when it needs DI (DbContext/services), is reused across entities, or warrants isolated testing.

**Extend, don't add endpoints.** Reach for a `SearchObject` property before a custom controller action; add actions only when the base methods genuinely can't express the operation.

**Default `EntityRepository` vs a wrapping service.** Stay on the default while the custom logic fits a QueryBuilder / Processor / Prepper / Validator / Primer / Reactor. Wrap (`EntityWrappingServiceBase`) when the behavior sits *around* the call rather than inside the pipeline — caching, auditing, combining data sources. Refusing a write is a validator's job, cross-entity rules included (§Step 8 → Validators).

---

## Project Creation Workflow

*(One-time project bootstrap. Distinct from the per-entity `Step N` scheme below.)*

Full procedure — packages, `Program.cs`, DbContext, DI extension method: [`entities.setup.md`](./entities.setup.md). Defaults unless instructed otherwise: **net10**, **SQLite** + `Database.EnsureCreated()` (no initial migration), **Mapster**, per-entity folders in a single project (when and how to split it by layer: [§Project Structure](./entities.setup.md#project-structure)), default `EntityRepository`.

The two rules that are easy to get wrong and that `entities.setup.md` assumes you already know:

> **`IEntityServiceCollection<T>` vs `EntityServiceCollection<T>`:** `UseEntities<TContext>()` returns the concrete `EntityServiceCollection<TContext>`, which implements `IEntityServiceCollection<TContext>`. Write your extension methods with the **interface as the `this` parameter** (`this IEntityServiceCollection<TContext> services`) but declare the **return type as the concrete `EntityServiceCollection<TContext>`** — every `For<>()` overload already returns the concrete type, and only the concrete type implements `IServiceCollection`. This means chains can be assigned to or returned as `IServiceCollection` without any extra unwrapping call.

> **`EntityServiceCollection<TContext>` implements `IServiceCollection`** — it inherits from `ServiceCollectionWrapper : IServiceCollection`, so returning it from a method typed `IServiceCollection` compiles directly. To unwrap to `IServiceCollection` explicitly, e.g. when the chain is broken across multiple statements, read `.Services`, or call `.GetServices<TContext>()` with `using Regira.Entities.DependencyInjection.Extensions;` — without that using, C# binds `ServiceProviderServiceExtensions.GetServices<T>` instead and reports CS0411.

---

## Step 0 — Classify every entity before scaffolding

> The canonical classification spot — the card points here. Three decisions per entity. Do this for the **whole
> domain** before scaffolding anything.
>
> | Decision | Pick | Consequence |
> |---|---|---|
> | **Addressable or owned?** | independently addressable **entity**, or **owned child** (order lines, join / share / member rows) | Owned child → `e.Related()` on the parent, **no `.For<>()`, no controller**; the SPA edits it inside the parent form. Give it its own `.For<>()` + controller only when clients must address its rows outside the parent. Deciding late is the most expensive rework (§Relationship Patterns — Decision Table). A child with files of its own is an entity: `HasAttachments` chains on a `For<>()` builder only. Several entities that share their fields and differ only in who they are to you (`Customer`, `Supplier`, `Employee`) are usually one role-discriminated party: blueprint **Stakeholders** ([`entities.blueprints.md`](./entities.blueprints.md)). |
> | **Simple or complex?** | **simple** = `For<>()` without `TSortBy`/`TIncludes`; **complex** = `For<…, TSortBy, TIncludes>()` | Sets the `.For<>()` overload, the `EntityControllerBase<>` generics (Step 13), and which endpoints exist. Complex is required for typed sorting/includes and the batch `POST /list` & `POST /search`; `GET /search` (with `count`) exists for simple too. An attachment owner's `HasAttachments` join entity is classified **simple**. |
> | **⚠️ Who writes it?** | one writer per save path | A parent's `Related()` sync and the child's own `IEntityService<T>` coexist **only while the parent's input DTO leaves that collection `null`** (the sync then no-ops). Send it and the parent wins — `[]` deletes every row, and fields missing from the child input DTO reset to default: silent data loss. Startup validation warns for top-level `Related()` pairings only (a nested one isn't detected). Need an owned child's own endpoint (a per-row toggle)? Supported — keep the collection off the parent's input DTO and give each field a narrow route. |
>
> **Collection-level exception:** a field meaningful only relative to its siblings (`SortOrder`) *must* travel
> on the parent DTO, so the collection can't be omitted — guard per-row fields with a `Prepare` hook instead
> ([`entities.patterns.md`](./entities.patterns.md) → *Owned children that are both sortable and individually togglable*).
>
> **Example.** Write the classification as a comment block atop your `Add{Entities}()` extension:
>
> | Entity | Classification |
> |---|---|
> | `Category` | simple |
> | `Product` | simple |
> | `Order` | complex (typed `TSortBy`/`TIncludes`) |
> | `OrderLine` | owned child via `e.Related()` — no `.For<>()` |
> | `Attachment` | shared base via `WithAttachments` — no `.For<>()` of its own |
> | `ProductAttachment` | simple (`HasAttachments` join) |
>
> **→ 3 simple / 1 complex.** Confirm it at runtime: the app logs
> `Regira.Entities: 3 simple / 1 complex registered (simple: …; complex: …)` at `Information` on every start.

---

## Entity Implementation Workflow

> Every **→ See** pointer in the steps below is one call away: `get_example(id: "Regira.Entities", pattern: "<topic>")` returns just that section.

> Resolve every namespace from [`entities.namespaces.md`](./entities.namespaces.md) **before** writing the first entity — guessing one is the most common early misstep.

**Order of work:** §Step 0 (classify) → the happy path below → only the optional steps a row in the table sends you to → §Steps 11–15 (wiring + runtime verification, never skipped). The step detail lives in three sections you can fetch on their own: §Steps 1–5, §Steps 6–10, §Steps 11–15.

### Minimal entity (happy path)

Steps 1–15 below are the **full menu** (optional steps included) — treat them as a reference index; this list is the fast path through it.
Most entities are *simple* and need only the steps below — **skip everything else** unless a row in the optional-steps table applies. This yields full CRUD + List + paging:

1. **Entity** — POCO implementing `IEntityWithSerial` (int key) or `IEntity<TKey>` (Step 1). A client searching it by
   keyword (`?q=` — the scaffolded SPA puts a keyword box on every overview) also needs `IHasNormalizedContent`, with
   `[MaxLength(1024), Normalized(SourceProperties = [nameof(Title)])]` on its `NormalizedContent`; without it startup
   warns that `?q=` is ignored for the entity (§Normalizing).
2. **DTOs** — `XDto` (read) and `XInputDto` (write) (Step 5).
3. **Register** — `services.For<X>(e => { });` in a per-entity DI extension method (Steps 12 & 14).
4. **Controller** — `public class XController : EntityControllerBase<X, XDto, XInputDto>;` (Step 13). The bases carry
   `[ApiController]`, which a subclass inherits: add only its `[Route]` (repeating the attribute is harmless).
5. **DbContext** — add `public DbSet<X> Xs => Set<X>();` plus any relationship config (Step 11).
6. **Wire it up** — call your extension method inside `UseEntities<TContext>(…)` (Step 14).
7. **Verify at runtime** — run the app and walk the runtime checklist (Step 15); a green build proves almost nothing here.

A complete copy-paste slice (every file, in order) is in [`entities.examples.md`](./entities.examples.md) —
**Supplier** (simple) / **Order + OrderLine** (complex). Keep register/controller/inject aligned as you go
(N / N+2 / N) — copy a tier from the alignment card in Step 13.

Need custom filters? Add a `SearchObject` (Step 2) and switch to the still-simple
`services.For<X, int, XSearchObject>()` with controller `EntityControllerBase<X, int, XSearchObject, XDto, XInputDto>`.
Add `SortBy`/`Includes` enums, query builders, processors, preppers, validators, primers, reactors, normalizers, or after-mappers **only** when an optional step below calls for them — and note that typed sorting/includes make the entity *complex* (Step 0).

> **⚠️ For a pager, use `/search`, not List.** `GET` (List) → `ListResult` (items only, no count); `GET /search`
> → `SearchResult` with `count`. Both endpoints exist on simple **and** complex, so a simple entity can page too.
> Complexity buys typed sorting/includes and the batch `POST /list` & `POST /search` — not the count.

The table below lists the optional steps; the required steps (1–6, 11–15) follow.

| Step | Default | Add it when |
|---|---|---|
| 7. Processors | Skip by default | You need to fill `[NotMapped]` members after fetching from the database |
| 8. Preppers & Validators | Skip by default | A **prepper**: you must compute totals/codes/FKs or manage child collections before the entity reaches EF Core. A **validator**: a write must be refused with a field-level 400 — a referenced row that must exist (a 400 instead of the database's 409), a status transition, a rule on delete |
| 9. Primers & Reactors | Skip by default | A **primer**: you need EF Core interceptor behavior during `SaveChanges()` or transaction-aware stamping across modified entities. A **reactor**: a side effect must follow a committed change — mail, a background job, a follow-up workflow when a status changes |
| 10. Mapping & AfterMappers | Skip extra mapping config by default | DTO enrichment needs an after-mapper (`UseMapping<…>().After(...)`; the entity's own DTO only — a value also shown where the DTO is nested is a `[NotMapped]` getter, Step 10), or a nested/child type whose shape differs from its entity needs a mapping rule (`UseMapsterMapping(config => …)`, Step 10), or the app writes every map itself (`UseManualMapping()`, Step 10) |

**Mnemonic:** Preppers run synchronously inside `Add()` / `Modify()` / `Save()`, *before* the change tracker — so computed values (totals, codes, FKs) are set the moment `await service.Add(item)` returns. Validators run right after the last prepper (and inside `Remove`), and refuse the write before the entity itself is tracked (its incoming `Related()` rows already are; a refusal takes them back). Primers run later, in the `SaveChanges` interceptor, and can inspect every entity in the transaction. Reactors run last, once the transaction is committed.

---

## Steps 1–5 — Model the entity: interfaces, SearchObject, enums, DTOs

*The shape of the data and what the client may send. Classify first (§Step 0) — Steps 3–4 are what make an entity **complex**.*

### Step 1: Create Entity Model

- Use `SetDecimalPrecisionConvention` in DbContext instead of setting precision per property
- `DateTime` values round-trip as UTC automatically (JSON `Z` suffix): the UTC date convention is auto-wired by `UseEntities(e => e.UseDefaults())`. Standalone EF without the entities stack: `.AddUtcDateTimeConvention()` in `AddDbContext` or `SetUtcDateTimeConvention` in `ConfigureConventions`
- A calendar date or a wall-clock time with no instant behind it (a booking day, an opening hour, a birthday) is a `DateOnly`/`TimeOnly`, not a `DateTime` at midnight: the UTC policy touches `DateTime` only, so there is no zone shift to undo, and both round-trip through EF (SQLite stores text; comparisons, `AddDays` and `.Month` translate), Mapster and query-string binding (`?day=2026-09-21`). ⚠️ System.Text.Json reads a `DateOnly` **only** as `"yyyy-MM-dd"` — a client that sends a serialized JS `Date` (`"2026-09-21T00:00:00.000Z"`) gets a 400. `TimeOnly` is written `"09:30:00"` and read with or without seconds
- Nullable: follow interfaces when type is nullable, nullable properties can be combined with [Required] annotation
- Declare a collection navigation to related rows (a `Related()` child, `Attachments`) **nullable and uninitialized**:
  `ICollection<OrderLine>? Lines { get; set; }`, never `= []` or `= new List<…>()` as EF Core's samples write it. A
  save reads the mapped entity's collection as the rows to keep (`null` = untouched, `[]` = **delete all**), and an
  initializer leaves `[]` wherever nothing overwrites it. A PATCH's merge base is read with no includes flag, so with
  an initializer a status-only PATCH deletes the rows of a collection it does not load, and an owner's attachment
  files with them (Step 13 → *PATCH vs PUT*). Step 5 sets the same rule for the input DTO

**Interface selection checklist:**

The interface adds behaviour, never the property — declare each member yourself, with the exact type below.

| Interface | Add when… | You declare |
|---|---|---|
| `IEntityWithSerial` | int primary key (auto-increment). Shortcut for `IEntity<int>` | `int Id` |
| `IEntity<TKey>` | Non-int primary key (e.g. `Guid`) | `TKey Id` |
| `IHasTimestamps` | Track Created + LastModified (stored as UTC by default) | `DateTime Created`, `DateTime? LastModified` |
| `IHasConcurrencyToken` | Optimistic concurrency — a PUT/PATCH built on a stale read answers 409 instead of overwriting. **Opt-in:** leave it out unless the user asks for it or the app is an advanced one (several users editing the same rows, authorization or approval rules); carry `ConcurrencyToken` on both DTOs, no initializer ([`entities.patterns.md`](./entities.patterns.md) → Optimistic concurrency) | `Guid ConcurrencyToken` — ⚠️ a `Guid`, not an ETag `string` or a `[Timestamp]` `byte[]` |
| `IArchivable` | Soft-delete — ⚠️ `DELETE /{id}` then flags the row instead of erasing it; the flagged rows are hidden by the archived query filter, auto-wired by `UseDefaults()` (Step 11); full round-trip in [`entities.patterns.md`](./entities.patterns.md) → Soft Delete | `bool IsArchived` — keep it on `TInputDto` too, or restoring is impossible |
| `IHasTitle` | Entity has a short display name | `string? Title { get; set; }` (the interface is getter-only) |
| `IHasDescription` | Entity has a long text field | `string? Description` |
| `IHasCode` | Entity has a short unique code | `string? Code { get; set; }` — settable, so keep it `string?` (`[Required]` for a required code): a non-nullable `string Code = null!`, fine for the getter-only `IHasTitle`, fails CS8767 here |
| `ISortable` | Used as a sortable child collection | `int SortOrder` |
| `IHasNormalizedContent` | Entity uses normalized text for search | `string? NormalizedContent` + a `[Normalized]` source |
| `IHasAttachments` | Entity can have file attachments | `[NotMapped] bool? HasAttachment`, `ICollection<TEntityAttachment>? Attachments` |
| `IHasStartEndDate` | A validity period you filter with `query.FilterIsActiveOn(date)` | `DateTime? StartDate`, `DateTime? EndDate` — both nullable |

The rest (`IHasSlug`, `IHasUri`, `IHasUserId`, `IHasDefault`, `IHasObjectId<TKey>`, the single-sided
`IHasCreated`/`IHasLastModified`/`IHasStartDate`/`IHasEndDate`) are in §Quick Reference: Built-in Entity
Interfaces, with the services each turns on.

> **`IHasNormalizedContent` is all-or-nothing.** The global `Q` filter AND-s a `NormalizedContent` match for every entity that implements it, so declaring it but leaving `NormalizedContent` unpopulated (no `[Normalized]`/normalizer) makes `Q` match nothing and searches return empty. Populate it, or don't implement the interface. The attribute belongs on the **property** — `[MaxLength(1024), Normalized(SourceProperties = [nameof(Title), nameof(Description)])] public string? NormalizedContent { get; set; }` — see §Normalizing for why the class-level form silently normalizes nothing.

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Category entity

### Step 2: Create SearchObject

- Inherit from `SearchObject` and add filter properties as needed.
- Prefer using `ICollection<TKey>` for FK filters to allow multiple values.
- A `DateTime?` filter compares as UTC in an EF query, as a request body does: a `Z` or an offset is converted, and
  a value without one is taken as UTC. Before using it in memory, call `.AsUtc()` (`Regira.Utilities`) —
  §UseDefaults() — What It Registers, *UTC date handling*.

```csharp
// Base record (SearchObject is shortcut for SearchObject<int>)
public record SearchObject<TKey> : ISearchObject<TKey>
{
    public TKey? Id { get; set; }
    public ICollection<TKey>? Ids { get; set; }
    public ICollection<TKey>? Exclude { get; set; }
    public string? Q { get; set; }
    public DateTime? MinCreated { get; set; }
    public DateTime? MaxCreated { get; set; }
    public DateTime? MinLastModified { get; set; }
    public DateTime? MaxLastModified { get; set; }
    public ArchivedFilter? Archived { get; set; }   // Excluded (default) | Included | Only
}
```

> **Add only *new* filter properties** — the members above are already on the base. Re-declaring one (e.g. `Archived`, `Q`) shadows it, which silently breaks the built-in global filters: they read the value through `ISearchObject<TKey>` (the empty base slot) while model binding fills the shadowed one.

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Category entity

### Step 3: Create SortBy Enum

- `SortBy` is a plain (non-`[Flags]`) enum
- A request may carry several sort values (`List(...)` accepts `IList<TSortBy>`, applied left to right). The framework calls your `SortBy(...)` builder lambda once per value, each time passing the query already ordered by the previous values — so the lambda receives a single `TSortBy?` and continues the order. See the Product example.
- A request takes at most **16** sort values unless the app sets another limit. Each one adds an `OrderBy`/`ThenBy` call, and a long chain overflows the stack that translates the query, which ends the process. Over the limit the list and search endpoints, the controller bases, the mediator's list and search requests and the query builder throw `EntityInputException` (error key `sortBy`, the limit as `max`), so a list or search answers 400 and a direct caller of the entity service or the mediator gets the exception; the query builder refuses before it calls your lambda. Set another limit for the app with `UseEntities<AppDbContext>(o => o.MaxSortValues = 6)`; `0` takes no sort value from a request while the default order still applies, and a value below 0 throws `ArgumentOutOfRangeException`. Each `UseEntities` call changes only the settings it sets, so a sort limit set in one call and a `DefaultArchivedFilter` set in another both hold. The default is sized for a default thread stack: every value costs stack while the query is translated, so a host that lowers the thread stack size lowers the limit with it, and an app that raises it keeps it small. A builder deriving from `QueryBuilder` reads the limit when it is registered with `e.UseQueryBuilder<T>()` or its factory overload (the container builds `T` and `ValidateOnBuild` checks its constructor); one registered directly with `AddTransient` keeps the default 16, and an override of `SortByList` owns the limit.
- The lambda sees the sort value, not the search object. To order by a value the request carries (relevance to a `relatedToId`), derive the entity's query builder from `QueryBuilder<TEntity, TKey, TSearchObject, TSortBy, TIncludes>` (`Regira.Entities.EFcore.QueryBuilders`; drop `TKey` for an `int` key), override `SortBy(query, so, sortBy, includes)` (it receives the search objects; call `base.SortBy` for the other values) and register it with `e.UseQueryBuilder<T>()`.

> **⚠️ Order via `query.OrderOrThenBy(...)` / `OrderOrThenByDescending(...)`** (`Regira.Entities.EFcore.Extensions`) — they start the ordering or continue it with `ThenBy` as appropriate. Never branch on `query is IOrderedQueryable<T>` yourself: EF Core queries satisfy that check *before* any ordering is applied, so the intuitive guard compiles, passes DI validation, and throws `Expression of type 'IQueryable<T>' cannot be used for parameter of type 'IOrderedQueryable<T>' of method 'ThenBy'` on the first sorted request.
>
> **Scope:** this is about the *typed* `TSortBy` builder, which is invoked once per requested sort value and must therefore continue an order it may not have started. A **simple** registration's `e.SortBy(query => …)` runs once for the whole query, so plain `OrderBy`/`ThenBy` is correct there — which is what the Category example uses.

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Product entity

### Step 4: Create Includes Enum

> **Decision:** must a client pick *individual* navigations or sort keys per request? → **complex** `For<…, TSortBy, TIncludes>()` with domain `[Flags]`/sort enums (only these bind `?includes=`/`?sortBy=`). Otherwise → **simple**: one fixed sort, and gated navigations load on `Details` only. Either way, gate each navigation behind the flag so List/Search stay lean.

- `EntityIncludes` is minimal (`Default`, `All`) — define a domain-specific `[Flags]` enum when you need named flags (`Categories`, `Parents`, etc.) and use it consistently in `.For<>()`, controllers, processors, and `IEntityService<>` injections
- **`Details(id)` loads *all* includes; `List(...)` loads only those passed to it (none by default).** This is a service-layer default of the built-in `EntityReadService`/`EntityRepository` — `Details` applies the **OR of every defined flag** of `TIncludes` (alias members like `All = A | B` are fine), so registering a relation in `Includes(...)` makes it load automatically on Details. The controller `Details`/`List`/`Search` endpoints inherit this — on a **complex** base a client opts into List/Search includes via `?includes=` (`Details` ignores the query string); a **simple** base binds no `?includes=`, so a gated navigation there is Details-only. **Tell the front-end**: on complex entities, list/search responses come without nested collections unless the client sends `?includes=` (a `regira` SPA sets it once via the entity config's `baseQueryParams`).

- ⚠️ **"None by default" means the lambda's `includes` parameter is `null`, not the zero flag.** A request with no `?includes=` passes `null`; a client that sends `?includes=Default` passes the zero flag. Both mean "nothing opted in", so gate on the flag alone and they behave identically:
  ✅ `if (includes?.HasFlag(OrderIncludes.Lines) == true) query = query.Include(x => x.Lines);`
  ❌ `if (includes == null || includes.Value.HasFlag(OrderIncludes.Lines))` — the `null` branch loads the collection on **every list row**, which is the heavy list this gating exists to prevent.

- **A to-one shown on every list row loads unconditionally; a collection is flag-gated.** This is the whole includes decision, and it holds on **both** tiers — the simple/complex split changes only whether a client can opt in per request, never which navigations belong in which bucket. A flag on a to-one that every row renders is dead code (it always has to be on); an unconditional collection is a Cartesian row explosion waiting on Details. One exception, on a complex entity: a to-one that a save's response must leave out is flag-gated too (§What a save answers with).

- **Order (and further filter) *inside* an include** — EF Core's filtered include composes fine in the `Includes(...)` lambda: `.Include(x => x.Components!.OrderBy(c => c.SortOrder))` and `query.Include(x => x.Facets!.Where(f => f.IsPublic)).ThenInclude(f => f.Facet)`. **Archived children need no hand-written predicate**: the archived filter is an EF query filter, so it propagates into every `Include()` and archived rows stay out of nested collections by default ([`entities.patterns.md`](./entities.patterns.md) → Soft Delete).

> **Simple registrations can eager-load too — mind the asymmetry.** Only the *typed* `TIncludes` overload is
> complex-only; every builder also has the untyped `e.Includes((query, _) => query.Include(...))`. Split by trap:
> - **Simple bases bind no `?includes=`.** A **flag-gated** include on a simple base is *Details-only* — a
>   relation that must appear on **List/Search rows** must be eager-loaded **unconditionally**:
>   ❌ `if (includes?.HasFlag(All) == true) query.Include(x => x.Shopper)` (blank on lists) →
>   ✅ `e.Includes((query, _) => query.Include(x => x.Shopper))`.
> - **Unconditional loads are cheap to-one references — as many as the row genuinely displays — and at
>   most one collection.** References cost a join each and are what list rows are made of, so a list
>   showing a vehicle *and* a supplier eager-loads both. Collections are the constraint: two or more
>   *collection*
>   navigations in one query trip EF Core's `QuerySplittingBehavior` warning (a Cartesian row explosion).
>   Any aggregate root with several owned collections hits this on Details, which loads the OR of every
>   registered include by design — so it is the normal case, not a hierarchy edge case. Fix it where you
>   see it: append `.AsSplitQuery()` inside the `Includes(...)` lambda, or set it once on the provider
>   (`opt.UseSqlite(cs, o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))`). Deeper
>   graphs: [`entities.patterns.md`](./entities.patterns.md) — Hierarchical Data.
> - **Eager-loads go in `Includes(...)`, never `Filter(...)`.** Filters decide *which rows* qualify; includes
>   decide *what's loaded* on them. An eager-load hidden in a filter is invisible to everything that reasons
>   about includes.
> - **`EntityIncludes` (or a domain `[Flags]` enum) is the opt-in contract.** Gate every collection or expensive
>   navigation behind the flag (`if (includes?.HasFlag(EntityIncludes.All) == true) query = query.Include(...)`):
>   it still auto-loads on Details while staying off List/Search until the client opts in.

> **`?includes=` value contract.** Entities on the generic `EntityIncludes` accept only `Default`/`All`; a
> specific member name (`Categories`, `Parents`, …) is accepted only by entities that expose a named `[Flags]`
> includes enum. The front-end scaffold's `--rel` defaults to `["All"]`.

> **⚠️ One `Includes(...)` registration per entity — a second call replaces the first (last-write-wins).**
> The builder registers a *single* `IIncludableQueryBuilder`, so DI resolves only the **last** registration:
> ❌ `e.Includes((q, _) => q.Include(x => x.Owner)); e.Includes((q, i) => …)` silently drops `Owner` from
> every response. Compose **everything in one lambda** — unconditional references first, flag-gated
> collections behind their checks. (Filters differ: every `Filter(...)`/`AddFilter<>()` registration runs.)

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Order + OrderLine entities (typed) / Category & Supplier entities (untyped)

### Step 5: Create DTOs

- Include `Id` in `InputDto` to support the Save (upsert) action
- Exclude normalized fields from DTOs — they are for internal use only
- Exclude auto-generated fields (`Created`, `LastModified`, `NormalizedContent`) from `InputDto`
- Exclude secured fields (e.g. `Password`) from DTOs
- ⚠️ **`IsArchived` is the exception — keep it on `TInputDto`.** It reads like an auto-generated *and* server-owned flag, so it gets excluded by reflex. The write path stays archived-inclusive either way, but a DTO that cannot express the flag can never clear it, so **restore becomes impossible** — and the row is invisible meanwhile (lists hide it, `GET /{id}` 404s). Generated forms hide the field; they don't drop it. Round-trip: [`entities.patterns.md`](./entities.patterns.md) → Soft Delete
- Server-owned fields (generated codes like `Order.Code`, computed totals, and **per-line prices** — an order/invoice line's `UnitPrice` is a textbook price-tampering vector) stay off `InputDto` and are set server-side. Declare each one `[ServerOwned]` (or `e.ServerOwned(x => x.Code, mint)` to mint on create as well) and the write path restores it from the stored row on every update — recipe below. One of the two per field is enough: `e.ServerOwned(…, mint)` mints and protects, the attribute only protects. `UseDefaults()` registers the attribute's restore before every `For<>()`, so an entity's own prepper that recomputes the field (a total) runs after it and wins. A `Related()` child's restore (`[ServerOwned]` on the child, or `r.ServerOwned(…)`) runs inside that `Related()` sync, at its place in the registration order: a prepper registered after `Related()` wins over it, one registered before it is overwritten
- When using Attachments, exclude full File paths, since the FileService accepts relative paths (identifiers)
- Try to facilitate mapping by keeping DTO structure similar to the entity (e.g. nested related entities instead of flattening)
- Use navigation properties in DTOs instead of flattening related entity data: this preserves structure and enables richer client-side handling (e.g. avoid `CategoryTitle`, but use `Category`=>`Title`)
- ⚠️ **On `InputDto`, a nested reference only names an existing row.** Prefer the foreign key (`CategoryId`). A nested `Category` with an `Id` sets `CategoryId` and leaves the category row unchanged, whatever else it carries (preppers and validators see `item.Category` as an object holding only that `Id`, and a prepper may point it elsewhere); one without an `Id` would be a new row of another type, so the write is refused (400, keyed `Category`). Rows of another type are written through their own endpoint, or with their owner only when declared: `Related()` for a child collection, `[WriteNested]` (`Regira.Entities.Attributes`) on a navigation whose rows live only with this entity (an address with no endpoint of its own). A declaration opens that one navigation: what its objects nest is checked again, so a collection below a `Related()` collection takes a nested `Related()` (`lines => lines.Related(x => x.Notes)`), and a one-to-one detail created with its owner (`Person.Detail`, the detail holding `PersonId`) takes `[WriteNested]`. Through an undeclared collection, a row with an `Id` is left out of the write and one without is refused (keyed `Lines[0]`)
- Only include child collections in `InputDto` when they are configured with `e.Related(...)` — declare them
  **nullable and uninitialized** (`ICollection<LineInputDto>? Lines { get; set; }`), never `= []`. An omitted
  collection then maps as `null` (untouched); an initialized/non-nullable property defaults to `[]` = **delete-all**
  on any save that doesn't send it (a status-only PATCH silently clears the rows)
- Use `AfterMapper` for computed/calculated properties (e.g. URLs) on the entity's own DTO; a value also shown on a nested DTO (a display name) is a `[NotMapped]` getter (Step 10)

> **⚠️ Exclude a server-owned field and restore it in the same edit.** A field absent from `TInputDto` maps
> as `null`/default on every PUT *and* PATCH — 200 OK, silent corruption (a status-only PATCH zeroes a
> computed `Total`). Declare it server-owned:
> <!-- no-compile -->
> ```csharp
> public class Order : IEntity<int>
> {
>     public int Id { get; set; }
>     [ServerOwned] public string? Code { get; set; }        // restored from the stored row on update
>     [ServerOwned] public decimal Total { get; set; }
>     public string? Status { get; set; }                    // client-writable
> }
> // mint on create too (the attribute carries no lambda), and on an owned child:
> e.ServerOwned(x => x.Code, _ => GenerateCode())
>  .Related(x => x.Lines, r => r.ServerOwned(x => x.UnitPrice));
> ```
> `[ServerOwned]` (namespace `Regira.Entities.Attributes`) is enforced by a prepper `UseDefaults()`
> registers, so it guards the `IEntityService` write path and leaves a workflow service's raw-`DbContext`
> write alone. It has no bypass: your own domain action saving through `IEntityService` is reverted like any
> client (for a workflow that must write it, see the *Only a gated domain action* row below). Scalars and FKs
> only (a `byte[]` column counts as a scalar) — a navigation, a collection and `IArchivable.IsArchived` are
> rejected (a restore has to be able to clear that flag). On an attachment link, the owner's `HasAttachments` sync
> restores it too on a kept link, one that brings a new file as well: set a value derived from the file after the sync
> ([`entities.patterns.md`](./entities.patterns.md) → *Transform uploaded files before they are stored*). A link the
> client drops and sends again as new is a create, and on the owner's route the link type's own preppers do not run
> (an `e.ServerOwned(…, mint)` on the link included): a prepper on the owner, registered after `HasAttachments`, sets
> or clears every `[ServerOwned]` value of a new link.
>
> **On create the guard does nothing**: whatever value the entity already carries is inserted as-is, which is
> what lets a seeder back-date a `Code` or import a historical rating. `e.ServerOwned(x => x.Code, mint)`
> fills it *only when unset*, so a supplied value survives that form too. The protection is update-only.
>
> | What you need | Use |
> |---|---|
> | Protect on update; optionally mint on create from the entity itself | `[ServerOwned]` / `e.ServerOwned(…)` |
> | Mint from an injected service, or re-derive the value on every save | a **prepper** (`EntityPrepperBase<T>`; `original` is `null` on create, the stored row on update) |
> | Stamp the field even when a raw-`DbContext` writer creates the row (`Created`) | a **primer** — but it also *reverts* such a writer's updates (§Step 9) |
> | Mint a sequential code that a refused create must not use up (it can still skip on a rollback; gapless numbers need a counter table) | a **primer**: the mint and preppers run before the validators, so a create they refuse has already used its number ([`entities.patterns.md`](./entities.patterns.md) → Server-generated sequential codes) |
> | Only a gated domain action may set or change it (`Status` on approve) | a **prepper** that restores it unless a scoped trusted-writer flag is set — [`entities.patterns.md`](./entities.patterns.md) → Role-gated transitions (server-owned state) |
> | The system itself writes it (a job, a webhook, a domain service), and no client may | `[ServerOwned]`, the field left off `TInputDto` (the attribute protects updates only), and the write on the `DbContext`: preppers do not run there, so nothing restores the stored value. A write through `IEntityService` is reverted, your own code's included |
> | A counter a public action bumps (views, likes) | `[ServerOwned]`, so an edit keeps it, and the bump as one statement on the `DbContext`: `await db.Products.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ViewCount, x => x.ViewCount + 1), token)` — atomic; no prepper, primer or reactor runs, so the concurrency token stays and an open edit is not made stale. Repeat the read's scope in the `Where` (global filters do not run on `db`). An edit writes every column, so a bump during one is lost: a count that must be exact goes on a row of its own |
>
> Owner-stamp from the claim, computed totals, and the primer form:
> [`entities.patterns.md`](./entities.patterns.md) → Server-owned / immutable fields on update.

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Category entity

---

## Steps 6–10 — Pipeline services: filters, processors, preppers, validators, primers, reactors, mapping

*All optional except Step 6. Reach for one only when a row in the optional-steps table (§Entity Implementation Workflow) applies — and read §Step 0's "who writes it?" decision before adding anything that touches a child collection.*

### Step 6: Create Query Builders

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Product entity

→ Apply the inline vs separate class rule from §Decision-Making Guidelines.

> **Choosing a base:** inherit **`FilteredQueryBuilderBase<TEntity, TKey, TSearchObject>`** for the common case — it passes the query through unchanged and you override `Build(...)`. Implement the **`IFilteredQueryBuilder<…>`** interface directly only when you want full control with no inherited behavior. Both live in `Regira.Entities.QueryBuilders.Abstractions` (see Troubleshooting if you hit CS0246).

**⚠️ Can't `Filter`/`SortBy` on processor-populated `[NotMapped]` values** — they're filled *after* the SQL fetch, so they aren't in the query. Use the underlying DB expression instead (e.g. `OrderByDescending(x => x.Projects.Count)`, not the processor-filled count field).

> **Don't write a `Q` filter.** Keyword search on `Q` is already global for `IHasNormalizedContent` entities (`UseDefaults()` registers `FilterHasNormalizedContentQueryBuilder`); a per-entity `Q` filter ANDs on top of it and narrows or empties results — see §Filtering with Normalized Content. Keep your query builder for domain filters (category, price, …) only.

> **`SortBy` lambda signature depends on the `For<>` overload:**
> - Simple builders (no `TSortBy` — `For<TEntity>`, `For<TEntity, TKey>`, `For<TEntity, TKey, TSearchObject>`) → `e.SortBy(query => query.OrderBy(...))`
> - Complex builders (with `TSortBy` — `For<TEntity, TSearchObject, TSortBy, TIncludes>`) → `e.SortBy((query, sortBy) => ...)`
>
> Using the two-arg form with a simple builder produces **CS1593**.

> **Builder verb = inline lambda vs registered class.** The bare verbs take an inline **lambda**; the
> `Add*<T>()` verbs register a builder **class**. ⚠️ **An inline lambda receives only its declared arguments —
> there is no DI and no `DbContext` in it** (`Filter` gets `(query, searchObject)`, `Includes` gets
> `(query, includes)`; only `Prepare` has a `(entity, dbContext)` overload). Anything needing an injected
> service — `IQKeywordHelper`, a domain service, another entity's repository — or a cross-entity query belongs
> in the registered-class form, which constructor-injects normally. There is no
> `e.Filter<TService>((q, so, svc) => …)` overload. (`new QKeywordHelper()` inside a lambda *compiles* — its
> constructor parameters are optional — but it silently bypasses the app's configured `QKeywordHelperOptions`
> and normalizer, so its keywords stop matching what was stored. Resolve the service, don't re-`new` it.)
> The complete overload set per verb is in
> [`entities.signatures.md`](./entities.signatures.md) → *`For<>()` overload → builder*.
> Inline: `e.Filter((q, so) => …)` / `e.SortBy(...)` /
> `e.Includes((q, inc) => …)`. Class: `e.AddFilter<TBuilder>()` / `e.AddSortBy<TBuilder>()` /
> **`e.AddIncludes<TBuilder>()`**. `e.Includes<TBuilder>()` (no `Add`) does **not** exist — that name is the
> inline overload, so passing a type argument is **CS0308**. Compose all eager-loads in one
> `Includes`/`AddIncludes` per entity — a second registration replaces the first.

> ⚠️ **`Build` is synchronous** — `IQueryable<TEntity> Build(IQueryable<TEntity>, TSearchObject?)`, no
> `CancellationToken`, no async overload. It composes an expression; it must not execute one. A filter that
> needs data it has to *fetch* (expanding a picked category to its descendants, resolving a permission list)
> has no hook here, and blocking on `.Result` inside `Build` deadlocks or serializes every request. Two
> sanctioned answers: **express it as a subquery** in the same `IQueryable` (`q.Where(x =>
> ctx.Categories.Where(…).Select(c => c.Id).Contains(x.CategoryId))` — one round trip, and recursive shapes
> can use a mapped DB function, see [`entities.blueprints.md`](./entities.blueprints.md) → Recursive
> entities), or **resolve the set before the request reaches the filter** and pass it as an ordinary
> `ICollection<TKey>` on the SearchObject (`?categoryId=1&categoryId=7&…`), which keeps the API honest and
> puts the walk where the graph is already loaded.

### Step 7: Processors — `IEntityProcessor<TEntity, TIncludes>` (Optional)

A processor fills `[NotMapped]` members after a read (a computed total, a count) by implementing
`IEntityProcessor<TEntity, TIncludes>` (`Regira.Entities.Processing.Abstractions`), or by deriving from
`EntityProcessor<TEntity, TIncludes>` (`Regira.Entities.EFcore.Processing`), which takes the work as a delegate or
as an override of its virtual `Process`.
There is no `EntityProcessorBase`.

⚠️ **A processor runs only in its OWN entity's read pipeline.** It is invoked on the materialized root result of that entity's `Details`/`List` — it never walks into navigation properties. So a `Session` row arriving nested inside `GET /events/1?includes=Sessions` is materialized by **Event**'s read service and never enters `IEntityProcessor<Session, …>`: its `[NotMapped]` values are `null` there, while the same row fetched from `/sessions` carries them. Don't render such a field as `0` on a nested row — check for `null` and show nothing, or fetch the child list separately.

⚠️ **Never change a stored column in a processor** (a mask, a translation, a converted value). A client that sends back what it read (a `PUT`) saves the changed value over the stored one, with a 200. Fill `[NotMapped]` members only. That includes a member inside a JSON column, as the whole object is written: put a display value beside that object, not in it.

**A processor runs for answers only.** The rows a write reads for itself are as stored: the `original` of preppers and validators and what `[ServerOwned]` restores, the merge base of a `PATCH`, the row a delete rule judges. A `[NotMapped]` member a processor fills is empty there, so a rule that needs the value computes it. The answer of a `DELETE` is processed, and that of a save unless it is the saved input (`RefetchAfterSave.Never`). ⚠️ Code of the app's own on the way still runs: an override of `List(object?, …)` in a repository or wrapping service on the merge base of a `PATCH`, a read service of its own on the original. It must not change a stored column either.

**Hiding a stored value** (a bank number, a token): leave the column out of every DTO. To show a mask, give it a member of its own, a `[NotMapped]` getter on the entity (`public string? IbanMask => Iban == null ? null : "****";`) and `IbanMask` on the DTO: it is mapped wherever the entity is, nested in another entity's response too. ⚠️ Do not put the column on the DTO and blank it in an after-mapper: that runs for the root only, so the nested DTO carries the real value. A `PUT` of what was read does not carry the column, so on the input DTO it would be cleared: keep it off, mark it `[ServerOwned]` (§Step 5), and set it from an action of its own through the `DbContext`. ⚠️ Global filters (tenant, owner) do not run on it: repeat their predicate in that action's query and answer 404 when no row matches, or a caller can overwrite another tenant's value.

The scoping to its own entity applies to **after-mappers** (Step 10) too: `IEntityAfterMapper` is dispatched against the root source only, so a DTO produced inside another entity's projection does not get its after-mapper fields either.

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Category entity (CategoryProcessor) / Additional Patterns > Inline processor

### Step 8: Preppers & Validators (Optional)

Use a prepper to: manage child collections (if not using `e.Related()`), recalculate totals/codes/FKs before `SaveChanges()`. Refusing a write is a validator's job (§Validators below).

⚠️ **On update, `modified` carries only what `TInputDto` sent.** Every other field is `default` — a required
FK left off the DTO, a `[ServerOwned]` value, and any timestamp a primer stamps (primers run *after* every
prepper, inside `SaveChanges`, so `modified.Created` is `default(DateTime)` here even on a row created a year
ago). **Read those from `original`**, never from `modified` with a `== default` fallback: that fallback is
silent, plausible and wrong — an SLA deadline derived from `modified.Created` drifts forward by the row's age
on every edit, and the response is a 200. Restoring a value is the same move as any server-owned field
([`entities.patterns.md`](./entities.patterns.md) → Server-owned / immutable fields on update). A required FK
that *is* on the DTO reaches the database unchecked: an existence check in a validator turns its `409` into
a field-level `400` (§Validators below).

⚠️ **A cap, quota or duplicate rule (usually a validator that refuses, sometimes a prepper) must count the change tracker's pending rows too.** A capacity, quota or
duplicate check written as a `dbContext.Set<T>().CountAsync(...)`/`AnyAsync(...)` cannot see rows queued in
the same `SaveChanges()` batch, so every row in a bulk wave sees the last-flushed count and the cap is never
reached — no error, just collectively wrong data. Add `dbContext.ChangeTracker.Entries<T>()` entries in
`EntityState.Added` to the persisted count (§Seeding via IEntityService has the full rule). This is not a
seeding-only concern: a batch import, or an endpoint of the app's own that adds several rows before one
`SaveChanges()`, has the same shape. Two concurrent requests do not: each has its own change tracker. A hard cap
needs the database to arbitrate: a counter on the capacity row with `IHasConcurrencyToken` (409 to the loser), or a
conditional `ExecuteUpdate … Where(x => x.Taken < x.Capacity)` in the insert's transaction, where 0 rows affected is
reported as a 400. An overlap rule (no two bookings of one room overlap) is check-then-insert too, with no counter to
guard: in one transaction, first update the resource's own row (an `ExecuteUpdate` of a version column), whose lock
holds until the commit — SQLite locks the database for the write — so a second request waits and its check sees the
first row; on PostgreSQL an exclusion constraint can refuse the overlap itself
(`EXCLUDE USING gist (room_id WITH =, tstzrange(starts_at, ends_at) WITH &&)`, extension `btree_gist`), answered 409
like any constraint. A `Serializable` transaction alone fails the loser with a deadlock (SQL Server) or a
serialization error (PostgreSQL), to retry. The locking code: `entities.patterns` → *Overlap rule under concurrency*.

⚠️ **Stamp a server-owned timestamp or code only when the value is absent**, as `HasCreatedDbPrimer` does —
an unconditional `DateTime.UtcNow` on create overwrites back-dated seed data
([`entities.patterns.md`](./entities.patterns.md) → Back-date Created / LastModified when seeding).

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Additional Patterns > Prepper

**Variants:** inline (simple), inline with original (create vs update), inline with DbContext, separate class, `e.Related(x => x.ChildCollection)` shortcut.

Two shapes, and the choice is forced by whether you need the stored row:
- `e.Prepare(...)` — the builder delegate. Overloads are `Action<TEntity>` and `Func<TEntity, TContext, Task>`; there is no one-arg async form, so a single-parameter lambda ending in `return Task.CompletedTask;` picks the `Action` and fails **CS8030** — drop the return, or take the `TContext` parameter. The delegate never sees the original entity.
- `EntityPrepperBase<TEntity>` + `e.AddPrepper<T>()` — `Prepare(modified, original, token)`. This is the only shape that can compare against the stored row, so anything create-vs-update (restoring server-owned fields, diffing quantities) belongs here.

#### Write-pipeline order
<!-- how_to: key=write-pipeline-order aliases=write-pipeline,run-order,stages,interceptor,interceptors,primer,primers,normalizer,normalizers,truncate,auto-truncate,prepper,preppers -->

One save, fixed order. It matters as soon as an entity carries more than one of these, which is the normal case (`e.Related()` *is* a prepper):

| # | Stage | Runs where | Sees |
|---|---|---|---|
| 1 | DTO → entity mapping | the controller / your caller | the request payload |
| 2 | **Preppers, in registration order** — `e.Prepare(...)` delegates, `e.AddPrepper<T>()` classes, `e.ServerOwned(…)` and the `Related()` collection sync alike; the `[ServerOwned]` attribute's restore, which `UseDefaults()` registers, runs before all of them | `IEntityService.Add`/`Modify`/`Save`, **before** `SaveChanges()` | the mapped entity, plus the stored `original` on the `EntityPrepperBase` shape |
| 3 | **Validators, every one in scope** — `e.Validate(...)` delegates, `e.AddValidator<T>()` classes and the global ones alike | `IEntityService.Add`/`Modify`/`Save` after **every** prepper, and `Remove` | the entity as the preppers left it, and the stored `original` on `Modify`; all of their errors reach the client as one 400 (§Validators below) |
| 4 | `SaveChanges()` | your call (base controllers make it for you) | — |
| 5 | **Primers** | an EF `SaveChangesInterceptor`, **inside** the save | the `EntityEntry`, so `entry.State` and `entry.OriginalValues` |
| 6 | **Normalizers** — `[Normalized]` properties, `e.AddNormalizer<T>()` classes | the normalizer interceptor, **inside** the save, after the primers | the pending rows, with every value a primer set (§Normalizing) |
| 7 | **Auto-truncate** | the auto-truncate interceptor, **inside** the save | every pending string against its `[MaxLength]`, a normalized one included |
| 8 | **Reactors, in registration order** | **after the commit**, in a DI scope of their own | an `IEntityChange<T>`: the committed row and the stored one (§Step 9 → Reactors) |

What a prepper works with: `modified` is the mapped incoming entity — the instance EF tracks and saves, so a value a prepper sets on it (or on one of its incoming owned rows, before or after the sync) is what gets written. `original` is a **no-tracking** copy of the stored row, loaded like `Details` (every include flag) but without processors: a `[NotMapped]` member one fills is empty (§Step 7). The `Related()` sync never rewrites `original`'s collection: it holds the stored rows when your `Includes` loads that navigation and `null` otherwise — on either side of the sync. The sync only sets EF states: incoming rows become `Added`/`Modified`, stored rows missing from the payload `Deleted`, and a `null` collection is left untouched (a prepper registered before `Related()` that sets it to `null` keeps the rows from changing on that save). A primer sees the entity *after* every prepper has finished with it. **No prepper runs on `DELETE`**; validators do, with `ctx.Operation == EntityWriteOperation.Remove` — the place for a rule that forbids deleting a row in some state (§Validators below). Primers see `Deleted` entries. Only stages 5 to 8 run for a writer that bypasses `IEntityService` and saves through the raw `DbContext` — the reason a field a workflow service legitimately writes belongs in a prepper, never a primer ([`entities.patterns.md`](./entities.patterns.md) → Server-owned / immutable fields on update).

#### Owned collections — `Related()`

`e.Related(x => x.Collection, prepareFunc?, configure?)` syncs an owned collection: `prepareFunc` runs on the parent after the sync; to change which rows the collection holds (add, remove, de-dupe), use an `e.Prepare(...)` registered before `Related()`. `configure` takes a `RelatedEntityBuilder` to nest sub-collections (`builder.Related(...)`) or add item-level prepare logic (`builder.Prepare(...)`). A lone second lambda binds by its body — one that calls the builder is `configure`, one that touches the parent is `prepareFunc` — and passing both, `prepareFunc` first, combines them. Worked two-level example (party relationships carrying their own contact data): [`entities.blueprints.md`](./entities.blueprints.md) — Stakeholders (§Registration).

> **Type arguments:** an `int`-keyed child needs none, on every builder and whatever the parent's key —
> `e.Related(x => x.Lines, lines => lines.Related(x => x.Notes))`. A non-`int` child key needs both,
> `e.Related<TRelated, TRelatedKey>(…)`: type inference cannot read `TRelatedKey` from the navigation (**CS0411**). On
> that form the second position is always `prepareFunc`, so name the callback: `configure: r => …`.

**How the sync classifies an incoming row** — three cases, and the first is what the front end sends:

| Incoming `Id` | Treated as | Note |
|---|---|---|
| `0`, `null`, or **any negative number** | **new** → `INSERT` | A negative id is a client temp key (the Vue `useOwnedCollection` mints them so a row added in the session has a stable `:key`); it is cleared before insert, so the store generates the real one — at every depth, in a `Related()` collection and an attachment collection alike, so nothing needs to reset it first |
| matches an original row | update | fields absent from the child input DTO reset to default, except what a primer stamps: `Created` keeps its stored value, `LastModified` is stamped anew |
| positive but matching nothing | **new** → `INSERT`, ⚠️ **with that id** | Only temp (negative) keys are cleared, so a store-generated key arrives as an explicit insert: a silently wrong PK on SQLite, and *"Cannot insert explicit value for identity column"* on SQL Server. It means the client is sending a stale id for a row someone else deleted — reload before saving rather than relying on the server to absorb it. (A **client-assigned** key type — `Guid`, `string` — is never cleared, because there a chosen key is the point.) |

The **parent FK needs no stamping**. New children reach the store through the parent's navigation, so EF assigns the FK once the parent's key is generated — this holds for a brand-new parent saved with children in one call. Setting the FK yourself to a parent id that does not exist yet (`0`) is what breaks it.

#### Validators — refusing a write

A validator checks the entity a write is about to save or remove, and refuses the write by adding errors. It runs
inside `Add` / `Modify` / `Save` after **every** prepper — the global ones and the `Related()` sync included,
whatever the registration order — and inside `Remove`, where no prepper runs. Every validator in scope runs and
adds to one list; when any error was added, the write service throws one `EntityInputException<TEntity>` of the
entity it saves, before the entity itself is tracked (its incoming `Related()` rows already are; a refusal takes them back), and the client gets
every error in one **400** (§Error Handling).
Validators read and never write: `ctx.Item` is the instance that gets saved, so a value a validator sets is still
written — changing the entity is a prepper's job. A capacity, quota or duplicate rule counts the pending rows of the same save too (the ⚠️ cap rule above).
Those include the item's own incoming rows, which the `Related()` sync has tracked as `Added`, so count each row once:
`var own = new HashSet<OrderLine>(ctx.Item.Lines ?? [], ReferenceEqualityComparer.Instance);` and skip
`own.Contains(entry.Entity)` among the pending entries.

<!-- no-compile -->
```csharp
// using Regira.Entities.Validators.Abstractions;           ← EntityWriteOperation, EntityValidatorBase<>, IEntityValidatorContext<>
// using Regira.Entities.DependencyInjection.Validators;    ← AddValidator<>()
// using Microsoft.EntityFrameworkCore;                     ← AnyAsync

// inline — the second form receives the request's DbContext, typed as the registration's TContext (db.Orders compiles),
// and the write's cancellation token; async ctx => … takes neither
// the write awaits an async delegate, so an error added after an await still refuses it
e.Validate(ctx =>
{
    if (ctx.Operation == EntityWriteOperation.Remove && ctx.Item.Status == OrderStatus.Shipped)
        ctx.AddError(nameof(Order.Status), "A shipped order cannot be deleted.");
});
e.Validate(async (ctx, db, token) =>
{
    // db skips row security (tenants, owners: see the note below); on net10.0 the archived filter still applies
    if (ctx.Operation != EntityWriteOperation.Remove && !await db.Customers.AnyAsync(c => c.Id == ctx.Item.CustomerId, token))
        ctx.AddError(nameof(Order.CustomerId), $"Customer {ctx.Item.CustomerId} does not exist.");
});

// class form — constructor-injected, with a per-item opt-out
public class OrderStatusValidator : EntityValidatorBase<Order>
{
    public override bool CanValidate(Order item) => item.Status != OrderStatus.Pending;
    public override Task Validate(IEntityValidatorContext<Order> ctx, CancellationToken token = default)
    {
        if (ctx.Original is { } stored && !OrderStatusRules.CanMove(stored.Status, ctx.Item.Status))
            ctx.AddError(nameof(Order.Status), "Status change not allowed.");
        return Task.CompletedTask;
    }
}
e.AddValidator<OrderStatusValidator>();
options.AddValidator<TenantValidator>();   // global — an EntityValidatorBase<IHasTenantId> checks every tenant-owned entity
```

**What a validator receives** — `IEntityValidatorContext<TEntity>`:
- `Item` — the entity about to be written, as the preppers left it; for `Remove`, the row as stored (the caller's
  instance when none is found), so a delete by key — `Remove(new Order { Id = id })` — is judged by the row's state.
- `Original` — the row as stored, on `Modify`; `null` on `Add` and `Remove`. A `Modify` whose row is not found
  runs no validator and answers `null` (not found), so `Original` is never `null` on a `Modify`.
- `Operation` — `EntityWriteOperation.Add`, `Modify` or `Remove`. A soft delete of an `IArchivable` is a `Remove`.
- `AddError(key, message, args?)` — `key` is the property path (`CustomerId`, `Lines[0].Quantity`), `""` for the
  entity as a whole; a key may carry several messages. `Errors` (`IReadOnlyList<EntityInputError>`) holds what every
  validator of this write added so far, so a later one can skip an expensive check: no point querying for the customer
  when `ctx.Errors.Any(e => e.Key == nameof(Order.CustomerId))`.

**A refusal that is no input error answers 403 or 404.** `AddError` is a 400: the input is wrong and the client can
fix it. A rule about *who* may write a row is no input error; throw `EntityForbiddenException` (403) for a row the
caller may read but not change, and `EntityNotFoundException` (404) for a row the write needs that the caller cannot see
(`Regira.Entities.Models`). The write stops at the throw, with the errors added so far discarded, and the message is the
response's `detail`, so write it for the client; without one, each carries a generic `ClientMessage`. Both answer on
every write of both surfaces — create, modify, patch, delete and the attachment endpoints (§Error Handling).

<!-- no-compile -->
```csharp
// using Regira.Entities.Models;                             ← EntityForbiddenException, EntityNotFoundException
// a class, so the caller is read per write: ICurrentUser is the app's own scoped service over the request's principal
public class ShoppingListOwnerValidator(ICurrentUser currentUser) : EntityValidatorBase<ShoppingList>
{
    public override Task Validate(IEntityValidatorContext<ShoppingList> ctx, CancellationToken token = default)
    {
        // on Modify the stored owner: ctx.Item carries what the client sent, a changed OwnerId included
        var owner = (ctx.Original ?? ctx.Item).OwnerId;
        if (owner != currentUser.UserId)                        // a shared list: readable, not writable
            throw new EntityForbiddenException("Only the list's owner may change it.");
        return Task.CompletedTask;
    }
}
e.AddValidator<ShoppingListOwnerValidator>();
```

**The message can be a translation key.** What a validator adds is up to it: a text the client shows as is
(`"A code is required."`), or a key the client translates (`"ValueTooLarge"`). A Regira front-end looks every
message up in its translation messages: when it finds one, it shows that translation, each `{name}` placeholder filled
from `args`; when it does not, it shows the message as is. `args` is an anonymous object or a dictionary; only scalar
values — text, numbers, booleans, dates, times, `Guid`s and enums — reach the client.

<!-- no-compile -->
```csharp
ctx.AddError(nameof(Order.Total), "ValueTooLarge", new { max = 10_000 });
// → 400: "errors": { "Total": ["ValueTooLarge"] },
//        "errorDetails": [{ "key": "Total", "message": "ValueTooLarge", "args": { "max": 10000 } }]
// front-end messages: "ValueTooLarge": { "en": "At most {max}", "nl": "Maximaal {max}" }
```

A key is only as readable as its name to a client without the translation — another API, a log — so choose it to
read as the rule (`ValueTooLarge`, `order.notOpen`). The 400 body is in §Response Types.

**Which validators run — the scope rule.** A validator applies to an entity when the `TScope` of its
`IEntityValidator<TScope>` is that entity, a base class of it or an interface it implements:

| Scope | Runs for |
|---|---|
| `EntityValidatorBase<Order>` | `Order` only |
| `EntityValidatorBase<Party>` | `Person` and `Organization`, whichever service saves them |
| `EntityValidatorBase<IHasTenantId>` | every tenant-owned entity |

- **The runtime type decides** — unlike preppers, which match the service's declared entity: a `Person` saved
  through the `Party` service gets its `Person` validators too. The exception is still the service's own
  `EntityInputException<Party>`.
- ⚠️ **The place of registration never narrows the scope.** Every registration joins the one list every write
  service imports: an `EntityValidatorBase<IHasCode>` added inside `For<Order>()` checks every entity that has a
  code. Register an interface- or base-scoped validator once, with `options.AddValidator<T>()` in `UseEntities()`;
  to keep one on a single entity, scope it to that entity's type. A class registered twice runs once; each
  `Validate(...)` delegate is a validator of its own. A link entity's validator registers on its `HasAttachments`
  builder (§Attachments, the link-rule callout after step 7).
- **A prepper's `TEntity` may be an interface or base class**; it runs for every service whose entity implements it,
  wherever it is registered. A prepper class registered twice runs once; each `Prepare(...)` delegate is a prepper of
  its own.
- **Children are validated through their parent.** Validators check the entity a write service saves, not the rows a
  `Related()` sync writes — validate `Lines` from the `Order` validator (key `Lines[0].Quantity`). `ctx.Item.Lines`
  holds the rows being saved, without the stored rows the sync marks `Deleted`, and is `null` when the request leaves
  the collection out (a PATCH of a scalar, unless `Includes()` loads it on every read: Step 13 → *PATCH vs PUT*): a
  rule over the whole set then reads the stored rows. A validator scoped
  to a child without a `For<>()` never runs; startup validation warns — except for FluentValidation (below).
- ⚠️ **A lookup through the `DbContext` skips row security.** Global filters (tenant, owner) scope the entity
  services' reads, not `db`: `db.Customers.AnyAsync(…)` sees every tenant's rows, so it accepts another tenant's
  `CustomerId`, and its 400 tells the client that id exists. Where reads are scoped, check the reference through the
  filtered read service — a class validator taking `IEntityReadService<Customer, int>` and refusing when
  `await customers.Details(id, token)` is `null` — or repeat the scope's predicate in the query. Never inject
  `IEntityService<>` into a validator: its write service imports every validator, so the container meets a circular
  dependency and no entity service in the app resolves. On `net10.0` the archived EF filter does apply to `db`, so an
  archived row is not found there (`net8.0` installs none); to include archived rows on either target, query with
  `db.Customers.FilterArchivable(ArchivedFilter.Included)` (`Regira.Entities.EFcore.Extensions`).
- **Queries on `db` track nothing while the validators run**, `Find` / `FindAsync` included, so a lookup that returns
  the row being written — a uniqueness check `db.Orders.FirstOrDefaultAsync(o => o.Code == ctx.Item.Code, token)` on a
  `PUT` that keeps its code — leaves the write free to track its own instance. Only an explicit `AsTracking()` opts
  back in, and a tracked copy of the row being written then makes the write throw *"cannot be tracked because another
  instance with the same key value … is already being tracked"*, a 500.

**What a refusal leaves behind.** An `Add` or `Modify` that a validator refuses, or that a prepper throws in, takes
back what its preppers marked, every row the write started tracking: the rows a `Related()` sync added, changed or
deleted, and a row a prepper added with `dbContext.Add` or loaded with tracking, its edits with it. It also leaves the
item itself untracked, even one the job loaded with tracking and edited. A prepper's plain edit to another row the scope
already tracked stays, since EF notices it only at `SaveChanges()`: keep a prepper to the item and its own children, or
make such an edit only once nothing after it can throw. A `Modify` whose stored row is not found runs no prepper and no
validator, starts tracking nothing and answers `null`, so the rest of a batch still saves; an item the job itself loaded
with tracking stays tracked: detach it, or its edits fail the `SaveChanges()` (a deleted row) or are saved after all (a
row a global filter hides). A refused
`Remove` is checked before anything is marked. A batch (a seeder, an import) can catch the `EntityInputException` of one
item and go on with the next in the same scope.

**Where they run.** `EntityWriteService` runs them; a subclass must take `IEnumerable<IEntityValidator>` and pass it
to the base constructor — the constructor without it runs none. A custom `IEntityRepository` over another store
imports `IEnumerable<IEntityValidator>` and calls `validators.ValidateItem(item, original, operation)` before it
writes — for a delete, with the stored row. An override of `Remove` that skips `base.Remove` skips them, as an `Add` override skips the preppers; mark
extra rows for a delete in an override of `RemoveItem`, which runs once the validators passed. Startup validation
warns about a write path that cannot run the validators in scope.

**FluentValidation** — package `Regira.Entities.Validation.FluentValidation` runs `AbstractValidator`s in this stage,
under the same scope rule: [`entities.patterns.md`](./entities.patterns.md) → Validators with FluentValidation.
⚠️ An `AbstractValidator<T>` runs only when a write service saves a `T`. One for a `Related()` child
(`AbstractValidator<OrderLine>`) or for an input DTO is registered by the assembly scan and **never runs, with no
startup warning** — validate children from the parent: `RuleForEach(x => x.Lines).ChildRules(...)` or
`.SetValidator(new OrderLineValidator())`.

### Relationship Patterns — Decision Table

| Relationship | Use `Related()`? | Notes |
|---|---|---|
| Owned child list (e.g., order lines) | ✅ Yes | Child has no own `.For<>()` registration; lifecycle is fully controlled by the parent |
| Optional parent FK (e.g., `InvoiceId?` on Intervention) | ❌ No | Manage via the child entity's own service. A total the parent rolls up from these children is a prepper reading the persisted rows — [`entities.patterns.md`](./entities.patterns.md) § Aggregates over a non-owned child collection. Two consequences decide whether you want this: the total is **eventually consistent** (it settles when the parent is next saved, so moving a child must save the parent too), and **seeding needs a second pass** re-saving every parent |
| Many-to-many join entity | ✅ Yes | The join entity itself is owned; see join-entity example in `entities.examples.md` |
| Independent entity with back-ref collection | ❌ No | Use `Include()` in the query builder to load the navigation property |

> **An owned child/join entity still implements `IEntityWithSerial`** (or `IEntity<TKey>`) — it skips only its
> own `.For<>()` registration, not the entity interface. `e.Related<TRelated>()` constrains `TRelated : IEntity<int>`.

> ⚠️ **One writer per save path.** A parent's `Related()` sync and the child's own `IEntityService<T>` *may* coexist — the registrations don't conflict — but only while **the parent's input DTO leaves the collection `null`**, which makes the sync short-circuit to a no-op. Send the collection and the parent wins: its next save re-diffs and silently overwrites rows the standalone service wrote (`null` = untouched, `[]` = **all rows deleted**). Need independent endpoints for an owned row? That's the supported join-toggle recipe in [`entities.patterns.md`](./entities.patterns.md) — *Single-field PATCH / state toggle*; just keep the collection off the parent's `TInputDto`. Unless the child is also **sortable**: `SortOrder` is collection-level and must ride the parent DTO, so guard the per-row field with a `Prepare` hook instead (same file → *Owned children that are both sortable and individually togglable*).

> ⚠️ **Calling `Modify` from your own action? `null` = untouched is the *sync's* contract, and EF gets there
> first.** On a **tracked** parent loaded with `Include(x => x.Items)`, setting `Items = null` to no-op the
> sync orphans the children before the sync is ever consulted — they cascade away on `SaveChanges`, 200, no
> error. Hand `Modify` a **detached** instance (`AsNoTracking()`, or `new Cart { Id = id, …, Items = null }`);
> `[ServerOwned]` restores what you left off.

> **`Related()` children get no registration of their own.** A child collection managed via `e.Related(...)` gets
> **no `.For<>()` and no controller** — it rides on the parent's endpoints. Giving `OrderLine` its own registration
> as well adds a second writer for the same rows (see Step 0, *Who writes it?*). Editing a m2m join from a SPA:
> bind the join rows through the related entity's picker — see the front-end guide
> (`regira_modules.vue.entities` → patterns → *Editing a many-to-many join*).

> **Set `OnDelete` intent per FK.** Choose the behavior deliberately in `OnModelCreating` — `Cascade` to
> remove dependents with the parent, or `Restrict` so a referenced row can't be deleted. A database
> constraint violation (FK, unique index) surfaces as **409 Conflict** on the base controllers
> (§Error Handling); check it in a validator when the client should get a field-level **400** instead —
> a validator also runs on the delete a `Restrict` FK refuses (§Step 8 → Validators).
>
> ⚠️ **A join entity has two FKs and they usually want different behaviour.** On the **owner** side
> (`ProductCategory.Product`) `Cascade` is almost always right — the join rows are part of the product. On the
> **lookup** side (`ProductCategory.Category`) `Cascade` means deleting one category silently strips it from
> every product that had it: 200 OK, no 409, no warning, and the only trace is rows that quietly disappeared.
> Prefer `Restrict` there when you want the delete refused while the lookup is in use. The `ProductCategory`
> example in [`entities.examples.md`](./entities.examples.md) cascades on both sides because both ends are
> disposable there — don't copy it onto a lookup you care about.
>
> ⚠️ **On SQLite that guarantee is off by default.** `Microsoft.Data.Sqlite` leaves `PRAGMA foreign_keys`
> disabled unless the connection string says `Foreign Keys=True`, so `Restrict` never fires and the delete
> succeeds silently — see [`entities.setup.md`](./entities.setup.md) → P3 for the connection string.

### Step 9: Primers (Optional)

Run during `SaveChanges()` via EF Core interceptors; can inspect other modified entities in the same transaction. The interceptor is auto-wired by `UseDefaults()`; without it, select `e.WireDbContext(DbContextWiring.PrimerInterceptors)`.

Primers — like the normalizer and auto-truncate interceptors — run on `SaveChanges()` and `SaveChangesAsync()` alike, so a synchronous save (a seeder, a job, your own `SaveChanges` override) archives, stamps and primes exactly like the async write path. On the synchronous call a primer that awaits is waited on without the caller's synchronization context, so its own awaits do not deadlock the caller — it still holds the calling thread for its I/O, and a primer that blocks on something the caller holds deadlocks as any blocking code would — prefer `SaveChangesAsync()` when primers do I/O.

> ⚠️ **A primer runs on _every_ `SaveChanges()` (it's an EF interceptor); a prepper runs only on the `IEntityService` write path.** So a primer that restores a server-owned field from `entry.OriginalValues` also fires on — and reverts — a domain/workflow service's raw-`DbContext` write. When a second writer legitimately owns a field (a status/state machine), guard it with a **prepper** — `[ServerOwned]`/`e.ServerOwned(…)` is that prepper in declarative form (§Step 5), or `EntityPrepperBase<T>` when you need the full stored row — not a primer. The choice table is in [`entities.patterns.md`](./entities.patterns.md) → Server-owned / immutable fields on update; the full second-writer treatment is under → Server-generated sequential codes (*Primer vs prepper when a second writer exists*).

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Additional Patterns > Primers

#### Reactors — after the commit

A reactor runs once the save that changed a row is **committed**: the place for a side effect that must not
happen for a write that fails or rolls back — mail, a call to another system, a background job, a follow-up
workflow when a status changes. What has to be part of the save itself (a history row written atomically with
the change) stays in the save: a prepper when every writer goes through `IEntityService` (it sees `original`), a primer
when raw-`DbContext` writes must leave a row too.

<!-- no-compile -->
```csharp
// inline — the reaction's own scoped IServiceProvider is the second argument
e.React(x => x.Status, OrderStatus.Shipped, (change, services, token) =>
    services.GetRequiredService<IOrderMailer>().SendShipped(change.Entity.Id, token));

// class form — constructor-injected, with its own CanReact rule
public class OrderShippedReactor(IOrderMailer mailer) : EntityReactorBase<Order>
{
    public override bool CanReact(IEntityChange<Order> change) => change.ChangedTo(x => x.Status, OrderStatus.Shipped);
    public override Task React(IEntityChange<Order> change, CancellationToken token = default)
        => mailer.SendShipped(change.Entity.Id, token);
}
e.AddReactor<OrderShippedReactor>();   // per entity — reacts to this entity only, even when written against an interface
options.AddReactor<AuditReactor>();    // global — an EntityReactorBase<IHasTimestamps> reacts to every entity implementing it

// batch form — the changes of one commit in one call: one message, one query or one save for all of them
e.ReactMany(change => change.ChangedTo(x => x.Status, OrderStatus.Shipped), (changes, services, token) =>
    services.GetRequiredService<IOrderBus>().PublishShipped(changes.Select(c => c.Entity.Id).Distinct().ToArray(), token));
// as a class: EntityBatchReactorBase<Order> overriding ReactMany (and CanReact), registered like any reactor
```

**What a reactor receives** — `IEntityChange<TEntity>`:
- `Kind` — `Added`, `Modified` or `Deleted`. A soft delete of an `IArchivable` is `Modified`:
  `change.ChangedTo(x => x.IsArchived, true)`.
- `Entity` — the row as committed, store-generated keys filled in (for `Deleted`, as it was stored); `Original`
  — the row as stored before the save, `null` for `Added`. Both are detached snapshots of the scalar and complex
  properties, including optional complex properties, complex value types, complex properties mapped to JSON and
  complex collections, a collection inside a complex property included (EF Core 10 and later). Each snapshot holds
  its own copy of every complex and primitive collection, so `Entity`, `Original` and the tracked entity share none. Navigations are
  not loaded (re-read through a service for them), and changing a snapshot persists nothing. A snapshot's members are
  written the way EF materializes a row: through the backing field under the default access mode, so a setter's logic
  (a guard, a member it stamps) does not run, and an indexer property (a property bag) through its indexer.
- `change.HasChanged(x => x.Status)` / `ChangedProperties` — `Modified` rows only; `Added` and `Deleted` report
  none. A complex member is reported as its path (`Address.City`). A complex collection whose items changed is
  reported by its own name (`Labels`), as is an optional complex property set from or to `null`. `change.ChangedTo(x => x.Status, value)` covers both an insert holding the value and an update that
  brought it there — the usual trigger for a pipeline.
- The stored values are the database's on every write — a tracked edit, `Update()` of a detached entity, a stub
  `Attach(new Order { Id = id })` then edited, a stub `Remove(...)`: the save reads the stored rows of its updates and
  deletes, one query per entity type (a row at a time for a composite, converted or owned key, an optional complex
  property or a complex collection; the stored complex collections take one more query per type), and only for entity
  types a reactor is registered for. `ExecuteUpdate` /
  `ExecuteDelete` bypass the change tracker: no reactor (and no primer) sees them.

**How reactors run:**
- **After the commit, never before** — at once for a save that commits on its own; at `Commit()` for every save
  inside an explicit `BeginTransaction()`, also when several contexts share that transaction through
  `UseTransaction` and one of them commits it; when an ambient `TransactionScope` completes. A failed save, a
  rollback and a transaction disposed without committing react to nothing. A rollback to a savepoint does not say
  which saves it undid: the reactions of every save made before it in that transaction still run at the commit, so a
  reactor that must not act on a change that never happened reads the stored row first, as `AttachmentFileReactor`
  does. Not seen: a commit made on the `DbTransaction` itself
  rather than through a context `UseEntities` wires (its reactions never run). A transaction begun outside EF and
  handed to `UseTransaction` must also commit or roll back through EF: on Npgsql, one disposed without either leaves
  its reactions to the next such transaction on that pooled connection.
- **One commit, one batch** — a save that commits on its own is reacted to on its own; the saves of a transaction
  are reacted to together at its commit, in the order they were saved — `BeginTransaction()`, the contexts sharing
  it included, and a `TransactionScope` alike (saves made under a dependent clone of the ambient transaction are a
  batch of their own). A row saved twice in a transaction is listed twice: a reactor that wants one message per row
  groups by key.
- **One save, one transaction** — every write the library makes (a generated endpoint, `IEntityService.SaveChanges()`,
  a prepper's related rows, an attachment upload) flushes in a single `SaveChanges`, inside EF's own transaction. A
  unit of work spanning several saves or services is the app's: `BeginTransaction()` inside
  `CreateExecutionStrategy().Execute(...)`, or a `TransactionScope` with `TransactionScopeAsyncFlowOption.Enabled`.
  The library joins either; its reactors wait for that commit. Add no transaction abstraction of your own.
- **In process, inside the call that commits** — that call returns once they have run: `SaveChanges()` for a
  save that commits on its own; `Commit()` / `CommitAsync()` for the saves inside `BeginTransaction()`, whose own
  `SaveChanges()` returns before anything reacts; the `Dispose()` that ends a completed `TransactionScope`, which
  runs them synchronously. Hand slow or retryable work to a job system: the reactor only enqueues it
  (`IJobScheduler.Enqueue<TJob, TInput>(input)`, the scheduling contract of `Regira.System`).
- **In the saving code's culture** — inline, so `CultureInfo.CurrentCulture` is the request's for an API save and the
  host's for a seeder's or a job's. A reactor that formats for a fixed audience (a mail) sets its own culture.
- **Reactor by reactor, in registration order; the reactions of one commit share one DI scope of their own**
  (a fresh one after a reactor throws), with a fresh `DbContext`: each reactor gets the changes it covers in the
  order they were saved — row by row, or in one call for a batch reactor — before the next reactor starts. A reactor
  that writes calls `SaveChanges()` itself, and that save triggers the reactors of what it wrote. Nesting stops at 8
  levels with a logged error — guard `CanReact` so a chain ends. Within a request, `IHttpContextAccessor.HttpContext`
  and its `User` still reach the reactor's scope, since they run before the call that commits returns; a save from a
  job or seeder has none. So the request user's global filters scope the reactor's reads and its `Modify` too: a
  reactor that must reach rows that user cannot see (a waiting list, a cascade) sets an explicit identity in its own
  scope first (§Security & Authorization → *Scope before any early return*).
- **Many rows: react to them together** — a reactor per row makes one call, query or enqueue for every changed
  row, inside the call that commits: an import of 1000 rows makes 1000. A batch reactor (`e.ReactMany(...)`, or a
  class on `EntityBatchReactorBase<T>`) gets the changes its `CanReact` selects in one call, and none when it
  selects nothing: it sends one message or job carrying the ids of the commit, or uses the bus's batch send, and
  reads what it needs in one query (`changes.Chunk(500)` keeps a key list under the provider's parameter limit).
  Collecting across commits or requests is the bus's or the job system's.
- **A reactor that writes saves once** — its write is a second commit: not atomic with the first, and a failure is
  only logged. Keep it for data that may lag behind the row; data that must agree with it belongs in the save (a
  prepper or primer). Guard `CanReact` (`ChangedTo` / `HasChanged`) so its own save does not trigger it again, and
  stage every row of the batch before one `SaveChanges()`: the reaction's `DbContext` keeps what it saved, so a save
  per row rescans a growing change tracker and the time grows with the square of the rows.
- **A reactor that throws is logged and skipped** — the data is committed, so the save still succeeds and the
  other reactors still run: a reactor per row is skipped for that row, a batch reactor for its batch. A scoped
  service that fails when the reaction's scope is disposed is logged the same way, so a buffer flushed there
  reports nothing to its caller: flush in a batch reactor. The save's `CancellationToken` does not cancel them.
- **At most once** — a crash between the commit and the reaction loses it, the enqueue to a job system included,
  and nothing retries a reactor that threw. Work that must happen writes a row of its own in the same save (an
  outbox), and a hosted service delivers each row at least once, the row's id serving the receiver as its
  deduplication key. A recurring job is that hosted service without a hand-written loop: `AddScheduling` in
  `Regira.System.Hosting` (`get_package(id: "Regira.System", section: "system.instructions")`, *Scheduling*). The
  mail reactor above is the best-effort case.
- On **every** `SaveChanges()` — the `IEntityService` path and raw `DbContext` writers, sync and async alike.
  Wired by `UseDefaults()` (`DbContextWiring.Reactors`); à la carte, add that flag to `options.WireDbContext(...)` on
  the `UseEntities` options.
- **Pause them for one call** — an import or a seeder that must not react sets a flag of the app's own, which
  `CanReact` checks. Make it an `AsyncLocal`: a singleton or static flag is shared by every request, so an import
  would silence the reactions to everyone else's saves too. Keep it set until the commit, since reactors run there.
  `Pause()` is not async and is called in the method that saves: a value set inside an awaited helper is lost when
  that helper returns. Work started inside the pause and not awaited there (`Task.Run`) keeps it after the block ends,
  so wrap the save, not code that starts background work.

<!-- no-compile -->
```csharp
public static class Reactions
{
    private static readonly AsyncLocal<bool> Off = new();
    public static bool Paused => Off.Value;
    public static IDisposable Pause()
    {
        var before = Off.Value;
        Off.Value = true;
        return new Restore(before);
    }
    private sealed class Restore(bool before) : IDisposable
    {
        public void Dispose() => Off.Value = before;
    }
}

// in the reactor
public override bool CanReact(IEntityChange<Order> change) => !Reactions.Paused && change.ChangedTo(x => x.Status, OrderStatus.Shipped);

// in the import or the seeder
using (Reactions.Pause())
    await orders.SaveChanges();
```

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Additional Patterns > Reactors

### Step 10: Mapping & AfterMappers (Optional extra configuration)

**Mapping configuration is optional.** With Mapster (the default), `TEntity ↔ TDto`/`TInputDto` mapping — **including nested objects and child collections** — works by convention whenever the DTO shape resembles the entity. Most entities need no mapping statements at all (the Category, Product and Order examples register none and still round-trip their nested collections). A back-navigation (`Child.Parent`) is safe as well: `UseMapsterMapping()` turns on Mapster's `PreserveReference(true)`, so a cycle maps to the same DTO instance, and the default JSON options' `IgnoreCycles` drops the repeat. Add configuration only for the specific cases below.

- **`UseMapping<TDto, TInputDto>()`** — call it when you need to attach an **after-mapper** or customise the top-level mapping. It registers `TEntity→TDto` + `TInputDto→TEntity` and returns a builder you chain the after-mapper onto:
  - `.After(...)` — enrich the output DTO after `Entity→DTO` mapping (computed properties, URLs)
  - `.AfterInput(...)` — modify the entity after `InputDto→Entity` mapping
  - `.After<TAfterMapper>()` — separate class when DI is needed; `options.AddAfterMapper<T>()` registers a global one. The class-based overload returns the **untyped** builder (drops `TDto`/`TInputDto`), so `.AfterInput(...)` no longer compiles after it (CS1061) — chain the typed `.After(...)`/`.AfterInput(...)` inline when you need both (e.g. a renamed DTO collection — see [`entities.patterns.md`](./entities.patterns.md) — Renamed DTO property)
- **`AddMapping<TSource, TTarget>()`** — registers one more (usually nested/child) type pair with the mapping engine, **without a member rule**. AutoMapper needs it for every nested pair without a rule (each call is a `CreateMap`). With Mapster the pair maps by convention either way: the call only makes it explicit, which `RequireExplicitMapping` asks for and `Compile()` checks at startup, and it **does not change** what the pair maps to. It is **not** required to project nested related collections.
- **A child type whose shape differs from its entity** (a renamed or computed member) needs a **rule** in the engine's own configuration. The rule applies wherever the pair is mapped, nested inside another DTO included, where an after-mapper runs for the read root only:

<!-- no-compile -->
```csharp
options.UseMapsterMapping(config => config.ForType<OrderLine, OrderLineDto>()
    .Map(dto => dto.Qty, line => line.Quantity));
// AutoMapper: options.UseAutoMapper((sp, cfg) => cfg.CreateMap<OrderLine, OrderLineDto>()
//     .ForMember(dto => dto.Qty, o => o.MapFrom(line => line.Quantity)));
```

  ⚠️ **AutoMapper:** a pair with a rule gets no `UseMapping`/`AddMapping`. That call is a later, plain `CreateMap` of the same pair, which replaces the rule without an error. The input pair of a skipped `UseMapping` then goes in the callback too, and mapped endpoints (`MapEntityEndpoints`) need the entity's DTOs declared with `e.Endpoints(o => o.UseDtos<TDto, TInputDto>())`: with neither `UseMapping` nor `UseDtos`, mapping them throws.

#### Hand-written maps, without a mapping library

`options.UseManualMapping()` (`using Regira.Entities.DependencyInjection.Mapping;`, no extra package) maps with the app's own code only. Choose it when the app wants every mapping explicit in the entity configuration, or wants compile-time generated maps; otherwise keep Mapster. It is one mapper for the whole app: nothing maps by convention, so **every** entity with DTOs passes its maps.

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

- **Nested DTOs are written out in the entity's own map**; no `AddMapping` for them. Lists map item by item; a map for an entity also serves its derived types.
- ⚠️ **`toEntity` sets `Id` and every member the input carries.** A forgotten member is saved as its default on every `PUT` and `PATCH` (unless `[ServerOwned]`), and a forgotten `Id` makes `POST /save` insert. The compiler reports neither.
- **`toInput`** (third argument, optional) is what a `PATCH` merges into. Pass it when an input member has another name than its entity member: without it that member is cleared by a `PATCH` that leaves it out (a related collection is not: `null` reads as "not sent"). ⚠️ Set every other member in it: one `toInput` forgets is cleared by each `PATCH` that leaves it out, and passing `toInput` turns the startup warning off for the entity. The row it receives is read with no includes flag, so build a reference from its foreign key (`order.CustomerId`), not from the navigation.
- **Attachments:** the default DTOs of `int`-keyed attachments are mapped by the library, `Uri` included; a link with another key type needs maps of the app's own. In an owner's map use `a.ToDto()` and `i.ToEntity<OrderAttachment>()` (`using Regira.Entities.Mapping;`). App-specific attachment DTOs: `a.UseMapping<TDto, TInputDto>(toDto, toEntity)` on the attachment builder.
- `.After(...)` / `.AfterInput(...)` chain as with an engine. `e.AddMapping<TSource, TTarget>(map)` serves a pair the app maps through `IEntityMapper` itself; `Map(source, target)` onto an existing object throws `NotSupportedException`.
- Passing a map without `UseManualMapping()` throws at registration. A DTO pair without a map is a startup-validation **error**, and so is a mapping engine registered after `UseManualMapping()` (the last mapper runs for every entity, so the maps never would). An `IEntityMapper` that decorates the manual one by replacing its registration turns both checks off.

**Generated maps (Mapperly):** add `Riok.Mapperly` to the project holding the mapper and pass its static methods. It warns at build time for each unmapped member (RMG012, RMG020), the check hand-written maps lack:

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

> ⚠️ **An after-mapper runs for the read root only** (§Step 7): the same DTO nested inside another entity's projection is mapped without it. So a computed field that must also appear on, say, a `PersonCoreDto` carried by every `TicketDto` cannot come from an after-mapper — put it on the entity as a `[NotMapped]` getter and let Mapster project it. The failure is silent in the worst way: the field populates on `/people` and is blank on every ticket row, board card and comment, and nothing — compiler, DI validation, or a single-page smoke test — reports it.

> **Empty nested collection in a response?** That is almost always a missing **`Includes`** (the navigation was never loaded from the database), **not** a missing mapping — see §Step 4 and Troubleshooting. Check `e.Includes(...)` before touching the mapping.

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Additional Patterns > Mapping / AfterMapper

---

## Steps 11–15 — Register, expose and verify

*Never skipped. Steps 12–13 are where the generics must line up (register = N, controller = N+2, inject = N) and Step 15 is the only place a wrong pipeline actually shows.*

### Step 11: Update DbContext

Add `DbSet<YourEntity>` and configure any relationships in `OnModelCreating`.

> **Any `IArchivable` entity? Nothing to add here** — `UseEntities<TContext>(e => e.UseDefaults())` wires the archived query filter into the context's options (Step 12), and it is applied after everything `OnModelCreating` configured. ⚠️ Two cases still need a call: a `DbContext` you construct yourself (`new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()…Options)` — tests, design-time factory, seeding tool) takes `.AddArchivedQueryFilter()` on those options, and a setup that opted out of `DbContextWiring.ArchivedQueryFilter` ends `OnModelCreating` with `modelBuilder.SetArchivedQueryFilter()` (`Regira.Entities.EFcore.Extensions`) instead — after your own `HasQueryFilter(...)` calls, exactly once. Startup validation reports a model that ends up without the filter as an error naming the entity. Full round-trip: [`entities.patterns.md`](./entities.patterns.md) → Soft Delete.

> **Then expect an EF warning (`net10.0`) — and read it before suppressing it.** Because a real query filter is installed there, EF logs one `PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning` per relationship whose required principal is `IArchivable` — *"Entity 'Order' has a global query filter defined and is the required end of a relationship with 'OrderLine'"*. On **`net8.0` it cannot appear at all** (no filter is installed there), so don't go looking for it.
>
> ⚠️ **The warning is benign for an aggregate parent and a silent data bug for reference data.** The filter propagates into `Include(...)`, and where the navigation is required EF composes it as an inner join — so the dependents drop out of **items** while the **count** query (no includes, no join) still counts them. For `Order` → `OrderLine` that is the intent. For a `Category` that fifty separately-registered `Asset` rows point at, archiving one silently removes those fifty from every list while `/search` keeps reporting them: short pages, no error, nothing logged. **Reference data behind a required FK should not be `IArchivable`** — use a real `DELETE` with `OnDelete(Restrict)` (→ 409 while in use), or make the FK optional. Startup validation warns on that shape; the aggregate-parent case is the one the golden path's startup-warning checkpoint expects. Full decision table: [`entities.patterns.md`](./entities.patterns.md) → Soft Delete.
>
> Once you have confirmed it is an aggregate parent, silence it where the context is registered (the options builder, not `OnModelCreating`):
>
> <!-- no-compile -->
> ```csharp
> using Microsoft.EntityFrameworkCore.Diagnostics; // CoreEventId
>
> builder.Services.AddDbContext<AppDbContext>(opt => opt
>     .UseSqlite(cs)
>     .ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning)));
> ```
>
> The ignore covers every such pair in the context, reference data included. Regira's startup validation (net10.0) still reports each separately registered dependent behind a required foreign key that has no query filter of its own; an `IArchivable` dependent's own archived filter does not count, since it hides the dependent's archived rows, not those of an archived parent.
>
> **Mirror the parent's archived filter onto a dependent?** Per dependent:
>
> | The dependent… | Mirror `HasQueryFilter(x => !x.Parent!.IsArchived)`? |
> |---|---|
> | is queried **directly** (own endpoint, `/search`, an aggregate over it) and is **one hop** from the parent | **Yes** — otherwise its `count` and `items` disagree. No `?archived=` opt-in lifts it (the opt-in acts on the queried `IArchivable` entity only), so rows that must stay readable after the parent is archived call for keeping the parent out of their reads instead — [`entities.patterns.md`](./entities.patterns.md) → Soft Delete |
> | is reached **only** through the parent's `Include(...)` | **No** — the parent's filter already removed it |
> | sits **two hops** away (`!x.Session!.Event!.IsArchived`) | **No** — needs `APPLY`, which SQLite lacks. Filter explicitly in the queries that care |
>
> It never collides with the named archived filter. On a dependent that is not `IArchivable` there is nothing to collide with; on one that is (a list item archived on its own), the anonymous `HasQueryFilter(x => !x.Parent!.IsArchived)` is kept beside the archived filter as the named `Regira:Model` filter and applies as written — [`entities.patterns.md`](./entities.patterns.md) → Soft Delete.
>
> ⚠️ **A mirrored filter leaves the dependent's own routes.** EF inlines it into every correlated `Any(x => …)`
> over that entity from anywhere else — including the parent's search (`Assignments.Any(a => a.ReturnedOn == null)`).
> One hop inlines as a join and is safe in that position; two hops is the `APPLY`. So **after adding one, re-run
> the endpoints that filter the parent by `Any(...)` over it** — that is where a two-hop mistake surfaces.
>
> ⚠️ A mirrored filter also hides the rows from the **parent's own** aggregate recompute, which runs while the parent is still archived — so restoring the parent zeroes a computed total, with a 200 and no error. Any prepper summing such a dependent needs `IgnoreQueryFilters()`, scoped by the parent FK: [`entities.patterns.md`](./entities.patterns.md) § Aggregates over a non-owned child collection.

> **→ See:** [`entities.examples.md`](./entities.examples.md) — DbContext

### Step 12: Configure Entities

Use `.For<TEntity, ...>(...)` to register each entity and configure its services. The generic type arguments determine which features are enabled and which base controller to use.
Child entities configured with `e.Related()` don't need their own `.For<>()` registration.

Before writing the controller, verify the `.For<>()` registration and controller pairing in [`entities.signatures.md`](./entities.signatures.md). The controller must mirror the registration generics exactly.

> **→ See:** [`entities.examples.md`](./entities.examples.md) (All entities)

### Step 13: Configure Web Endpoints

Use `EntityControllerBase`. The generic type arguments on the controller must **exactly match** the type arguments used in `.For<>()`. 
The controller can add `TDto` and `TInputDto` on top. A wrong arity **compiles** — it only surfaces at
startup DI validation (enable `ValidateOnBuild`, see `entities.setup.md`), so copy the pairing from the
table below rather than reasoning it out.

> **Writing something that is not CRUD? Read the matching pattern first.** An **export** of the rows an overview
> lists → [`entities.patterns.md`](./entities.patterns.md) § Cross-entity aggregates & report endpoints → *Export what
> the overview shows*: through the entity service, filters and row security included. A **dashboard or report**
> aggregate → the same section: its `DbContext` query **bypasses the entity pipeline**, so the row-security predicate
> an `IGlobalFilteredQueryBuilder` would have applied is yours to repeat — omitting it is a data leak that compiles,
> type-checks and returns 200.
> A **state transition** (submit/approve/reject) → same file, *Domain actions on an entity resource*.

> **No controllers at all?** `app.MapEntityEndpoints()` maps every `For<>()` registration as minimal-API endpoints with
> this route table — opt-in, for an app that wants no controller classes. Each mapped entity declares its DTO pair with
> `UseMapping<TDto, TInputDto>()`, since there is no controller to name it: [`entities.patterns.md`](./entities.patterns.md)
> § Mapped entity endpoints (no controllers).

> **`EntityControllerBase` lives in `Regira.Entities.Web.Controllers.Abstractions`.** A bare
> `using Regira.Entities.Web.Controllers;` is **not** enough — the base class is in the `.Abstractions`
> child namespace and the controller won't resolve (CS0246) without it. See
> `get_package(id: "Regira.Entities.Web", section: "entities.web.namespaces")` for the exact `using` set
> (this guide ships with `Regira.Entities.Web` and is served over MCP only — it does not extract locally).

> **Keep controller routes resource-relative and spell the resource** — `[Route("products")]` — then apply a shared `api` base **once** at host/app level so it stays configurable (`app.UsePathBase`, reverse proxy, or `UseCentralRoutePrefix`). Avoid the `[controller]` token: it expands to the class-name stem, so a `SupplierController` serves `/Supplier`, not the kebab-case plural `/suppliers` the SPA calls — a 404 on every request for that entity. See [`entities.setup.md`](./entities.setup.md) — API route prefix.

| `.For<>()` registration | Required controller base | Inject as (outside a controller) |
|---|---|---|
| `.For<TEntity>()` | `EntityControllerBase<TEntity, TDto, TInputDto>` | `IEntityService<TEntity>` |
| `.For<TEntity, TKey>()` | `EntityControllerBase<TEntity, TKey, SearchObject<TKey>, TDto, TInputDto>` | `IEntityService<TEntity, TKey, SearchObject<TKey>>` |
| `.For<TEntity, TKey, TSearchObject>()` | `EntityControllerBase<TEntity, TKey, TSearchObject, TDto, TInputDto>` | `IEntityService<TEntity, TKey, TSearchObject>` |
| `.For<TEntity, TSearchObject, TSortBy, TIncludes>()` | `EntityControllerBase<TEntity, TSearchObject, TSortBy, TIncludes, TDto, TInputDto>` | `IEntityService<TEntity, TSearchObject, TSortBy, TIncludes>` |
| `.For<TEntity, TKey, TSearchObject, TSortBy, TIncludes>()` | `EntityControllerBase<TEntity, TKey, TSearchObject, TSortBy, TIncludes, TDto, TInputDto>` | `IEntityService<TEntity, TKey, TSearchObject, TSortBy, TIncludes>` |

> ⚠️ `.For<>()` takes **N** type arguments; the matching controller base takes **N+2** (it appends optional `TDto` and `TInputDto`). A wrong count compiles but fails at DI startup validation. 
> Controllers resolve `IEntityService<>` from `HttpContext.RequestServices` at runtime — not via constructor injection. The "Inject as" column applies when resolving the service manually outside a controller, e.g. `scope.ServiceProvider.GetRequiredService<IEntityService<...>>()`.

**Alignment card — the three generic lists must match (register = N, controller = N+2, inject = N).** Copy one tier:

<!-- no-compile -->
```csharp
// ── SIMPLE (no TSortBy/TIncludes) ──
e.For<Product, int, ProductSearchObject>(/* … */);                                  // register (N=3)
class ProductController : EntityControllerBase<Product, int, ProductSearchObject, ProductDto, ProductInputDto>; // controller (N+2)
IEntityService<Product, int, ProductSearchObject>                                   // inject (N)

// ── COMPLEX (typed TSortBy + TIncludes) ──
e.For<Order, int, OrderSearchObject, OrderSortBy, OrderIncludes>(/* … */);                                  // register (N=5)
class OrderController : EntityControllerBase<Order, int, OrderSearchObject, OrderSortBy, OrderIncludes, OrderDto, OrderInputDto>; // controller (N+2)
IEntityService<Order, int, OrderSearchObject, OrderSortBy, OrderIncludes>                                   // inject (N)
```

> **`IEntityService<TEntity, TKey>` is always registered** by every `.For<>()` overload (alongside the fully-typed interface in the table). It is the safe, universal interface to inject or resolve manually when seeding or resolving outside a controller — e.g. `scope.ServiceProvider.GetRequiredService<IEntityService<Supplier, int>>()`. When unsure which interface a registration exposes, use `IEntityService<TEntity, TKey>`.
>
> **Bare `IEntityService<TEntity>` shortcut (no `TKey`)** is registered **only** by `.For<TEntity>()` and the complex int `.For<TEntity, TSearchObject, TSortBy, TIncludes>()`. Do **not** rely on it for `.For<TEntity, int>()` or `.For<TEntity, int, TSearchObject>()` registrations — those expose `IEntityService<TEntity, int>` (and the fully-typed interface), not the bare shortcut. Attempting to resolve `IEntityService<TEntity>` there throws `No service for type IEntityService<TEntity>` at runtime.

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Controllers

**Endpoints provided out of the box:**

| Method | Route | Action | Availability |
|---|---|---|---|
| `GET` | `/{id}` | Details | All |
| `GET` | `/` | List | All |
| `GET` | `/search` | Search (with count) | All |
| `POST` | `/list` | List (body, batch) | **Complex only** ¹ |
| `POST` | `/search` | Search (body, batch) | **Complex only** ¹ |
| `POST` | `/save` | Save (upsert) | All |
| `POST` | `/` | Create — by default the same upsert as `/save`: a body carrying a stored `Id` updates that row, and one carrying an `Id` no row has answers 404 ³ | All |
| `PUT` | `/{id}` | Modify — full update, all fields required | All |
| `PATCH` | `/{id}` | Patch — partial update (JSON Merge Patch, RFC 7386) | All |
| `DELETE` | `/{id}` | Delete — ⚠️ **soft-delete on `IArchivable`** ² | All |

² An `IArchivable` entity has no hard-delete endpoint: `DELETE /{id}` sets `IsArchived = true` and the row survives, with the same 200 and the same affected count. Archived rows then disappear from `GET /` and `GET /search`, and `GET /{id}` 404s — so **restore depends on keeping `IsArchived` on `TInputDto`** (Step 5). Full route contract: [`entities.patterns.md`](./entities.patterns.md) → Soft Delete.

³ So a caller allowed to `POST` can update any row it can name, whatever secures `PUT`. Where creating and updating are
different rights, make `POST` create-only — `e.Endpoints(o => o.CreateOnly = true)`, or `protected override bool
CreateOnly => true;` on the controller — which answers any body that carries an id (stored or not) with a 400 on `Id`, so only server-assigned keys are created, and give `PUT`,
`PATCH` and `POST /save` (still an upsert) their own policy: `o.RequireAuthorization(EntityEndpoint.Modify, "Editors")`,
or an `[Authorize(Policy = …)]` on the overridden controller action.

¹ The **body/batch** overloads (accept a `TSearchObject[]`) plus typed `?includes=`/`?sortBy=` exist only on *complex* bases (`EntityControllerBase` with `TSortBy` + `TIncludes`). `GET /search` — single search object, returns `count` — is on **every** base, so a simple entity can page too. The body's search objects are united (a row matching any of them); an empty array `[]` lists as `GET` does, through the same global filters, and more than 32 search objects answer 400. A `q` over the keyword limits (§Filtering with Normalized Content and IQKeywordHelper) answers 400 as well.

> **Response envelope.** Responses are wrapped, not bare DTOs: Details → `{ "item": {…} }`; List → `{ "items": [...] }`; Search → `{ "items": [...], "count": N }` (each also carries `duration` in ms). Unwrap `item`/`items` client-side.

> **PATCH vs PUT:** Use `PUT` when the client has the full entity. Use `PATCH` when only a subset of fields should change. The PATCH implementation deserializes the incoming JSON Merge Patch into `TInputDto`, so only fields declared on the input model can be modified. `TInputDto` property names must match `TEntity` property names (camelCase in JSON, PascalCase in C#, which is the STJ default): the merge does not run the mapper, so a renamed member (`Name` ↔ `Title`) is **cleared** by a `PATCH` that leaves it out, whatever rule maps it (a renamed related collection is not: it reads as "not sent"); under `UseManualMapping()` a `toInput` map lifts this (Step 10). Related collections absent from the body are left intact while the entity declares them uninitialized (Step 1) and the merge base leaves them out: the entity is read with no includes flag, so a collection `Includes()` loads on every read is part of the merge base, and a PATCH saves it again through the child input DTO — a child column that DTO leaves out, and not `[ServerOwned]`, is cleared. Gate such an include behind a flag (`includes?.HasFlag(…) == true`), or keep every child column on the child input DTO or `[ServerOwned]`. In 7.0 a PATCH leaves every collection its body does not name alone, and merges into the row without its includes: a property computed from an include is then empty in the merge base. A scalar field **declared on `TInputDto`** but omitted from a PATCH body is preserved too — Merge Patch writes only the keys you send. ⚠️ A `[NotMapped]` member a processor fills is not preserved: the merge base is read without processors, so a declared one (`TagIds`, filled from a join table and synced by a prepper) keeps the value the entity initializes it with. Declare it nullable without an initializer on the entity *and* `TInputDto`, and return from the prepper on `null` (not sent); with `= []` a status-only PATCH removes every row. The merge is one level deep: a nested object in the body replaces the stored one whole, so a field it leaves out is cleared, not kept — send the whole object. The merged input is validated against `TInputDto`'s DataAnnotations first: a failure answers the 400 of a validator's refusal, `errorDetails` included (§Error Handling). A body that is no JSON object answers that 400 too, under the empty key — on a controller also a body that is not JSON at all. The trap is the opposite case: a field the DTO **never declares** maps as `null`/default on every PATCH *and* PUT — see ⚠️ below.

> **⚠️ A field absent from `TInputDto` maps as `null`/default on PATCH *and* PUT.** Server-owned/immutable
> values (`OwnerId` FKs, generated codes, computed totals) silently reset — a `[Required]` column 500s, a
> computed `Total` zeroes. Mark each one `[ServerOwned]` (the Step 5 recipe; the cases needing a prepper or
> a primer instead are in
> [`entities.patterns.md`](./entities.patterns.md) → Server-owned / immutable fields on update).
> **Synced collections invert the failure:** an `Attachments` (or `Related()`) collection the DTO never
> declares maps as `null`, which the sync reads as "not sent" — edits are *ignored*, not reset. Silent
> either way; declare the collection on the DTO (§Attachments step 3).

### Step 14: Setup and add Entity services to DI

> **→ See:** [`entities.setup.md`](./entities.setup.md) — P4: Create the DI Extension Method

### Step 15: Verify at runtime (required)

After wiring up a new entity, always run the application — not just `dotnet build`.
`dotnet build` catches compilation errors. Startup DI validation catches mismatches between `.For<>()` type arguments, `EntityControllerBase<>` generics, and `IEntityService<>` injections — a wrong generic parameter throws at startup rather than silently failing on the first request.

**Runtime checklist (Scalar / `curl`) — catches what a build cannot:**
1. The app **starts** without a DI-validation throw, and logs
   `Regira.Entities: {n} simple / {n} complex registered (simple: …; complex: …)` at `Information`
   (`EntityLicenseStartupLogger`). That line is the **only** confirmation that your §Step 0 classification
   matches what was actually registered — check it before anything else.
2. `GET /{entity}/{id}` returns a **fully populated** DTO — confirm every field serializes (catches field-vs-property DTO bugs) and that nested related collections are present (catches missing `Includes`).
3. `GET /{entity}` and `GET /{entity}/search` return results, and any relation you eager-load appears on **List/Search rows** (not only on `Details`); on complex entities also check the batch `POST /list` / `POST /search`.
4. `POST`/`PUT` round-trips, including any child collections synced via `Related()`.

**Golden path — prove server-owned/computed fields survive a partial update** (the failure a build never catches):

```bash
BASE=http://localhost:5000/orders
# 1. create — note the returned id, Code, and Total
curl -s -X POST $BASE -H 'Content-Type: application/json' \
     -d '{"customerId":"<guid>","orderLines":[{"productId":1,"quantity":2}]}'
# 2. PATCH only status — send nothing else
curl -s -X PATCH $BASE/1 -H 'Content-Type: application/json' -d '{"status":"Shipped"}'
# 3. re-read
curl -s $BASE/1
```

Expected: `Code` and `Total` are unchanged from step 1 (not `null`/`0`) and `status` is now `Shipped` — if either reset, a server-owned field is missing its `[ServerOwned]` declaration (Step 5). Verify seeded data **through the API** (`GET /{entity}/search`), never by the `.db` file size.

**Assert your seed data's domain invariants with a query, not by eyeballing a page.** Name each rule the data must satisfy ("every asset whose status is *In use* has a holder"; "every event has at least one session"), then prove it with a search that must return `count: 0` — `GET /assets/search?statusId=3&isAssigned=false`. This is the one class of bug a green build, a green type-check *and* a passing round-trip all miss: the generator loop that skips a case leaves data that is individually valid and collectively wrong, and it only shows up as something looking odd on a page nobody scrolled to.

**Then check the *distributions*, not only the invariants.** An invariant catches the rule you thought of; a ratio catches the one you didn't. Count each state your UI visualises — a bucket sitting at **0 % or 100 % of its population is a generator bug**, however plausible each individual row is. The classic shape is a date derived from a uniformly-spread `Created` against a much shorter SLA or due window: every row is defensible and every open item is overdue, which makes the badge, the filter and the dashboard tile meaningless. Derive such dates relative to each row's own window instead, and re-count.

**Finally, read twenty whole rows** — `GET /{entity}/search?pageSize=20`, every column. A ratio proves a bucket is *populated*, never that a row makes *sense*: columns drawn from independent pools are each well-distributed and jointly absurd (*"Lenovo MacBook Pro"*), and a date can sit inside a healthy 41 % bucket and still be seven years stale. Draw correlated columns as tuples. Neither defect is reachable by counting, and both are obvious on sight.

Rows scoped to a user/tenant, or endpoints gated by role? One more check applies — §Security & Authorization → *Verify per identity*.

---

## Seeding via IEntityService

**Write** the seed through the services, not the DbContext, so preppers, primers and validators run (no controller, so the usual gotchas are yours to handle). Reads are another matter: the keys of an earlier wave, a detached re-read and pending counts come from the `DbContext` directly, as the bullets below show.

> **Three traps:** name the token — `List(null, token: token)` — or it binds as the *search object* and filters nothing; `SaveChanges()` clears the change tracker (saved entities detach); `e.Related()` owned/join rows have no service of their own.

- **Seed between `builder.Build()` and `app.Run()`.** `app.Run()` blocks until shutdown, so seeding code placed after it never executes — and the app looks empty with no error anywhere.
- **Reactors fire for seeded rows too** — every committed save runs them, so a reactor that mails on create mails every seeded row. There is no built-in switch: pause them around the seeder's `SaveChanges()`, as *Pause them for one call* (§Reactors) shows. A job and a seeder run outside a request, in the host's culture; a reactor runs in the culture of whatever saved — the request's for an API save, the host's during seeding. Set `CultureInfo.DefaultThreadCurrentCulture` at startup, or pass a culture to `ToString`, when they format dates or numbers (HTML for a PDF or a mail included).
- Every `.For<>()` registers `IEntityService<TEntity, TKey>` — resolve that shape (e.g. `IEntityService<Product, int>`) in a scope for seeding/jobs, whatever the builder overload.
- A job that wants one endpoint's answer — DTO in, re-read DTO out — sends that endpoint's request instead: [`entities.patterns.md`](./entities.patterns.md) → *Entity operations outside a controller*.
- On that universal interface, `List`/`Count` take `object? so` **first** — a positionally-passed `CancellationToken` binds as the *search object* and silently filters nothing. Name the token: `List(null, token: token)`.
- It does **not** auto-persist — call `await service.SaveChanges()` yourself.
- Bulk: loop `await service.Add(item)` (⚠️ **preppers and validators run per item**, so one that queries makes the loop N+1 — load its lookups once, through a scoped service), then `SaveChanges()` **once** — see [`entities.patterns.md`](./entities.patterns.md) → Bulk insert / update. Standard EF auto-increment rules apply, so flush a parent batch before assigning `child.ParentId = parent.Id`.
- This `SaveChanges()` **clears the change tracker** (unlike stock EF Core) — saved entities detach. To touch an earlier wave again, re-`Modify()` it first.
- ⚠️ **Re-read that earlier wave detached and without navigations** — `db.Invoices.AsNoTracking().ToListAsync()`, then `Modify` each. **`Details(id)` is the wrong reader here:** it applies every registered `Includes(...)`, so each row arrives carrying its own copy of a shared principal. The write reduces an undeclared reference to its key, but a copy reached through a `[WriteNested]` navigation is attached, and the second one throws *"The instance of entity type 'X' cannot be tracked because another instance with the same key value is already being tracked."* This is the natural last wave of any seed that has a derived aggregate to settle (§ Aggregates over a non-owned child collection), so it is where the crash lands.
- **Reference earlier waves by foreign key, not by navigation object.** Those rows are detached once the tracker clears: the write reduces `item.Shopper = shopper` to its key, but through a `[WriteNested]` navigation it re-adds that instance as a *new* graph member and the wave dies on `UNIQUE constraint failed: Shoppers.Id`. Read the keys you need (`.AsNoTracking()`, select the id) and assign `item.ShopperId = id`. Reserve navigation objects for children genuinely created in the same wave.
- **Owned/join rows have no service of their own** — a collection managed by `e.Related()` (m2m join, hierarchy join) can't be seeded through the service loop. Seed it through the owning parent's navigation, or via the `DbContext` for a standalone join — see [`entities.patterns.md`](./entities.patterns.md) → *Seeding owned / join rows*.
- **Uniqueness checks within one wave must be in-memory.** Rows still queued in the change tracker are invisible to a database query — an `AnyAsync(...)` dedupe check passes and the wave then dies on a `UNIQUE` constraint at `SaveChanges()`. Dedupe a wave with a `HashSet` of keys instead.
- **Counts within one wave too** (capacity caps, quota fills): a service `Count()` cannot see queued rows either, and `DbSet.Local` with an `Id == 0` filter miscounts once earlier flushes assigned ids. Count pending rows with `dbContext.ChangeTracker.Entries<T>().Count(e => e.State == EntityState.Added)` plus the persisted count. ⚠️ `Entries<T>()` runs `DetectChanges()` over the whole tracker on every call, so a validator or prepper that counts this way per row is quadratic in the wave (minutes for ten thousand rows): keep the count in the seeding loop, or turn `ChangeTracker.AutoDetectChangesEnabled` off around the read.
- **The tracker clears on success only.** A **failed** `SaveChanges()` (e.g. `EntityConstraintException`) leaves every entry tracked — stock EF Core semantics — so you can fix or remove the offending entity and retry the same call; entities from the failed wave are **not** silently dropped. Only a successful save clears the tracker (the deliberate deviation from stock EF Core).

---

## Custom Entity Services

### Using EntityWrappingServiceBase

- Delegates all calls to an inner `IEntityService`; override only what you need
- Register via `e.UseEntityService<MyCustomEntityService>()` to replace the default repository
- ⚠️ Prevent circular dependencies when injecting the parent `EntityService`
- `Save(item)` routes to this service's own `Add`/`Modify` (based on `IEntity.IsNew()`), so put create/update wrapping logic in `Add`/`Modify` — the controller write path calls `Save()`, not `Add()` directly

**Who flushes what, when.** `Add`/`Modify`/`Save` only **track** changes; the controller flushes once, calling `service.Save(item)` then `service.SaveChanges()` (PUT, PATCH and POST all end in that same pair). Inside an override:

- ⚠️ **`base.Modify(item)` returns the *detached pre-modification original*** (the write service detaches it to attach `item` in its place). Read it for old values; mutating it persists nothing. Mutate `item` instead — it is the tracked instance.
- **Side effects on other rows need tracked entities.** Every framework read (`Details`, `List`) is no-tracking, so "load a sibling via the service, change it, rely on the controller's flush" silently persists nothing. Query the injected `DbContext` directly (tracked), or call `await SaveChanges()` yourself after staging the extra change.
- `SaveChanges()` flushes **and clears the tracker** (success only) — anything staged after a flush needs its own flush.

Examples:
- Caching: Wrap the default `EntityRepository` with `IMemoryCache`.
  - Override `Details(id)` — check the cache first, then call `base.Details(id)` and store the result
  - Override `Save(item)` (and `Remove(item)` if needed) — call base, then invalidate the cache entry
- Security: e.g. modify the SearchObject using business rules to automatically filter results based on user permissions, without needing to add extra filters on every endpoint.

**Registration:**
- `e.AddTransient<IProductService, ProductService>()` — enables typed injection by interface
- `e.UseEntityService<ProductService>()` — replaces the default `EntityRepository` as `IEntityService` for the entity
- `UseEntityService`, `HasRepository` and `HasManager` register the class under every service, repository or manager
  interface of the entity it implements. It has to implement the one its `For<>()` shape resolves through — derive a
  repository from the `EntityRepository` with the same type arguments (`EntityRepository<Product>` for
  `For<Product>()`). One short of it, an `EntityRepository<Product, int>` on `For<Product>()`, is refused at
  registration with an `InvalidOperationException` naming the missing interface, since the default would replace it.

> **→ See:** [`entities.signatures.md`](./entities.signatures.md) — EntityWrappingServiceBase
> **→ See:** [`entities.examples.md`](./entities.examples.md) — Order + OrderLine entities (OrderManager)

### Replacing the repository app-wide

To give **every** entity the same repository behaviour (auditing, caching, a logging hook), derive generic
classes from `EntityRepository` and register them once with `UseRepository()`. Every `For<>()` that names no
repository of its own then uses them, as `IEntityRepository<…>` and as `IEntityService<…>` — `e.AddDefaultService()`
registers them too; `e.HasRepository<T>()` and `e.UseEntityService<T>()` still win per entity.

A type is matched to a `For<>()` by its **number of type parameters**, mirroring the `EntityRepository` it
derives from — so write one class per shape the app registers:

| `For<>()` shape | Derive from |
|---|---|
| `For<TEntity>()` (int key) | `EntityRepository<TEntity>`, or the 2-parameter class closed over `int` plus `IEntityRepository<TEntity>` (below) |
| `For<TEntity, TKey>()` | `EntityRepository<TEntity, TKey>` |
| `For<TEntity, TKey, TSearchObject>()`, `WithAttachments()`, the link of each `HasAttachments()` | `EntityRepository<TEntity, TKey, TSearchObject>` |
| `For<TEntity, TSearchObject, TSortBy, TIncludes>()` | `EntityRepository<TEntity, TSearchObject, TSortBy, TIncludes>` |
| `For<TEntity, TKey, TSearchObject, TSortBy, TIncludes>()` | `EntityRepository<TEntity, TKey, TSearchObject, TSortBy, TIncludes>` |

```csharp
using Microsoft.Extensions.Logging;
using Regira.Entities.EFcore.Services;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Services.Abstractions;

public class AppRepository<TEntity, TKey>(
    IEntityReadService<TEntity, TKey, SearchObject<TKey>> readService,
    IEntityWriteService<TEntity, TKey> writeService,
    ILogger<AppRepository<TEntity, TKey>> logger)
    : EntityRepository<TEntity, TKey>(readService, writeService)
    where TEntity : class, IEntity<TKey>
{
    public override async Task Remove(TEntity item, CancellationToken token = default)
    {
        logger.LogInformation("Removing {Entity} {Id}", typeof(TEntity).Name, item.Id);
        await base.Remove(item, token);
    }
}

// The int-key shape most For<TEntity>() registrations use: the 2-parameter class closed over int
public class AppRepository<TEntity>(
    IEntityReadService<TEntity, int, SearchObject<int>> readService,
    IEntityWriteService<TEntity, int> writeService,
    ILogger<AppRepository<TEntity, int>> logger)
    : AppRepository<TEntity, int>(readService, writeService, logger), IEntityRepository<TEntity>
    where TEntity : class, IEntity<int>;
```

The complex shapes follow the same pattern. Their read service is the complex one, carrying the sort and
includes enums, and the int-key shape is again the full class closed over `int`:

```csharp
using Microsoft.Extensions.Logging;
using Regira.Entities.EFcore.Services;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Services.Abstractions;

public class AppRepository<TEntity, TKey, TSearchObject, TSortBy, TIncludes>(
    IEntityReadService<TEntity, TKey, TSearchObject, TSortBy, TIncludes> readService,
    IEntityWriteService<TEntity, TKey> writeService,
    ILogger<AppRepository<TEntity, TKey, TSearchObject, TSortBy, TIncludes>> logger)
    : EntityRepository<TEntity, TKey, TSearchObject, TSortBy, TIncludes>(readService, writeService)
    where TEntity : class, IEntity<TKey>
    where TSearchObject : class, ISearchObject<TKey>, new()
    where TSortBy : struct, Enum
    where TIncludes : struct, Enum
{
    public override async Task Remove(TEntity item, CancellationToken token = default)
    {
        logger.LogInformation("Removing {Entity} {Id}", typeof(TEntity).Name, item.Id);
        await base.Remove(item, token);
    }
}

// For<TEntity, TSearchObject, TSortBy, TIncludes>(): the 5-parameter class closed over int
public class AppRepository<TEntity, TSearchObject, TSortBy, TIncludes>(
    IEntityReadService<TEntity, int, TSearchObject, TSortBy, TIncludes> readService,
    IEntityWriteService<TEntity, int> writeService,
    ILogger<AppRepository<TEntity, int, TSearchObject, TSortBy, TIncludes>> logger)
    : AppRepository<TEntity, int, TSearchObject, TSortBy, TIncludes>(readService, writeService, logger),
        IEntityRepository<TEntity, TSearchObject, TSortBy, TIncludes>
    where TEntity : class, IEntity<int>
    where TSearchObject : class, ISearchObject<int>, new()
    where TSortBy : struct, Enum
    where TIncludes : struct, Enum;
```

A complex class serves only its own shape, not the simple ones, so an app with both kinds registers both.

<!-- no-compile -->
```csharp
services.UseEntities<AppDbContext>(o =>
{
    o.UseDefaults();
    o.UseRepository(typeof(AppRepository<>), typeof(AppRepository<,>),
        typeof(AppRepository<,,,>), typeof(AppRepository<,,,,>));
})
    .For<Product>()                 // AppRepository<Product>
    .For<Category, Guid>()          // AppRepository<Category, Guid>
    .For<Invoice, InvoiceSearchObject, InvoiceSortBy, InvoiceIncludes>()   // AppRepository<Invoice, InvoiceSearchObject, …>
    .For<Order>(e => e.HasRepository<OrderRepository>());   // its own repository wins
```

- Pass each type **unbound** (`typeof(AppRepository<,>)`); a closed type, an abstract one or one that implements
  no `IEntityRepository` throws `ArgumentException` at the call.
- The type must cover the entities it is closed over: a constraint an entity fails (`where TEntity : IArchivable`),
  or a missing interface of the `EntityRepository` it replaces, throws `InvalidOperationException` at that
  `For<>()`, naming the entity. Give such an entity its own repository with `e.HasRepository<T>()`.
- A `For<>()` whose shape has no type keeps the default `EntityRepository`; startup validation warns, naming
  the entities. Keep one on the default deliberately with `e.HasRepository<EntityRepository<…>>()`.
- `UseRepository()` applies to the `For<>()` calls after it, across every `UseEntities()` call on the service collection.
- A custom read override on an `IArchivable` entity follows the same rule as `HasRepository<>()`: override both
  `Details` overloads ([`entities.patterns.md`](./entities.patterns.md) → Soft Delete).

#### Seeing every read and write once

A concern that has to see every call — logging, timing, auditing — overrides every member below. Each member hands
its call straight to the read or write service, so one call reaches one member, with one exception:
`Details(id, archived)` returns `Details(id)` when the filter changes nothing — no filter, or an entity that is not
`IArchivable`. `Save` goes to the write service, which decides between insert and update itself, so it never passes
through the repository's `Add` or `Modify`. A search is two calls, `Count` then `List`, so it shows here twice. To see
each operation once, refused attempts included, use a pipeline behaviour (`entities.patterns` → *Behaviours around
every operation*); it sees only what is sent through `IEntitySender`, so a seeder or job that writes through
`IEntityService` shows only here.

| Members | Shapes | Called by |
|---|---|---|
| `Add`, `Modify`, `Save`, `Remove`, `SaveChanges` | every shape | writes; the generated controllers call `Save` and `Remove` |
| `Details(id)`, `Details(id, archived)` | every shape | a details read; the controllers pass the archived filter |
| `List(TSearchObject?, PagingInfo?)`, `Count(TSearchObject?)` | every shape | a typed search |
| `List(object?, PagingInfo?)`, `Count(object?)` | every shape | a search by an anonymous object: the controllers' save check and delete, the attachment routes |
| `List(IList<TSearchObject?>, IList<TSortBy>, TIncludes?, PagingInfo?)`, `Count(IList<TSearchObject?>)` | complex | the complex search endpoint |

Keep the logic in one class and let each shape's repository call it, as below. The complex `EntityRepository` does
not derive from the simple one, so its class overrides every member again, the two `IList` overloads included.

```csharp
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Regira.DAL.Paging;
using Regira.Entities.EFcore.Services;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Services.Abstractions;

// the shared logic: one place for every repository shape
public static class RepositoryLog
{
    public static async Task<T> Timed<T>(this ILogger logger, string operation, Type entityType, Func<Task<T>> call)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            return await call();
        }
        finally
        {
            logger.LogInformation("{Operation} {Entity} in {Elapsed} ms", operation, entityType.Name, watch.ElapsedMilliseconds);
        }
    }
    public static Task Timed(this ILogger logger, string operation, Type entityType, Func<Task> call)
        => logger.Timed(operation, entityType, async () => { await call(); return true; });
}

public class LoggingRepository<TEntity, TKey>(
    IEntityReadService<TEntity, TKey, SearchObject<TKey>> readService,
    IEntityWriteService<TEntity, TKey> writeService,
    ILogger<LoggingRepository<TEntity, TKey>> logger)
    : EntityRepository<TEntity, TKey>(readService, writeService)
    where TEntity : class, IEntity<TKey>
{
    private static readonly Type Entity = typeof(TEntity);
    // Details(id, archived) hands over to Details(id) unless the filter applies, so it logs only when it does not
    private static readonly bool IsArchivable = typeof(IArchivable).IsAssignableFrom(typeof(TEntity));

    public override Task<TEntity?> Details(TKey id, CancellationToken token = default)
        => logger.Timed("Details", Entity, () => base.Details(id, token));
    public override Task<TEntity?> Details(TKey id, ArchivedFilter? archived, CancellationToken token = default)
        => archived.HasValue && IsArchivable
            ? logger.Timed("Details", Entity, () => base.Details(id, archived, token))
            : base.Details(id, archived, token);
    public override Task<IList<TEntity>> List(SearchObject<TKey>? so = null, PagingInfo? pagingInfo = null, CancellationToken token = default)
        => logger.Timed("List", Entity, () => base.List(so, pagingInfo, token));
    public override Task<long> Count(SearchObject<TKey>? so, CancellationToken token = default)
        => logger.Timed("Count", Entity, () => base.Count(so, token));
    public override Task<IList<TEntity>> List(object? so, PagingInfo? pagingInfo, CancellationToken token = default)
        => logger.Timed("List", Entity, () => base.List(so, pagingInfo, token));
    public override Task<long> Count(object? so, CancellationToken token = default)
        => logger.Timed("Count", Entity, () => base.Count(so, token));

    public override Task Add(TEntity item, CancellationToken token = default)
        => logger.Timed("Add", Entity, () => base.Add(item, token));
    public override Task<TEntity?> Modify(TEntity item, CancellationToken token = default)
        => logger.Timed("Modify", Entity, () => base.Modify(item, token));
    public override Task Save(TEntity item, CancellationToken token = default)
        => logger.Timed("Save", Entity, () => base.Save(item, token));
    public override Task Remove(TEntity item, CancellationToken token = default)
        => logger.Timed("Remove", Entity, () => base.Remove(item, token));
    public override Task<int> SaveChanges(CancellationToken token = default)
        => logger.Timed("SaveChanges", Entity, () => base.SaveChanges(token));
}

public class LoggingRepository<TEntity, TKey, TSearchObject, TSortBy, TIncludes>(
    IEntityReadService<TEntity, TKey, TSearchObject, TSortBy, TIncludes> readService,
    IEntityWriteService<TEntity, TKey> writeService,
    ILogger<LoggingRepository<TEntity, TKey, TSearchObject, TSortBy, TIncludes>> logger)
    : EntityRepository<TEntity, TKey, TSearchObject, TSortBy, TIncludes>(readService, writeService)
    where TEntity : class, IEntity<TKey>
    where TSearchObject : class, ISearchObject<TKey>, new()
    where TSortBy : struct, Enum
    where TIncludes : struct, Enum
{
    private static readonly Type Entity = typeof(TEntity);
    private static readonly bool IsArchivable = typeof(IArchivable).IsAssignableFrom(typeof(TEntity));

    public override Task<TEntity?> Details(TKey id, CancellationToken token = default)
        => logger.Timed("Details", Entity, () => base.Details(id, token));
    public override Task<TEntity?> Details(TKey id, ArchivedFilter? archived, CancellationToken token = default)
        => archived.HasValue && IsArchivable
            ? logger.Timed("Details", Entity, () => base.Details(id, archived, token))
            : base.Details(id, archived, token);
    public override Task<IList<TEntity>> List(TSearchObject? so = null, PagingInfo? pagingInfo = null, CancellationToken token = default)
        => logger.Timed("List", Entity, () => base.List(so, pagingInfo, token));
    public override Task<long> Count(TSearchObject? so, CancellationToken token = default)
        => logger.Timed("Count", Entity, () => base.Count(so, token));
    public override Task<IList<TEntity>> List(object? so, PagingInfo? pagingInfo, CancellationToken token = default)
        => logger.Timed("List", Entity, () => base.List(so, pagingInfo, token));
    public override Task<long> Count(object? so, CancellationToken token = default)
        => logger.Timed("Count", Entity, () => base.Count(so, token));
    // the search endpoint's: several search objects, sorting and includes
    public override Task<IList<TEntity>> List(IList<TSearchObject?> so, IList<TSortBy> sortBy, TIncludes? includes = null, PagingInfo? pagingInfo = null, CancellationToken token = default)
        => logger.Timed("List", Entity, () => base.List(so, sortBy, includes, pagingInfo, token));
    public override Task<long> Count(IList<TSearchObject?> so, CancellationToken token = default)
        => logger.Timed("Count", Entity, () => base.Count(so, token));

    public override Task Add(TEntity item, CancellationToken token = default)
        => logger.Timed("Add", Entity, () => base.Add(item, token));
    public override Task<TEntity?> Modify(TEntity item, CancellationToken token = default)
        => logger.Timed("Modify", Entity, () => base.Modify(item, token));
    public override Task Save(TEntity item, CancellationToken token = default)
        => logger.Timed("Save", Entity, () => base.Save(item, token));
    public override Task Remove(TEntity item, CancellationToken token = default)
        => logger.Timed("Remove", Entity, () => base.Remove(item, token));
    public override Task<int> SaveChanges(CancellationToken token = default)
        => logger.Timed("SaveChanges", Entity, () => base.SaveChanges(token));
}
```

The other shapes are thin: the 1-parameter class is the 2-parameter one closed over `int`, and the 4-parameter
class the 5-parameter one, as in the classes above. An app with a `For<TEntity, TKey, TSearchObject>()` writes the
same overrides on `EntityRepository<TEntity, TKey, TSearchObject>` and can derive the 2-parameter class from that
one, closed over `SearchObject<TKey>`.

---

## Global Services

- Global services apply to **all entities implementing a given interface**.
- They are registered on the `EntityServiceCollectionOptions` (inside `UseEntities()`)
- Global services execute before entity-specific services — order matters

### Global Services (→ see [`entities.examples.md`](./entities.examples.md))

- Filter query builders → Additional Patterns > Global filter query builder
- Preppers (inline) → Setup
- Validators → §Step 8 → Validators (this file). One scoped to an interface or base class checks every entity in its scope wherever it is registered, so this is its place
- Primers → Additional Patterns > Primers
- Reactors → Additional Patterns > Reactors
- Repository → §Custom Entity Services → Replacing the repository app-wide (this file)

### UseDefaults() — What It Registers

`options.UseDefaults()` is a convenience method that registers, in one call:

- **Paging defaults** — `DefaultPageSize = 10`, `MaxPageSize = 100` (override either afterwards). An omitted `pageSize` uses the default; a `pageSize <= 0` opts out and falls back to the max; every request is capped by `MaxPageSize`.
- **UTC date handling** — on by default, one policy per process (`Regira.Utilities.DateTimeDefaults.UseUtc`): timestamps are written as UTC, request-body `DateTime`s are read as UTC by `ConfigureDefaultJsonOptions()` (a local offset is converted, an offset-less value is taken as UTC — so a prepper compares them with `original` on one clock), and the built-in `Created`/`LastModified` filters normalize their inputs. A `DateTime` on your own SearchObject compares as UTC in an EF query (the UTC convention converts the parameter like the column: an offset is converted, an offset-less value is taken as UTC); call `.AsUtc()` (`Regira.Utilities`) before using it in memory. Disable with `e.UseUtc(false)` → values are used as given with `DateTime.Now` timestamps, and the UTC convention's converter goes inert automatically.
- **Default primers** — `HasCreatedDbPrimer`, `HasLastModifiedDbPrimer`, `ArchivablePrimer`, `HasConcurrencyTokenDbPrimer` (timestamps, soft-delete stamping, concurrency-token minting).
- **Automatic DbContext wiring** (`AddDefaultInterceptors()`) — `UseEntities<TContext>()` contributes the primer/normalizer/auto-truncate/reactor interceptors, the UTC date convention, the archived query filter and the concurrency-token convention to the context's options itself, so `AddDbContext` only needs the provider and the `DbContext` needs no Regira call. Matches by assignability: an abstract-base registration (`UseEntities<AppContextBase>()`) also wires derived provider-specific contexts, in any registration order. Fine-grained control via `e.WireDbContext(DbContextWiring …)`: `None` opts out; without `UseDefaults()` use `e.AddDefaultInterceptors()` for the full set or pick pieces à la carte (e.g. `DbContextWiring.PrimerInterceptors`).
- **Default global query filters** — `FilterIdsQueryBuilder`, `FilterArchivablesQueryBuilder`, `FilterHasCreatedQueryBuilder`, `FilterHasLastModifiedQueryBuilder`. These are int-keyed; for full key-typed filtering of a non-int entity also call `AddDefaultGlobalQueryFilters<TKey>()`. The query builder runs one variant per filter family and prefers the key-matching one, so a non-int entity's key-agnostic defaults (the archived opt-ins, timestamp/`Q` filtering) still apply when only the int variant is registered.

  `FilterIdsQueryBuilder` is what a lookup by id rests on: the routes by id (`GET`, `PUT`, `PATCH`, `DELETE {id}`, `POST save` with an id, the attachment routes) read their row through a list by `Id` (`EntityRowLookup.FetchRow`, `Regira.Entities.Services`, for an app's own handlers), which answers the row asked for or fails. Without the filter that list answers any row in scope, so those routes fail with an `InvalidOperationException` naming the missing registration whenever more than the requested row is in scope, rather than act on another row; one exception: a `string` key matches ignoring case and trailing spaces, so when the only row in scope differs from the requested key in no more than that, it is taken for the requested row; a database with one row looks fine, so the startup warning is what catches it. An entity whose own query builder, service or repository applies `SearchObject.Id` needs no global filter for it. A `string` key matches ignoring case and trailing spaces (`EntityRowLookup.SameKey`), as a case-insensitive collation that ignores trailing spaces compares it: a route by `ABC` answers and writes the stored row `abc`, under its stored `Id`. A match an accent-insensitive collation makes (`cafe` for a stored `café`) is not taken: the lookup fails. A query that answers a row twice (a filter that joins without `Distinct()`) fails a lookup by id with a message of its own.

> **Hiding archived rows is part of `UseDefaults()`** (`DbContextWiring.ArchivedQueryFilter`): the `e => !e.IsArchived` EF query filter is wired into the context's options, so archived rows are hidden on every list/count *and* inside included collections without a line in the `DbContext`. The registered query builder translates the opt-ins on top of it — a caller opts in per request with `?archived=included` (both) or `?archived=only` (the recycle bin); flip the app-wide default with `DefaultArchivedFilter = ArchivedFilter.Included` on `UseEntities()`. ⚠️ The wiring reaches contexts resolved from DI only: a hand-constructed `new AppDbContext(options)` takes `.AddArchivedQueryFilter()` on its options builder. Startup validation errors out naming the entity when a model ends up without the filter. Full round-trip: [`entities.patterns.md`](./entities.patterns.md) → Soft Delete.
- **Default entity normalizer** — `DefaultEntityNormalizer` (processes `[Normalized]`).
- **The normalized-content `Q` filter** — `FilterHasNormalizedContentQueryBuilder`, with or without a normalizing configure callback: `UseDefaults(d => d.ConfigureNormalizing(…))` only changes the normalizer's options, for the stored and the query side alike.

> **→ See:** §Quick Reference: Built-in Services (this file) for the full list of registered classes.

---

## Startup validation (Development)

`UseEntities()` registers a hosted service that validates the entity registrations once at host start —
in the Development environment by default. It catches, with actionable messages:

- **Controller ↔ `For<>()` arity mismatches** — an `EntityControllerBase<…>` subclass whose generic
  arguments match no registered `IEntityService<…>` fails startup listing the registered alternatives
  (enabled by `ConfigureDefaultJsonOptions()` or `ValidateEntityControllers()`), plus a missing `IEntityMapper`.
- **Unwired interceptors** — primers/normalizers/reactors registered in DI while the `DbContext` options lack
  the matching interceptor (they would silently never run). Only applies to setups without `UseDefaults()`
  (which auto-wires the interceptors) that also skipped `e.WireDbContext(...)`. Without the reactor interceptor,
  no replaced or deleted attachment file is removed (§Attachments step 6).
- **Ignored `?q=`** (warning) — entities without `IHasNormalizedContent` and either without a custom filter, or
  whose custom filters never read `so.Q`: the check builds their query on an empty in-memory source without `Q`, with
  a word and with a number, on a search object with no other field set, and warns when all three read the same. Handle
  `Q` there (`FilterQ`). It calls each custom filter's `Build` up to three times at startup, so a query that runs inside
  `Build` (a `ToList()` on a `DbContext`) runs then, and a filter that reads `Q` only when another field is set is
  reported. A filter it cannot build that way (a search object without a parameterless constructor, a filter that
  throws) counts as reading `Q`, and the attachment entities Regira's own filters serve are not checked. An entity that
  offers no text search, or whose own service or repository applies `Q`, silences it for itself with
  `UseEntities(o => o.ConfigureValidation(v => v.AllowIgnoredSearch<UserAccount>()))`.
- **Two write paths** (warning) — an entity synced by a parent's `Related()` that also has its own `.For<>()`.
  Supported when the parent's input DTO omits the collection; the validator can't see DTO shapes, so it always
  reports the pairing. Detects top-level `Related()` calls, not ones nested inside a `configure` builder.
- **Attachments the input DTO cannot carry** (warning) — an `IHasAttachments` entity whose input DTO (its
  `UseMapping` one, its entity controller's `TInputDto`, or the one its mapped endpoints bind) declares no `Attachments` collection. Every parent write then maps the collection to `null`
  ("not sent"), so attachment adds/removes/reorders through the owner's own endpoints are silently ignored
  (§Attachments step 3). It can be ignored for an owner whose attachments are written only through its
  attachment routes.
- **Null attachment `Uri`** (warning) — an attachment controller, or an owner's downloads mapped by
  `MapEntityEndpoints()`, is in place while the null resolver is, i.e. `UseAttachmentUris()` was omitted or set on a
  different options instance.
- **Handler override no surface reaches** (warning) — a closed `IEntityRequestHandler` of `DetailsQuery`, `ListQuery`,
  `SearchQuery`, `SaveCommand`, `PatchCommand` or `DeleteCommand` registered for a type list neither the entity's
  controller nor its mapped endpoints send, so the default handler answers in its place
  ([`entities.patterns.md`](./entities.patterns.md) → Replacing one operation for one entity). An attachment request's
  handler is not checked.
- **Entity as its own DTO** (warning) — an `EntityControllerBase<TEntity>` / `EntityControllerBase<TEntity, TKey>`
  subclass, a controller whose `TDto` or `TInputDto` is the entity or derives from it, or mapped endpoints with
  `UseDtos<TEntity, TEntity>()`. Such a surface returns every column of the entity and of every related entity it
  includes, and a `POST`, `PUT`, `PATCH` or `POST save` sets every column of the entity the client sends; `[ServerOwned]`
  guards updates only (`e.ServerOwned(x => x.Code, mintOnCreate)` guards create too). Through an undeclared navigation a nested object
  only sets a foreign key or is refused (Step 5). Declare an output and an input DTO; a prototype or an internal tool that means it silences
  the warning with `UseEntities(o => o.ConfigureValidation(v => v.AllowEntityAsDto = true))`. Production never shows it,
  so check an existing app's controllers.
- **Input member a `PATCH` clears** (warning) — a member of the input DTO that the entity does not have by that name, or
  hides with `[JsonIgnore]`, on a surface that serves `PATCH`. A patch that leaves it out clears what it maps to. Give it
  the entity member's name, pass `toInput` under `UseManualMapping()` (Step 10), or exclude `PATCH` from the mapped
  endpoints. Collections of objects are not judged. A renamed reference (`Client` ↔ `Customer`) clears the foreign key too,
  unless the input also carries that key by the entity's name. It can be ignored for a member that maps to nothing stored.
- **DTO pair without a map** (error) — under `UseManualMapping()`, a pair of a `UseMapping` call, an entity or
  attachment controller or a mapped endpoint that no map was passed for (Step 10).
- **Maps that never run** (error) — a mapping engine registered after `UseManualMapping()` maps every entity instead.
- **No id filter** (warning) — entities that no `FilterIdsQueryBuilder` applies to (no `UseDefaults()` or
  `AddDefaultGlobalQueryFilters()`; `AddDefaultGlobalQueryFilters<TKey>()` for another key type), so a route by id
  fails for them whenever more than the requested row is in scope, and takes the only row in scope for a `string` key
  that differs from it only in case or trailing spaces (§UseDefaults() — What It Registers). It reads the
  registrations, not the query: an entity whose own query builder, service or repository applies `SearchObject.Id`
  is not affected and can ignore it.
- **Shared attachment routes without a rule** (warning) — an `AttachmentControllerBase` subclass that does not
  override `CanAccess`, so its routes refuse every request (§Attachments, step 4). Override `CanAccess` with the app's
  rule, or serve files through the owner-scoped routes and remove the controller.
- **Attachment owner not mapped to `ObjectId`** (warning) — an `IHasAttachments` owner whose attachment
  collection reaches the link through any key but `ObjectId`, typically a shadow key EF invented because the
  owner side was left to conventions. Every link row is saved orphaned: the owner's `Attachments` loads empty and
  `?hasAttachment=true` matches nothing (§Attachments step 5).
- **Archivable reference data behind a required FK** (warning, net10) — an `IArchivable` principal that
  separately registered entities reference through a required FK. Archiving such a row drops the dependents
  from list results while `/search` keeps counting them; the remedies are in
  [`entities.patterns.md`](./entities.patterns.md) → Soft Delete.
- **Out-of-scope global filter** (warning) — a registered global filter whose `TEntity` no registered entity
  satisfies, so it never runs. Usually a scope that names an interface the entity does not implement; when the
  filter guards row access, the rows it was meant to hide are being returned. Regira's built-in filters are not
  checked: `UseDefaults()` registers the whole set whether or not the app has an `IArchivable` (or timestamped,
  or normalized-content) entity, so an inert one carries no signal.
- **Concurrency tokens** — one never compared, never moved, or unable to make the round trip to the client, and
  a `Guid`, an integer, `byte[]`, `DateTime` or `DateTimeOffset` token not declared a version stamp, which is compared as a data column
  ([`entities.patterns.md`](./entities.patterns.md) → Optimistic concurrency).
- **Entity validator no entity is in scope of** (warning) — a validator whose `TScope` no registered entity, nor a
  type deriving from one, is, derives from or implements, so it never runs; typically one scoped to a `Related()`
  child, which is validated through its parent (§Step 8 → Validators). A validator on `Person` with only
  `For<Party>()` is not reported: a `Person` saved through the `Party` service runs it.
- **Write path without the validators** (warning) — an entity with validators in scope (counting those of the
  types deriving from it) whose write service or custom repository has no constructor taking
  `IEnumerable<IEntityValidator>`: a write service on
  `EntityWriteService`'s constructor without validators, or a service over another store. Services registered
  through a factory are skipped. A validator scoped wider than what it checks implements `ISelectiveEntityValidator`
  and counts, here and when a write runs, only for the entities it `Covers` — FluentValidation's, for those an
  `AbstractValidator` applies to.
- **Repository shape without a type** (warning) — `UseRepository()` replaced the default repository, but no
  type has the number of type parameters some `For<>()` registrations need, so those entities keep the default
  `EntityRepository` (§Custom Entity Services → Replacing the repository app-wide).
- **Missing archived query filter** (**error**) — an `IArchivable` entity whose model carries no archived
  filter, from either route: the options wiring (`DbContextWiring.ArchivedQueryFilter`, on by default) or an
  explicit `modelBuilder.SetArchivedQueryFilter()`. `DELETE` flags those rows and nothing hides them. Reached
  by a context the wiring misses — a non-generic `UseEntities()`, or `WireDbContext(...)` without the flag.
  Suppress it deliberately with `o.DefaultArchivedFilter = ArchivedFilter.Included` if archived rows are meant
  to stay visible. It inspects contexts resolved from DI, so a `DbContext` constructed by hand is outside its
  reach as well as the wiring's.

The checks report what is silent; a failure that is loud at the first request — a 500, a 409 on every update —
is a row in §Troubleshooting instead. A check that cannot complete (a registration that throws when resolved) is
skipped with a warning naming it, and a `DbContext` the checks cannot resolve is reported once. A run that completes
every check and finds nothing logs one Information line, *"Entity registration validation found no issues"*, so a clean start reads apart
from validation that is off.

Configure via `UseEntities(o => o.ConfigureValidation(v => { v.Enabled = true; v.ThrowOnError = false; }))`:
`Enabled` — `null` (default) = Development only, `true` = always (Production opt-in), `false` = never.
Diagnostic code `REGIRA0001` marks what builds a second service provider or repeats an interceptor, removed at 7.0:
the `EntityPrimerContainer(DbContext, IServiceCollection)` constructor (use `RegisterPrimerContainer<TContext>()`
instead), `AddRegisteredInterceptors`, `AutoTruncatePrimer` and `AutoNormalizingPrimer` (their interceptors run
on every save) and the explicit normalizer path (`EntityNormalizerContainer`, `ApplyNormalizers()`).

---

## Paging defaults

`PagingInfo.PageSize` is nullable, so List/Search distinguish three cases (enforced by the list and search requests the endpoints send; `UseDefaults()` sets `DefaultPageSize = 10`, `MaxPageSize = 100`):

| Requested `pageSize` | Effective page size |
|---|---|
| omitted (`null`) | `DefaultPageSize` (or the max when no default is configured) |
| `0` or negative | the max — opts out of paging, capped at the max |
| positive `n` | `n`, clamped to the max |

The max is `MaxPageSize`, or `EntityListOptions.DefaultMaxPageSize` (1,000) when none is configured, so a request never
gets an unbounded list; `MaxPageSize = int.MaxValue` lets a request ask for every row, and a `MaxPageSize` of 0 or below
throws `ArgumentOutOfRangeException` where it is set.

- **Enforced by the requests, not the service** — the `ListQuery` and `SearchQuery` handlers apply one shared rule (`EntityListOptionsExtensions.ApplyPagingDefaults`), so the controllers, the mapped endpoints and any other sender page alike and `MaxPageSize` cannot be escaped through them. Direct `IEntityService` calls are unaffected — they apply the `PagingInfo` you pass as-is (`PageSize` null or `<= 0` → everything, uncapped), so the service layer keeps full control.
- The max is always the ceiling; a `null` `DefaultPageSize` means no default, a `null` `MaxPageSize` means 1,000.

**Global — inside `UseEntities()`:**
<!-- no-compile -->
```csharp
services.UseEntities<AppDbContext>(options =>
{
    options.DefaultPageSize = 50;   // applied when the request omits pageSize
    options.MaxPageSize = 200;      // caps every request; also what a pageSize <= 0 opt-out returns
});
```

**Per-entity override — inside `.For<>()`** (fully replaces the global values for that entity):
<!-- no-compile -->
```csharp
.For<Product>(e => e.SetPageSize(defaultPageSize: 25, maxPageSize: 100))
.For<LogEntry>(e => e.SetPageSize());   // no default: omitted / pageSize <= 0 returns up to 1,000 rows
```

---

## Normalizing

### The normalize contract

`DefaultNormalizer.Normalize(string?)`, in order. The **query side runs the same transform** — `QKeywordHelper.ApplyNormalize` defaults to `true` — so a stored value matches `?q=` only if both sides survive it identically.

| # | Rule | `Café A.C.M.E. #1` → |
|---|---|---|
| 1 | diacritics removed (`RemoveDiacritics = true`) | `Cafe A.C.M.E. #1` |
| 2 | anything outside `a-z A-Z 0-9`, whitespace and `- _ , ! ; & '` is **deleted, not replaced by a space** | `Cafe ACME 1` |
| 3 | `- , ! ; & '` → space (`_` is kept as-is) | `Cafe ACME 1` |
| 4 | whitespace collapsed and trimmed | `Cafe ACME 1` |
| 5 | `Transform` — default `NoChanges`, so **case is preserved, never uppercased** | `Cafe ACME 1` |

⚠️ **Rule 2 is why raw text in `NormalizedContent` can never be found.** `A.C.M.E.` stored raw stays `A.C.M.E.`, while `?q=ACME` and `?q=A.C.M.E.` both normalize to `ACME` — no match, no error. Always write `NormalizedContent` through `[Normalized]` or an injected `INormalizer`; never by string concatenation.

**Case-insensitive `?q=` comes from the database, not the normalizer.** Rule 5 keeps case on both sides and the filter compares with `LIKE`: SQLite ignores ASCII case, PostgreSQL and a case-sensitive SQL Server collation do not, so there `?q=acme` misses `ACME`. For the same result on every provider, lowercase both sides:

<!-- no-compile -->
```csharp
// using Regira.Normalizing.Models;   ← TextTransform
options.UseDefaults(d => d.ConfigureNormalizing(n => n.Transform = TextTransform.ToLowerCase));
```

The transform applies to every `[Normalized]` property. Rows stored before keep their case until a save changes them, so lowercase them once (`UPDATE … SET NormalizedContent = LOWER(NormalizedContent)`; after rule 2 the content is ASCII).

### Attribute-Based (Recommended)

⚠️ **The one that populates `NormalizedContent` goes on the *property*.** The attribute is legal on a class
too, but the two placements take **different options**, and only the property form has a `SourceProperty` /
`SourceProperties` to normalize *from*. Put `[Normalized(SourceProperties = [...])]` on the class and it
compiles, binds nothing, and leaves `NormalizedContent` `null` for every row — so `?q=` matches nothing and
every search returns empty, at HTTP 200, with no error and no warning.

<!-- no-compile -->
```csharp
public class Category : IEntity<int>, IHasNormalizedContent
{
    public string Title { get; set; } = null!;
    [MaxLength(512)]
    public string? Description { get; set; }

    [MaxLength(1024), Normalized(SourceProperties = [nameof(Title), nameof(Description)])]
    public string? NormalizedContent { get; set; }
}
```

**Pick short, identifying sources — not body text.** `NormalizedContent` is a `[MaxLength(1024)]` search key,
not a copy of the record: feed it titles, codes, names and short summaries. A description or free-text body
overflows it, and the auto-truncate interceptor then truncates it on every save with a
`Truncating X.NormalizedContent from N to 1024 characters` warning — harmless but noisy, and the tail that
falls off is silently unsearchable. Widen `[MaxLength]` if you genuinely need more.

**`[Normalized]` attribute options:**

| Property | Valid on | Purpose |
|---|---|---|
| `SourceProperty` | property | Single source property name |
| `SourceProperties` | property | Array of source property names (concatenated with space) |
| `Recursive` | **class** | Walk nested objects as well (default: `true`) |
| `Normalizer` | either | Custom `INormalizer` (property) or `IObjectNormalizer` (class) type |

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Category entity

### Custom Normalizer

- Register per entity: `e.AddNormalizer<ProductNormalizer>()`
- Register globally: `options.AddNormalizer<IHasPhone, PhoneNormalizer>()` — `TEntity` may be an interface of your own (`IHasPhone` here), reaching every entity that implements it
- When `IsExclusive = true`, no other normalizer runs for that entity
- Pass the `INormalizer` to the base (`(INormalizer? normalizer = null) : EntityNormalizerBase<Product>(normalizer)`) and normalize through the inherited `DefaultPropertyNormalizer`; capturing the parameter as well raises warning CS9107
- The interceptor calls `HandleNormalizeMany` once per entity type per save, and the base loops `HandleNormalize`: override it to batch a lookup

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Additional Patterns > Global normalizer

### Filtering with Normalized Content and IQKeywordHelper

Use `IQKeywordHelper.Parse(q)` to parse `Q` into keywords with wildcard support (e.g. `"blue*"` → `"blue%"`). For normalized columns, use `keyword.QW` with `EF.Functions.Like` (for raw columns, use `keyword.TrimmedQW`), and pass `QKeyword.LikeEscape` as the escape character: `EF.Functions.Like(x.NormalizedContent, keyword.QW, QKeyword.LikeEscape)`. Use `Like` in a hand-written text filter too (matching a related entity's content, say): EF translates `string.Contains` to SQLite's case-sensitive `instr()`, so `?q=emma` finds nothing while `?q=Emma` works — inconsistent with every built-in filter, and silent.

**`Parse` bounds the search text:** at most 32 keywords and 1,000 characters. Over either limit it throws `EntityInputException` (key `Q` for any text it parses, a `Title` search field included; args `max`), which the list and search endpoints and the controller bases answer with a 400, as they answer more than 32 search objects; the entity service throws it to a caller that uses it directly. Each keyword adds a predicate to the query, and the limits keep that query bounded. Raise the limits for the app on the registered helper, after `o.UseDefaults()`: `o.AddDefaultQKeywordHelper(new QKeywordHelperOptions { MaxKeywords = 64 })`. A value of zero or below refuses every search, and `int.MaxValue` lifts a limit. Stay within what the database's SQL parser takes: SQLite refuses an expression nested deeper than 1,000. The `FilterQ`, `FilterTitle` and `FilterNormalizedTitle` extensions require every keyword in one predicate whose depth grows with log2 of the keyword count. Filter keywords through one of them, not with a `Where` per keyword: each `Where` deepens the query, and a `POST list` of 32 search objects with 32 keywords each is a valid request.

> **⚠️ Match the keyword family to the column.** Every `QKeyword` carries the term twice: the `Trimmed*`
> members (`Trimmed`, `TrimmedStartsWith`, `TrimmedEndsWith`, `TrimmedQ`, `TrimmedQW`) hold the **raw**
> input, everything without that prefix (`Normalized`, `StartsWith`, `EndsWith`, `Q`, `QW`) holds the
> **normalized** one. Use the unprefixed members against a normalized column — `NormalizedContent`,
> `NormalizedLastName` — and the `Trimmed*` ones against a column that stores the client's value verbatim,
> such as an attachment `FileName` or a reference code. Crossing them compiles and returns nothing, with no
> error: the default normalizer drops `.` and turns `-` into a space, and **preserves case** — `Transform`
> defaults to `NoChanges` — so `my-report.pdf` is looked up as `my reportpdf`.
>
> **A typed `%`, `_`, `[` or `\` matches as text.** The patterns escape the keyword's own `LIKE` wildcards with
> `QKeyword.LikeEscape` (`\`), and the built-in filters pass it as the escape character on every provider, so
> `?fileName=my_report*` matches `my_report.pdf` and not `my-report.pdf`, and `?fileName=50%*` matches names
> starting `50%`. Only a `*` at a keyword's start or end is a wildcard. A filter of your own built on these patterns
> passes `QKeyword.LikeEscape` to `EF.Functions.Like` too; without it, SQLite and SQL Server read the `\` as text and
> such a keyword matches nothing. `QKeywordHelperOptions.EscapeLikeWildcards = false` leaves the client's wildcards
> in the pattern.

**Searching a few explicit columns** — for an entity that is *not* `IHasNormalizedContent`, `FilterQ` takes the field selectors and builds the predicate (each keyword must match at least one field, so `"acme 2024"` matches a row whose code carries one term and whose related shopper carries the other). Without this or a custom filter, `?q=` is silently ignored — startup says so.

This overload matches the **raw** family (`TrimmedQW`), because the columns you name here hold the client's value verbatim — a code, a name. `?q=ORD-2024-001` therefore searches `%ORD-2024-001%` and finds the stored `ORD-2024-001`. The one thing not to pass it is a *normalized* column (`NormalizedLastName` and the like): build that predicate with `QW` yourself, per the callout above.

`IQKeywordHelper` is injected, so this is a **registered builder class**, not an inline `e.Filter(...)` lambda (a lambda has no DI — see §Step 6):

<!-- no-compile -->
```csharp
public class OrderQueryBuilder(IQKeywordHelper qHelper) : FilteredQueryBuilderBase<Order, int, OrderSearchObject>
{
    public override IQueryable<Order> Build(IQueryable<Order> query, OrderSearchObject? so)
        => query.FilterQ(qHelper.Parse(so?.Q), x => x.Code, x => x.Shopper!.Name);
}

// registration
e.AddFilter<OrderQueryBuilder>();
```

**Or use the built-in global filter** (applies to all `IHasNormalizedContent` entities):

<!-- no-compile -->
```csharp
options.AddGlobalFilterQueryBuilder<FilterHasNormalizedContentQueryBuilder>();
```

> **⚠️ For cross-field/cross-relation `Q` search, fold the related data into `NormalizedContent` — don't add a second `Q` filter.**
> The global normalized-content filter already AND-s a `Q` predicate for every `IHasNormalizedContent`
> entity, so a *second*, custom `Q` filter is AND-ed on top of it and silently narrows (or empties) the
> result. The idiomatic fix is to make the parent's `NormalizedContent` already contain the searchable text
> from the related entities — register a custom normalizer (`e.AddNormalizer<T>()`) that adds it — so the single
> global filter covers everything. `[Normalized(SourceProperties = [...])]` cannot: it reads the entity's own
> properties, not a related entity's.
> - **⚠️ What a normalizer can read:** it runs inside the save, after the write reduced the references it does not
>   save. `item.Customer` is `null` or holds only its key, also on an item loaded with its includes; a collection the
>   save left out is `null`. The text is then missing and nothing reports it. Read it by the foreign key through the
>   injected `DbContext`, once per save in `HandleNormalizeMany`, and with `AsNoTracking()`: a tracking query can
>   return the key-only object instead of the stored row. Worked example:
>   [`entities.examples.md`](./entities.examples.md) — Order + OrderLine entities.
> - **Keep it fresh:** `NormalizedContent` is computed when the parent is saved, so re-normalize the parent
>   whenever the related data it embeds changes (e.g. via a prepper/primer, or by re-saving the parent).
> - **⚠️ Same-save timing:** if the normalizer queries related rows from the database, standard EF rules
>   apply — children added in the *same* `SaveChanges` aren't committed yet, so the normalizer won't see them.
>   Reading the parent's in-memory navigation collection instead avoids this.
> - **Live-join fallback:** only when you genuinely need a live join rather than denormalized content should
>   you write your own `Q` filter — and then **don't** implement `IHasNormalizedContent` on that parent (so
>   the global filter doesn't apply) and OR the conditions yourself, otherwise the two predicates AND.

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Additional Patterns > IQKeywordHelper — Q full-text search

### Enable Normalizer Interceptors

Normalizers run automatically when saving: `UseDefaults()` wires the normalizer interceptor into the
DbContext options; without `UseDefaults()`, select `e.WireDbContext(DbContextWiring.NormalizerInterceptors)`.

> **→ See:** [`entities.patterns.md`](./entities.patterns.md) — DbContext Interceptors — Quick Reference

---

## Attachments

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Additional Patterns > Attachments
> **→ See:** [`entities.signatures.md`](./entities.signatures.md) — Attachments
> **→ See:** `io.storage.instructions` — the `IFileService` file-store contract behind attachments (read before
> wiring a store). `get_package(id: "Regira.IO.Storage", section: "io.storage.instructions")`, or `io.storage.instructions.md` locally.

> **Downloads run no script.** A file's content type follows its name, every download is served with
> `X-Content-Type-Options: nosniff`, and every file but a PDF with `Content-Security-Policy: sandbox`, so an uploaded
> SVG or HTML page cannot script the API's origin (§Security & Authorization). Restrict what untrusted users may upload in a link validator
> (below).

1. Create a class inheriting the **`EntityAttachment`** base and set `ObjectType` in the constructor:
   `public class ProductAttachment : EntityAttachment { public ProductAttachment() => ObjectType = nameof(Product); }`.
   **One subclass per owner entity** — the class *is* the join table, and its constructor pins a single
   `ObjectType`, so a second owner needs its own subclass, `DbSet`, controller (unless its endpoints are mapped, step 4)
   and registration. The startup line counts it as one more simple registration per owner, simple even when the owner is complex.
   Two kinds of files on one owner (a photo beside documents) share this one link type: tell them apart by a flag on the
   link or a reserved folder in `FileName` (`photo/…`, which the name of a replacing file must carry again:
   `PUT {objectId}/files/{id}` takes the new file's name), and validate per kind, so a one-photo rule counts the photos only
   ([`entities.patterns.md`](./entities.patterns.md) → *Mark one child as the primary / featured one*).
2. Implement `IHasAttachments` and `IHasAttachments<TAttachment>` on the owning entity. The typed collection
   is the ordinary property; the **non-generic** one takes the explicit implementation, casting both ways.
   Both interfaces also require `HasAttachment` — a flag, not a column (on an entity that already maps it, the
   next migration drops that column); the ⚠️ note below says who fills it:
   <!-- no-compile -->
   ```csharp
   [NotMapped] public bool? HasAttachment { get; set; }   // System.ComponentModel.DataAnnotations.Schema
   public ICollection<ProductAttachment>? Attachments { get; set; }
   ICollection<IEntityAttachment>? IHasAttachments.Attachments
   {
       get => Attachments?.Cast<IEntityAttachment>().ToArray();
       set => Attachments = value?.Cast<ProductAttachment>().ToArray();
   }
   ```
3. **Owner with its own input DTO (on the controller, or through `UseMapping` for mapped endpoints — a controller app needs no `UseMapping`, and a mediator send names its DTO types itself)? Declare the collection on it:** `public ICollection<EntityAttachmentInputDto>? Attachments { get; set; }` (or your derived attachment input DTO). Without it the convention map drops the incoming collection on every save and the sync reads that as "attachments not sent" — adds, removes and reorders through the parent are silently ignored (200 OK, no error; the `/{objectId}/attachments` sub-routes still work, which masks it). Startup validation warns. It still warns about an owner whose attachments are written only through its attachment routes (`/{objectId}/files`, `/{objectId}/attachments`); when its input DTO leaves `Attachments` out on purpose, the warning can be ignored. Mirror on the read DTO with `ICollection<EntityAttachmentDto>?`.
4. *(skip when the owner's endpoints are mapped — `MapEntityEndpoints()` serves these routes under the owner for the
   `int`-keyed link: [`entities.patterns.md`](./entities.patterns.md) § Mapped entity endpoints)* Create a controller inheriting `EntityAttachmentControllerBase<TAttachment>` — **name it after the attachment type** (`ProductAttachmentController` or `ProductAttachmentsController` for a `ProductAttachment`; any other name makes `Uri` unresolvable, see 7) and set the class route to the **owner base path** — the same route as the owner's controller, e.g. `[Route("products")]` (resource-relative — see the route-prefix note in §Step 13). The base controller appends the sub-routes `{objectId}/attachments`, `attachments/{id}`, `{objectId}/files`, ….
   ⚠️ Serve files through these owner-scoped routes. `AttachmentControllerBase` is not an alternative to them: its shared routes (`GET`/`PUT attachments/{id}`, `POST attachments`) reach a file by its sequential **attachment** id, whichever owner links it, past every owner and link scope. Every request goes through its `protected virtual Task<bool> CanAccess(Attachment attachment, AttachmentAccess access)` (`Read`, `Replace`, `Create`), asked with the row before any content is read; it refuses every request unless overridden (the first refusal logs a warning naming it), and `false` answers `404` (`403` on `POST`), as for a missing id. Supply the app's rule in an override that checks the file's owners: `FindLinks(attachment.Id)` lists the links naming the file (needs `ConfigureTypedAttachmentService(db => [db.ProductAttachments.ToDescriptor<Product>()])` after `WithAttachments`), read past every filter, so check each `ObjectId` through the owner's own entity service, and refuse on an empty list (a new file, an unlinked file, an unlisted link type). `Replace` changes the file for every link that names it and runs no link or owner validator: allow it only when the caller may write to every owner, else answer `Read` alone. An app that serves every file to every caller overrides it to answer `true`. Startup validation warns for a subclass without the override. (Docs: Entity Attachments → The shared attachment routes, with the example rule.)
5. Add `DbSet<Attachment>` and `DbSet<TAttachment>` to the DbContext and map **both** relationships in
   `OnModelCreating`. ⚠️ The owner side is the one EF cannot infer — `ObjectId` is not a conventional FK name, so
   left out it gets a shadow `ProductId`, every link row is saved orphaned, the owner's `Attachments` loads empty
   and `?hasAttachment=true` matches nothing (the `/{id}/attachments` sub-routes still list the files; startup
   validation warns):
   <!-- no-compile -->
   ```csharp
   modelBuilder.Entity<ProductAttachment>().HasOne(x => x.Attachment).WithMany().HasForeignKey(x => x.AttachmentId);
   modelBuilder.Entity<Product>().HasMany(x => x.Attachments).WithOne().HasForeignKey(x => x.ObjectId).HasPrincipalKey(x => x.Id);
   ```
6. Register **two** things: `.WithAttachments(_ => new BinaryFileService(...))` for the shared `Attachment` entity + file store + bytes→file primer + `AttachmentFileReactor` (removes a replaced or deleted attachment's file after the commit), **and** `.For<Product>(e => e.HasAttachments<AppDbContext, Product, ProductAttachment>(x => x.Attachments))` for the typed per-owner services + link prepper + DTO mapping. `HasAttachments` is an extension on the **base** `EntityServiceBuilder`, so every `For<>()` tier has it — a complex owner registers it exactly like the simple one shown here. It returns the **link's** builder, not the owner's: give it a statement of its own, or put it last in a chain. The bytes `Details` loads are the stored file, not new content, so saving a rename or another metadata edit leaves the file where it is; bytes or a stream set in their place replace it, stored under the file name's extension. Call `WithAttachments` once per attachment type: a second call for the same type, from another context, replaces the first one's file store and adds a file reactor that reads the other database. **Files follow the rows** — a replaced or deleted attachment's file is removed after the commit, by `AttachmentFileReactor`, once the attachment's own row no longer names it. A save that fails, a rollback — to a savepoint too — and a context without the reactor wiring leave a file no row names; an app that needs a clean store sweeps it against the stored `Path` values:
   - New bytes go under a key of their own, so a refused save or a rolled-back transaction leaves the stored file as it was.
   - A failed save leaves the file it wrote; the attachment keeps naming it, so a retry of the same instance saves that file instead of writing another.
   - The reactor reads the attachment's row by key, past query filters, before it removes a file: a save an interceptor suppressed, or one a rollback to a savepoint undid, keeps the file the row still names. Only that row is read, so two attachment rows naming one path (one added with another's `Path` and no content of its own) share a file that deleting either removes.
   - Removing a link, or giving it a new attachment, deletes the attachment it leaves, with its file, unless another link of the same type still names it (a new link may name an attachment its owner links already; a link of another owner type does not count, so an attachment several owner types link is deleted all the same). `e.HasAttachments<…>(x => x.Attachments, a => a.HasStrictRelation = false)` keeps the attachments the owner's links leave on the owner's save; the link's own `DELETE` and a file replace still delete an attachment no other link names.
   - **Deleting the owner leaves its attachments, by design.** Its links go with it, but the `Attachment` rows and their files stay: an attachment can be linked from more than one entity, so the library does not decide that it is no longer needed. To delete them with the owner, mark them in its write service: *Deleting an owner's attachments with it* below.
   - A rule about the file (allowed types, a size cap) is a link validator: `e.HasAttachments<AppDbContext, Product, ProductAttachment>(x => x.Attachments, a => a.AddValidator<ProductAttachmentValidator>())`; the upload route runs only that one. Repeat it in the owner's validator (*A link rule belongs in the owner's validator too* below).
7. *(web apps)* Call `options.UseAttachmentUris()` (before registering entities, on the **same** `UseEntities` options instance) and register `AddHttpContextAccessor()` so attachment DTOs resolve a `Uri`: a link to the owner's mapped download when `MapEntityEndpoints()` serves it, else to the attachment controller's `GetFile` action. The `Uri` takes the request's scheme and host, so behind a proxy (the SPA's dev server) add `app.UseForwardedHeaders(...)` with `XForwardedHost | XForwardedProto`, trusting only that proxy, or it names the API's own origin (`entities.setup` → P3). The host is the request's `Host` header, which the client writes: set `AllowedHosts` to the app's own host names, or give the links a fixed base with `options.UseAttachmentUris(new Uri("https://api.example.com"))` (scheme, host and base path), which no request changes.

> **Deleting an owner's attachments with it.** Not in a reactor: it runs after the commit, when the links are
> gone, and its change carries no navigations. Override `RemoveItem` on the owner's write service — it runs once the
> validators passed — and mark each attachment no other link names, so it goes in the owner's own save and
> `AttachmentFileReactor` removes its file after the commit:
> <!-- no-compile -->
> ```csharp
> // Regira.Entities.EFcore.Services, Regira.Entities.Models.Abstractions, Regira.Entities.Preppers.Abstractions,
> // Regira.Entities.Services.Abstractions, Regira.Entities.Validators.Abstractions
> public class ProductWriteService(AppDbContext dbContext, IEntityReadService<Product, int> readService,
>     IEnumerable<IEntityPrepper> preppers, IEnumerable<IEntityValidator> validators, ILoggerFactory? loggerFactory = null)
>     : EntityWriteService<AppDbContext, Product>(dbContext, readService, preppers, validators, loggerFactory)
> {
>     protected override async Task RemoveItem(Product item, CancellationToken token = default)
>     {
>         await base.RemoveItem(item, token);              // first: it attaches a loaded graph, which the query below reuses
>         if (item is IArchivable) return;                 // a soft delete keeps them for a restore
>         var links = await DbContext.Set<ProductAttachment>().IgnoreQueryFilters().AsTracking().Include(x => x.Attachment)
>             .Where(x => x.ObjectId == item.Id).ToListAsync(token);
>         foreach (var link in links)
>         {
>             RemoveGuarded(() => DbContext.Remove(link), item.Id);
>             var linkedElsewhere = await DbContext.Set<ProductAttachment>().IgnoreQueryFilters()   // past query filters, as the library checks
>                 .AnyAsync(x => x.AttachmentId == link.AttachmentId && x.ObjectId != item.Id, token);
>             if (!linkedElsewhere && link.Attachment != null)
>             {
>                 RemoveGuarded(() => DbContext.Remove(link.Attachment!), item.Id);   // AttachmentFileReactor removes its file after the commit
>             }
>         }
>     }
> }
> // .For<Product>(e => e.UseWriteService<ProductWriteService>().HasAttachments<AppDbContext, Product, ProductAttachment>(x => x.Attachments))
> ```
> It reads this owner type's links only, as the library does when a link goes; an app that links one attachment from
> several owner types checks each link type in `linkedElsewhere`. The file sweep of step 6 stays for what a failed save
> or a rollback leaves; deleting every `Attachment` row no link names instead also takes the ones
> `HasStrictRelation = false` keeps.

> ⚠️ **A link rule belongs in the owner's validator too.** Validators scoped to the link entity run for the
> attachment endpoints — upload, replace, update and delete. A `POST` or `PUT` of the owner whose input carries
> `Attachments` (step 3) syncs the links itself: it adds one for each new entry with `NewBytes` (on an owner's insert
> stored under the owner id `0`, the id it had then, and final: the files never move), and on a `PUT` renames
> and replaces a kept link's file from its `NewFileName` and `NewBytes` and deletes the ones the array leaves out, and
> only the owner's validators run. A kept link keeps its attachment, whatever `attachmentId` the entry sends, and a new one may point
> only at an attachment the owner already links: one naming another owner's is cleared, and without `NewBytes` of its
> own the save answers 409.
> The upload route always creates a link, whatever `Id` its form sends, and names its file after the multipart file
> name, a folder path included (`logs/app.log`); the form's `NewFileName` is not read (a rename goes through the owner's `PUT`). Repeat a link rule — allowed file types, a file that must not be deleted — in the owner's validator (keys like
> `Attachments[0].NewFileName`). A Regira SPA sends `NewFileName` on every kept link (the slice's `create` copies the
> stored name), so test `NewBytes` (or `Id <= 0`) for a new file, and compare with the stored name for a rename. Leaving `Attachments` off the owner's input DTO is no way out: start-up warns about it,
> and a Regira SPA sends renames, order and removals in the owner's save, which are then dropped without an error.
> `configure` receives the link entity's builder, so a link validator registers there:
> `e.HasAttachments<AppDbContext, Product, ProductAttachment>(x => x.Attachments, a => a.AddValidator<ProductAttachmentValidator>())`,
> or anywhere with `options.AddValidator<T>()`. `e.AddValidator<T>()` on the owner's builder takes only the owner's
> validators (**CS0311**).

> **Transforming a file before it is stored** (resizing a photo, turning it upright) is a prepper's job, split the same
> way: the owner's preppers see `NewBytes` on its links, the link's preppers see an upload as a `Stream` on its
> `Attachment`. Two preppers on the `UseEntities` options cover both: [`entities.patterns.md`](./entities.patterns.md) →
> *Transform uploaded files before they are stored (resize photos)* (`how_to` key `transform-uploads`).

> **Changing what an attachment route does** — a log of downloads, say — is a handler for the request the route
> sends, which answers for an attachment controller and the mapped routes alike:
> [`entities.patterns.md`](./entities.patterns.md) → *Changing an attachment operation*.

> ⚠️ **Marking one attachment as the primary one? Mark the link entity, don't point the owner at it.** An
> owner FK to one of its own attachments makes the two tables reference each other: SQL Server refuses the
> migration and every owner `DELETE` answers 500. Use `SortOrder` or a flag on the link entity, and [`entities.patterns.md`](./entities.patterns.md) → *An entity that references one of its
> own children* covers the case where the FK has to stay.

> ⚠️ **Owner is `IArchivable`?** The link entity is separately registered and has no navigation back to its owner, so archiving the owner leaves its attachments visible to `/{ownerId}/attachments`. Startup validation flags the shape; the working model configuration is in [`entities.patterns.md`](./entities.patterns.md) → Soft Delete > *Attachments on an archivable owner*.

> **Reads: eager-load the owner's `Attachments`, or the file metadata comes back null.** `HasAttachments`
> wires the write side and the second hop (`EntityAttachment → Attachment`) on the attachment service — but the
> owner's own List/Details must register the **first** hop. Add it to the owner's includes with
> `e.Includes((q, _) => q.IncludeEntityAttachments())` (`Regira.Entities.EFcore.Attachments`), i.e.
> `.Include(x => x.Attachments!).ThenInclude(a => a.Attachment)`. Including only `x.Attachments` loads the join
> rows but leaves `attachment` null on the DTO — so `fileName`, `contentType` and `length` are all missing.
> `uri` still resolves: with no `Attachment.FileName` to build the filename route from, the resolver falls
> back to the by-id `files/{id}` link.
>
> ⚠️ **The link DTO nests the file.** `id`, `objectId`, `attachmentId`, `objectType`, `sortOrder` and `uri` are
> flat; `fileName`, `contentType`, `length` and the timestamps live one level down under `attachment`
> (`EntityAttachmentDto.Attachment`, an `AttachmentDto`). Reading `link.fileName` yields `undefined`, not an
> error — a payload is in §Response Types.
>
> **Ordered by `SortOrder`? Write the two hops out.** `IncludeEntityAttachments()` takes no ordering argument,
> so a UI that lets the user drag attachments into an order needs the filtered include instead of the helper —
> the same two hops, plus the `OrderBy`. `HasAttachments` assigns `SortOrder` from the incoming array position
> on every parent save, so this is what makes the saved order survive a reload:
> `e.Includes((q, _) => q.Include(x => x.Attachments!.OrderBy(a => a.SortOrder)).ThenInclude(a => a.Attachment))`.

> ⚠️ **`HasAttachment` is a property nothing fills and a filter nothing binds** — both halves are yours.
> *Reads:* it serializes `null` unless you set it on the read path (an `IEntityProcessor`, or a mapped
> projection); a paperclip icon bound to it is otherwise always empty, so leave it off the DTO if you do not
> populate it. *Filtering:* declare
> `bool? HasAttachment` on your `TSearchObject` and apply `query.FilterHasAttachment(so.HasAttachment)`
> (`Regira.Entities.EFcore.Extensions` — it queries `Attachments.Any()`, not the property) in the query
> builder. Without the SearchObject property, `?hasAttachment=true` binds to nothing and the request returns
> **every row with a 200** — the general shape of an unbound filter parameter, so verify each new filter
> returns fewer rows than no filter at all.

> **The `Uri` is `null`, never an error.** All five causes: the option was omitted, or set on a different
> `UseEntities` options instance than the one the entity was registered on (both leave the
> `NullAttachmentUriResolver` in place); neither the owner's mapped downloads nor a controller named after the
> attachment type serve the file, or its download route was replaced by a custom endpoint; there is no active
> request (seeding, background work); or the owner is nested inside another entity's DTO: after-mappers run for the
> read root only (§Step 10). Startup validation warns for the first two whenever an attachment controller
> or a mapped download is in place, and the resolver itself warns for the third naming the controller names it tried. A stable alternative is to
> compose `{ownerRoute}/files/{id}` client-side and skip the option entirely.

> **`FileName` carries the client's virtual folders; storage never does.** `FileName` is the client's own
> value and may be a path (`folder1/folder2/report.pdf`) — that is how attachments are organised. The
> identifier is generated independently (`{Owner}/Attachments/{ObjectId}/{slug}-{guid}{ext}`, where `{Owner}` is the
> link class's name without `Attachment`: `ProductAttachment` → `Product/`; list an owner's files with
> `GET {objectId}/attachments`, not the folder; a file sent inline
> with an owner that is still being created lands under `0`, the id it had then, and the guid keeps it apart), so **re-filing
> is just writing a different `FileName`**: the download URL changes, the bytes never move. Downloads use a
> catch-all (`{objectId}/files/{*fileName}`) so a multi-segment name resolves. Empty and relative segments
> are dropped on write, since the value is echoed into URLs.

> **Reading bytes in custom code:** inject `IAttachmentFileService<Attachment, int>` and call `GetBytes(item)`. Consuming code references files by `Identifier` (the public storage key, populated when you load through the entity service); `Path` is internal and isn't mapped to DTOs — clients get a download `Uri` instead. One owner's files, through the link service `HasAttachments` registered:
>
> <!-- no-compile -->
> ```csharp
> var links = await vehicleAttachments.List(new EntityAttachmentSearchObject { ObjectId = [vehicleId] }, token: token); // IEntityService<VehicleAttachment, int>
> foreach (var link in links.Where(x => x.Attachment != null))
> {
>     var bytes = await files.GetBytes(link.Attachment!, token);                                                     // IAttachmentFileService<Attachment, int>
> }
> ```
>
> `GetBytes` reads the stored file for an `Attachment` loaded any way, through the `DbContext` too. To hand them to a client as one file: [`entities.patterns.md`](./entities.patterns.md) → *Download an owner's attachments as one ZIP*.

> **Ordering & extending the DTOs.** Attachment order travels by **array position**, not by a client-sent
> value: on every parent save the pipeline assigns `SortOrder = index` over the incoming collection
> (`SetSortOrder()`, wired by `HasAttachments`), so the input DTO carries no `SortOrder` on purpose.
> `EntityAttachment` and the read `EntityAttachmentDto` expose it — order the eager-load
> (`x.Attachments!.OrderBy(a => a.SortOrder)`) so a round-trip is stable. The DTOs are `record`s, so a
> derived DTO must also be declared `record` (CS8865). Extra client-supplied fields belong on a derived
> **input** DTO; a derived **read** DTO works too (the `Uri` after-mapper matches attachments by the
> `EntityAttachmentDto` base type).
> A derived pair is registered on the link, through `configure`: `e.HasAttachments<AppDbContext, Product, ProductAttachment>(x => x.Attachments, a => a.UseMapping<ProductAttachmentDto, ProductAttachmentInputDto>())` (the read DTO derives from `EntityAttachmentDto`). The attachment routes mapped under the owner read and bind the link's mapping — without it the base DTOs, which drop the derived fields; an attachment controller names its pair instead (`EntityAttachmentControllerBase<ProductAttachment, ProductAttachmentDto, ProductAttachmentInputDto>`). The owner's DTOs carry the same types (step 3).

> **Images in `<img>` tags 401 on a secured API** — the browser sends no `Authorization` header for
> `src` URLs. A public file: expose the download anonymously (uploads/deletes stay guarded):
> [`entities.patterns.md`](./entities.patterns.md) → Public (anonymous) attachment downloads. A file that must stay
> private keeps the guarded download, and the SPA shows it from an object URL of an authenticated download
> (`regira_modules.vue.entities` → patterns → *Attachments (files)*).

> ⚠️ **Owner scoped per user or tenant? Its files are not, until you scope the link.** The owner's global filter
> never runs on the link entity, so every attachment route reads across owners. Add a global filter on the link
> that reruns the owner's scope, plus a validator for the upload: [§Security & Authorization](#security--authorization).

---

## Error Handling

### EntityInputException (returns HTTP 400)

To refuse a write with a validation error keyed by field, throw `EntityInputException<TEntity>` from a prepper, a
custom handler or an action; a validator calls `ctx.AddError` instead, with the same answer.

A validator's errors (§Step 8 → Validators), or an `EntityInputException<TEntity>` thrown from a prepper or an
action, become a **400** `ValidationProblemDetails` — `"errors": { "Code": ["…", "…"] }`, plus `errorDetails` with
each error's args (§Response Types) — built from `Errors`, which carries every message, several per field
(`InputErrors` is a view over it: [`entities.signatures.md`](./entities.signatures.md)).
With no errors, the exception's message goes out under the empty key. The generated `DELETE` answers a refused delete
the same way. `ConfigureDefaultJsonOptions()` registers the exception filter that maps it application-wide,
so a hand-written domain action (`POST {id}/approve`) answers exactly like the generated `PUT` — one of the two
reasons that call is not optional. MVC filters do not run on minimal-API endpoints: the mapped endpoints carry
`EntityExceptionEndpointFilter`, the same answers, and an endpoint of the app's own takes it with
`.AddEndpointFilter<EntityExceptionEndpointFilter>()`.

> **Catching it yourself** — to add context, or to convert it — catch the **non-generic base**
> `EntityInputException`. A `catch` on one closed generic misses an `EntityInputException<Product>` thrown by a
> prepper during an `Order` write; the base is what the filter and `[EntityConstraintConflict]` match, and what
> your own `catch` should. Worked example:
> [`entities.patterns.md`](./entities.patterns.md) § Domain actions on an entity resource.

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Order + OrderLine entities (the order-lines validator in `AddOrders`)

### EntityConstraintException (returns HTTP 409)

`SaveChanges()` wraps a database **integrity-constraint** violation (unique index, FK, NOT NULL, check —
detected per provider: SQLSTATE class 23, SQLite error 19, SQL Server 547/515/2601/2627) in
`EntityConstraintException`; every write surface returns **409 Conflict** — the controller bases, the
attachment controllers, and any hand-written action, through the same filter
`ConfigureDefaultJsonOptions()` registers, and the mapped endpoints through `EntityExceptionEndpointFilter`. The response detail is generic — the provider's
constraint message can leak index names and other users' values, so it is logged server-side (warning) by
the write service instead; the 409 is built by the app's `ProblemDetailsFactory`, so its `traceId` finds that warning.
Transient faults (deadlocks, timeouts) are **not** wrapped and keep surfacing as
500s for alerting. When the client can fix the input, prefer an explicit check in a validator — a
field-level 400 beats a generic 409.

### EntityConcurrencyException (returns HTTP 409)

A write built on a stale read — the row no longer holds the concurrency token the client sent, or another
writer removed it — surfaces as `EntityConcurrencyException` (EF's `DbUpdateConcurrencyException` is its
`InnerException`). Every write surface returns **409 Conflict** through the same filter, with a `ProblemDetails`
titled **"Concurrency conflict"**, so a client can tell "reload and try again" from the constraint 409. Its detail is
always `EntityConcurrencyException.ClientMessage`: the message you pass is not sent, so explain a refusal with an
`EntityInputException` (400) instead. Tokens,
the DTO rules and what each route checks: [`entities.patterns.md`](./entities.patterns.md) → Optimistic
concurrency.

### EntityForbiddenException and EntityNotFoundException (return HTTP 403 and 404)

Throw `EntityForbiddenException` to refuse a write the caller may not make on a row it can read, and
`EntityNotFoundException` for a row the write needs that does not exist for the caller (`Regira.Entities.Models`),
from a validator, a prepper or a custom handler. The write service passes them through as thrown, so every write
surface answers **403** or **404** through the same filter as the 400 and the 409s, and the mapped endpoints through
`EntityExceptionEndpointFilter`: a `ProblemDetails` built by the app's `ProblemDetailsFactory`, its `detail` the
exception's message (`ClientMessage` when none is passed). A row the caller may not see at all belongs out of the query,
in a global filter: its `PUT`, `PATCH` and `DELETE` then answer 404 by themselves (§Security & Authorization).

### A client that disconnects

A read — details, list, search, the lookup behind a download — is sent with the request's `RequestAborted`, so its
query stops when its client leaves; the file a download reads is read to its end, since `IFileService` takes no token.
A write runs to its end, so a client never has to guess whether a save it walked away from committed. The cancelled
query throws `OperationCanceledException`, which ASP.NET Core's own pipeline (Kestrel, `UseExceptionHandler()`, the
developer exception page) logs at debug level, not as an error; an exception filter or middleware of the app's own
still sees it. On SQL Server a query cancelled mid-flight surfaces as a `SqlException` instead, logged as an unhandled
error.

---

## Common Patterns

### Master-Detail (Order + OrderItems)

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Order + OrderLine entities

### Many-to-Many Relations

**Treat Many-to-Many as two One-to-Many relations** using a middle/join table with an explicit join entity. Always create an explicit join entity — even if the join table carries no extra properties, having a dedicated entity makes the collection easier to manage via `e.Related()`.

- Use an explicit join entity and manage the collection via `e.Related()`
- Always configure the relationship in `DbContext.OnModelCreating`
- Use a prepper (or `.Related()`) to synchronize join table changes when updating
- Child entities registered via e.Related() do NOT need a standalone IEntityService<T> registration — add one only
  when the join row needs its own endpoints, and then keep the collection off the parent's input DTO (if the child
  is also sortable, see entities.patterns → Owned children that are both sortable and individually togglable)

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Product entity

### Feature recipes → [`entities.patterns.md`](./entities.patterns.md)

Load that file when implementing one of these:

- **Bulk insert / update** — batch many rows through a single `SaveChanges()`; includes **multi-wave seeding** (Id/change-tracker timing).
- **Single-field PATCH / state toggle** — flip `IsActive` (or any one field) via `PATCH /{id}`; covers toggling owned join rows.
- **Server-owned / immutable fields on update** — `[ServerOwned]`/`e.ServerOwned(…)` so PUT/PATCH can't null or re-mint a code, total or owner FK; plus the prepper and primer forms for what a declaration cannot cover.
- **Optimistic concurrency (stale-write detection)** — opt-in, for an advanced app or when asked: a concurrency token on both DTOs, so a PUT/PATCH built on a stale read answers 409 instead of silently overwriting; the primer that makes an application-owned token move, and what each route is checked against.
- **Server-generated sequential codes** — mint `REQ-2026-00001` from a primer on `Added` and restore it on `Modified`; includes when that primer has to be a prepper instead, and why the counter is primed from the highest code.
- **Cross-entity aggregates & report endpoints** — a dashboard controller belongs to no entity, so it **bypasses the pipeline**: global filter row security does not apply unless you repeat the predicate.
- **Domain actions on an entity resource** — a state change (`POST /{id}/approve`) as a second controller on the entity's route, answered with a re-read; **role-gated transitions** for privileged states, the append-only history shape, and where what *follows* a transition belongs.
- **Mapped entity endpoints (no controllers)** — opt-in: `app.MapEntityEndpoints()` serves every registration with the controllers' route table; the DTO pair each entity declares, route and set per entity, mixing with controllers, the query binding, and write authorization as a policy.
- **Entity operations outside a controller** — opt-in: the request an endpoint sends (`IEntitySender`), from a job, an import or the app's own endpoint, with the endpoint's paging, re-read and DTO mapping; replacing one operation for one entity with a handler, or one endpoint (a controller override, or an excluded mapped endpoint and the app's own); behaviours around every operation; dispatching through MediatR.
- **Aggregates over a non-owned child collection** — a parent total rolled up from children that own their own FK. Eventually consistent, seeding needs a second pass, and a child query filter can zero it on restore.
- **Role-gated write authorization filter** — one global authorization filter mapping controller type → required role, failing closed for a controller it has no entry for, keyed on the generated write actions because the controllers serve reads over `POST` too; on mapped endpoints, a policy keyed on `EntityEndpointMetadata`.
- **Writing to a related entity from a prepper** — the typed `e.Prepare(entity, dbContext)` overload; a rule breach throws `EntityInputException<T>` of the *serviced* entity, and any type argument answers 400.
- **Renamed DTO property** — wire both directions on the typed `UseMapping` chain when a DTO name differs from the entity's (Mapster maps by name only).
- **Public (anonymous) attachment downloads** — serve images to `<img>` on a secured API (`[AllowAnonymous]` override of `GetFile`, or on mapped endpoints `o.AllowAnonymous(…)`, which opens chosen endpoints: public reads, the downloads an `<img>` loads).
- **An entity that references one of its own children** — an owner FK pointing at one of its own child rows: the SQL Server migration and every owner `DELETE` both fail. What to do instead, and the two-phase save when the reference has to stay.
- **Soft delete** — the full `IArchivable` round-trip: `DELETE` archives instead of erasing, which routes see archived rows, and what restore requires.
- **Owned children that are both sortable and individually togglable** — who owns `SortOrder` vs a per-row flag.
- **Audit trail** — stamp `CreatedBy`/`ModifiedBy` via a global primer.
- **Hierarchical data** — self-referencing parent/children (single- or multi-parent).
- **Auto truncate** — clip strings to `[MaxLength]` before save.
- **DbContext interceptors** — which `AddXInterceptors()` to register.

### Domain blueprints → [`entities.blueprints.md`](./entities.blueprints.md)

Ready-to-copy **feature slices** (complete models + DbContext config + registration + DTOs), proven in the Regira reference apps. Load that file when the task matches one of these:

- **Contact data & addresses** — phone/email rows and address lists as owned collections on any entity; interface + abstract base per shape, thin per-owner subclasses, folded into the owner's `Q`.
- **Stakeholders** — parties (person/organization TPH) with contact data, addresses and typed party-to-party relations; polymorphic DTOs; optional user-account link. Includes *When you don't need the full party model* — child collections on an existing entity, or one flat `Contact` table.
- **EntityLabels** — free-form title/value labels on any entity (per-owner subclass tables), searchable via the owner's `Q`. Tags shared between rows and filtered on are a `Tag` entity with a join (*Many-to-Many Relations*).
- **Multi-tenancy** — `IHasTenantId` marker + one global filter (scope every read) + one primer (stamp every write); tenant claim in the JWT.
- **Recursive entities** — whole-subtree filters (`AncestorId`/`OffspringId`) via mapped recursive-CTE table-valued functions, plus tree endpoints with `Regira.TreeList`.
- **Identity users as entities** — a custom `IEntityRepository` over `UserManager<TUser>` so users get the standard entity endpoints.
- **Virtual entity** — read-only reference data (countries, …) served through `IEntityService` without a table.

---

## Response Types

All base controller endpoints return typed wrappers (`DetailsResult`, `ListResult`, `SearchResult`, `SaveResult`, `DeleteResult`). Wire format (camelCase):

| Endpoint | Body |
|---|---|
| `GET /{id}` | `{ "item": { … }, "duration": 5 }` |
| `GET /` (List) | `{ "items": [ … ], "duration": 5 }` — no count |
| `GET /search`, `POST /search` | `{ "items": [ … ], "count": 42, "duration": 5 }` |
| `POST` / `PUT` / `PATCH` (Save) | `{ "item": { … }, "isNew": true, "affected": 1, "duration": 5 }` |
| `DELETE` | `{ "item": { … }, "affected": 1, "duration": 5 }` |

Populated, so a client can be typed against it without calling the API first. `item`/`items` carry your DTO
verbatim; everything around them is the wrapper:

```jsonc
// GET /api/products/search?q=lamp&pageSize=2
{ "items": [ { "id": 12, "code": "LMP-001", "title": "Desk lamp", "categoryId": 3,
               "category": { "id": 3, "title": "Lighting" },        // nested DTO — see the warning below
               "created": "2026-08-13T09:12:44Z" } ],
  "count": 42, "duration": 5 }

// POST /api/products/save  → 200
{ "item": { "id": 13, "code": "LMP-002", "title": "Floor lamp" }, "isNew": true, "affected": 1, "duration": 7 }

// EntityInputException → 400, a ValidationProblemDetails: "errors" maps each key to its messages — a text or a
// translation key (§Step 8 → Validators) — and "errorDetails" lists every error in order with its args, "args" left out
// when the error has none. Keys are the error keys verbatim — System.Text.Json applies no dictionary-key policy — so
// nameof(Product.CategoryId) reaches the client as "CategoryId". A host that sets DictionaryKeyPolicy, or serializes
// with Newtonsoft's camelCase resolver, camelCases them, and the args' names too.
{ "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1", "title": "One or more validation errors occurred.",
  "status": 400, "traceId": "00-6f2d…-01",
  "errors": { "CategoryId": ["Category 99 does not exist."], "Price": ["ValueTooLarge"] },
  "errorDetails": [
    { "key": "CategoryId", "message": "Category 99 does not exist." },
    { "key": "Price", "message": "ValueTooLarge", "args": { "max": 10000 } } ] }

// Model binding / DataAnnotations failing first is the same ValidationProblemDetails without "errorDetails" —
// [ApiController]'s automatic 400. A DataAnnotations failure is keyed by the C# property name; a JSON conversion
// failure by its path ("$.credits"). On mapped endpoints (MapEntityEndpoints) no MVC runs: a DataAnnotations failure
// is the 400 above, "errorDetails" included.
{ "title": "One or more validation errors occurred.", "status": 400,
  "errors": { "Credits": ["The field Credits must be between 0 and 5."] } }

// GET /api/products/7/attachments — a List endpoint, so no "count"; the file metadata is NESTED
{ "items": [ { "id": 5, "objectId": 7, "attachmentId": 91, "objectType": "Product", "sortOrder": 0,
               "uri": "https://localhost:5001/api/products/7/files/manual.pdf?inline=true",
               "attachment": { "id": 91, "fileName": "manual.pdf", "contentType": "application/pdf",
                               "length": 20481, "created": "2026-08-13T09:12:44Z" } } ],
  "duration": 4 }
```

⚠️ **A null value is absent from the payload, not `null`.** `ConfigureDefaultJsonOptions()` sets
`DefaultIgnoreCondition = WhenWritingNull`, so an unset timestamp or a foreign key an action just cleared is
**omitted** — which is why no sample above carries a `null`. A client asserting `assignedEmployeeId === null`
after the action that cleared it fails against a correct API: test for absence (`== null`), and never read a
missing key as "this entity has no such field".

⚠️ **Nest a Core/summary DTO and its collections are absent, not empty.** A UI reading `status.transitions`
off a nested `StatusCoreDto` gets `undefined`, with no error — and on the front end `fromPool` rehydrates it
into the real model *class*, so it looks right in a debugger. Widen the nested DTO, or load that entity's
own endpoint.

### What a save answers with

After a save, `POST`, `PUT`, `PATCH` and `POST save` read the row again through the entity service's `Details(id)` and answer what `GET /{id}` would, except for what a `DetailsQuery` handler of the app's own adds: the re-read does not run it ([`entities.patterns.md`](./entities.patterns.md) → *Replacing one operation for one entity*). Keep that default unless the re-read loads heavy related data the client does not use after a save. `e.SetReadBehavior(...)` changes it for one entity, `o.RefetchAfterSave` in `UseEntities()` for all:

| Setting | The response |
|---|---|
| `RefetchAfterSave.Always` (default) | the row, re-read with every include |
| `Always` with includes, complex `For<…, TSortBy, TIncludes>()` only | the row, re-read with the named includes |
| `WhenProcessorsRegistered` | as `Always` when the entity has a processor, otherwise as `Never` |
| `Never` | the saved input, mapped to the DTO |

<!-- no-compile -->
```csharp
// using Regira.Entities.Models;   ← RefetchAfterSave
// a form that edits the lines: the response leaves out the order's long event history
e.SetReadBehavior(RefetchAfterSave.Always, OrderIncludes.Lines | OrderIncludes.LineProducts);
```

- **Named includes** are loaded on top of what `Includes(...)` loads without a flag, and the processors receive those flags. `0` re-reads the row without flagged includes. So a relation the response must leave out is flag-gated in `Includes(...)`, a to-one too (the exception to §Step 4's rule), and list rows that show it ask for it: `?includes=Customer`, in a `regira` SPA `baseQueryParams: { includes: ["Customer"] }`. A navigation left out is absent from the response, not empty: the client must not store it as "none", and calls `GET /{id}` when it needs the rest. A `regira` SPA form takes the response as its item, so it loses that navigation unless the slice's service keeps it: `regira_modules.vue.entities` → `entities.signatures` → *A save whose answer leaves relations out*. Name the navigations a processor or an after-mapper reads too, or it counts and sums what was not loaded. With `WhenProcessorsRegistered` they count only when it re-reads; with `Never` the call throws `ArgumentException`.
- ⚠️ **With named includes, an override of `Details` does not run for the re-read**: it goes through the service's `List` with includes. A repository or wrapping service that adds data in `Details` fills it in a processor when it is `[NotMapped]`; one that hides a stored value follows §Step 7. Or keep the default.
- ⚠️ **`Never` answers with what was sent.** Generated keys and computed columns are there. Missing are references (`customer` next to `customerId`), collections the client did not send, values a database trigger writes and values a processor fills in. An after-mapper still runs. No processor runs, so a column the client did not send (`[ServerOwned]`, or any on a `PATCH`) shows its stored value, also one a processor masks in other answers: leave a column to hide out of the DTO (§Step 7).
- **A row the caller's filters hide after the save** (a caller who may create an invoice line but not read it) answers with the saved input, as `Never` does: the write is kept, and the answer is not `null`. An update of a row hidden before the save answers `null` (404). A unit of work that needs the stored row back sends as a system identity (§Security & Authorization → *Scope before any early return*), and keeps that row out of the caller's response.
- The last call defines the entity's whole behaviour. The attachment routes do not use this setting.

> **→ See:** [`entities.signatures.md`](./entities.signatures.md) — Response Types

---

## Quick Reference: Built-in Entity Interfaces

| Interface | Properties | Related Services |
|---|---|---|
| `IEntity<TKey>` | `Id (TKey)` | `FilterIdsQueryBuilder` |
| `IEntityWithSerial` | `Id (int)` | *(same as `IEntity<int>`)* |
| `IHasCode` | `Code (string?)` | Normalizers |
| `IHasTitle` | `Title (string?)` | Normalizers, `FilterTitle` |
| `IHasDescription` | `Description (string?)` | Normalizers |
| `IHasNormalizedContent` | `NormalizedContent (string?)` | `FilterHasNormalizedContentQueryBuilder` |
| `IHasCreated` | `Created (DateTime)` | `HasCreatedDbPrimer`, `FilterHasCreatedQueryBuilder` |
| `IHasLastModified` | `LastModified (DateTime?)` | `HasLastModifiedDbPrimer`, `FilterHasLastModifiedQueryBuilder` |
| `IHasTimestamps` | `Created, LastModified` | Both timestamp services |
| `IArchivable` | `IsArchived (bool)` | `ArchivablePrimer`, `FilterArchivablesQueryBuilder`, archived query filter (`DbContextWiring.ArchivedQueryFilter`) |
| `IHasConcurrencyToken` | `ConcurrencyToken (Guid)` | `HasConcurrencyTokenDbPrimer`, concurrency-token convention (`DbContextWiring.ConcurrencyTokens`) — [`entities.patterns.md`](./entities.patterns.md) → Optimistic concurrency |
| `ISortable` | `SortOrder (int)` | `RelatedCollectionPrepper`, `EntityExtensions.SetSortOrder` |
| `IHasStartDate` | `StartDate (DateTime?)` | *(contract only)* |
| `IHasEndDate` | `EndDate (DateTime?)` | *(contract only)* |
| `IHasStartEndDate` | `StartDate, EndDate` (both `DateTime?`) | `QueryExtensions.FilterIsActiveOn(date)` — call it yourself; no global filter |
| `IHasObjectId<TKey>` | `ObjectId (TKey)` | Attachments |
| `IHasAttachments` | `HasAttachment, Attachments` | Attachments module |
| `IHasUserId` | `UserId (string?)` | *(contract only)* |
| `IHasSlug` | `Slug (string?)` | *(contract only)* |
| `IHasUri` | `Uri (string?)` | *(contract only)* |
| `IHasDefault` / `IHasDefault<TKey>` | `IsDefault (bool)` | *(contract only)* |

A *(contract only)* interface has no built-in service: scope an owner filter, prepper or validator to it yourself.

> **The date interfaces are contracts, not automatic filtering.** `StartDate`/`EndDate` are **nullable** (implementing them with non-nullable `DateTime` fails `CS0738`), and **no global filter** consumes them — nothing narrows a query for you. There is one built-in helper you call yourself: `query.FilterIsActiveOn(date)` (`Regira.Entities.EFcore.Extensions.QueryExtensions`, constrained to `IHasStartEndDate`), which matches rows whose period contains `date`, treating either bound as open when null; a null `date` filters nothing, as every other `FilterX(null)`. If your period is mandatory, plain non-nullable `Start`/`End` properties of your own are the better fit — and then the range filter is yours to write.

> **Nullability convention:** `IHasCode`/`IHasTitle`/`IHasDescription`/`IHasNormalizedContent` declare their strings as `string?` — a contract convention, not enforcement. Need non-null? Add `[Required]` on the implementing property; the `string?` declaration stays — ❌ `public string Code { get; set; } = null!;` narrows the interface setter and warns `CS8767`, ✅ `[Required] public string? Code { get; set; }`.

## Quick Reference: Built-in Services

Registered by `options.UseDefaults()`; can also be registered manually.

### Global Filter Query Builders

| Class | Applies to | Filters on |
|---|---|---|
| `FilterIdsQueryBuilder` | All entities | `Id`, `Ids`, `Exclude` — the lookup by id of every route by id rests on it |
| `FilterArchivablesQueryBuilder` | `IArchivable` | `Archived` — `null` falls back to `EntityQueryOptions.DefaultArchivedFilter` (`Excluded`). Translates the **opt-ins** only; hiding archived rows is the archived query filter (auto-wired by `UseDefaults()`) |
| `FilterHasCreatedQueryBuilder` | `IHasCreated` | `MinCreated`, `MaxCreated` (interpreted as UTC) |
| `FilterHasLastModifiedQueryBuilder` | `IHasLastModified` | `MinLastModified`, `MaxLastModified` (interpreted as UTC) |
| `FilterHasNormalizedContentQueryBuilder` | `IHasNormalizedContent` | `Q` keyword search |

Each of these has a `TKey`-generic variant; the parameterless names are int-keyed. A global filter only
accepts search objects matching its own key type, so non-int entities need the matching variant registered
(`AddDefaultGlobalQueryFilters<TKey>()` does this automatically).

### Primers

| Class | Applies to | Behaviour |
|---|---|---|
| `HasCreatedDbPrimer` | `IHasCreated` | Sets `Created` (UTC) on insert; normalizes client-supplied values to UTC |
| `HasLastModifiedDbPrimer` | `IHasLastModified` | Sets `LastModified` (UTC) on update |
| `ArchivablePrimer` | `IArchivable` | Soft-delete: sets `IsArchived = true` and writes nothing else of the row (what the later primers stamp aside); undoes EF's cascade to the loaded dependents first, so they stay as they are — a dependent removed in the same raw save as its parent is kept too |
| `HasConcurrencyTokenDbPrimer` | `IHasConcurrencyToken` | Mints a new `ConcurrencyToken` on every update (a soft delete included) and on insert when empty |

### Normalizer Services

| Interface | Implementation | Role |
|---|---|---|
| `INormalizer` | `DefaultNormalizer` | Normalizes a string value |
| `IObjectNormalizer` | `ObjectNormalizer` | Processes `[Normalized]` attributes |
| `IEntityNormalizer` | `DefaultEntityNormalizer<IEntity>` | Orchestrates entity normalization |
| `IQKeywordHelper` | `QKeywordHelper` | Parses Q search strings with wildcard support |

---

## Security & Authorization

Generated endpoints ship **anonymous** — no controller base carries `[Authorize]`. Every scaffolded endpoint, including delete and attachment download, is public until the app adds authorization.

- Put `[Authorize]` on your controller subclass (use `[AllowAnonymous]` per action for exceptions): `[Authorize] public class ProductController : EntityControllerBase<Product, ProductDto, ProductInputDto>;`. Mapped endpoints take it on the group — `app.MapEntityEndpoints().RequireAuthorization()` — with `e.Endpoints(o => o.AllowAnonymous(…))` for the exceptions.
- **Row-level scoping:** register a global filter query builder that applies the caller's scope (tenant/owner) to every query — inject `IHttpContextAccessor` in its constructor and filter on the claim. Register it once, app-wide, with `options.AddGlobalFilterQueryBuilder<OwnerFilter>()` inside `UseEntities(options => …)` (`using Regira.Entities.DependencyInjection.QueryBuilders;`), not per entity: an `e.AddFilter<T>()` filter is bound to that entity's search object and is not a global filter. The claim reaches the principal the same way whichever scheme authenticated the caller (bearer token, cookie session, API key), so the filter needs no knowledge of which one is in use. The filter pipeline runs on **every controller path**: List, Search, `Details(id)` (the id goes through the same filters), and the write endpoints' existence checks — so `PUT`/`PATCH`/`DELETE` on a foreign row 404 as well. Global filters are registered transient and resolved with the entity service, in the scope its `DbContext` comes from, so a filter may inject scoped services (the `DbContext`, a current-user service); a background job resolves the entity service from a scope it creates.
- **What a scoping filter cannot do:** validate **create** (the client supplies the FK — stamp/verify `OwnerId` from the claim in a prepper, never trust the body) or guard **direct `IEntityService` calls** in custom code, which bypass the controller's filtered existence checks. Two variants of the create hole bite hardest:
  - ⚠️ **An owner's row scope does not reach its attachments.** The per-owner link entity (`ProductAttachment`) has no owner column and no navigation back, so a filter that scopes the owner never runs on it. Every attachment route — `GET attachments`, `attachments/{id}`, `{objectId}/attachments`, both downloads (`files/{id}`, `{objectId}/files/{name}`), and the link's `PUT` and `DELETE` — then reads across owners: any signed-in user lists, downloads, edits and deletes every user's files. Give a row-scoped owner with attachments a second global filter, on the **link** entity, that reruns the owner's scope through the owner's `DbSet` (`db.Products.Any(p => p.Id == link.ObjectId && p.OwnerId == userId)`) with the same exemptions, registered app-wide beside the owner's — the shape is in [`entities.examples.md`](./entities.examples.md) → Attachments. With it, those routes answer 404 for another owner's file; check one by id as a second user.
  - ⚠️ **An attachment upload is a create no filter sees, the link filter included.** `POST /{owner}/{id}/files` takes the owner id from the **route**, stamps it on a new link row and saves — no query runs, so no global filter applies, and any authenticated caller can attach a file to a row they cannot read. Add a validator on the **link** entity (registered on its `HasAttachments` builder: §Attachments, the link-rule callout after step 7) that re-runs the owner's scope over the owner's `DbSet` on `Add` and throws `EntityNotFoundException` when it resolves nothing, so the upload answers **404**, as the read path does for a foreign row (§Error Handling); a row the caller reads but may not change throws `EntityForbiddenException` (403).
  - ⚠️ **A row scope does not reach an `Include`.** A global filter runs on its own entity's queries only: `Include(x => x.Comments)` on the parent loads every child row, the ones the child's filter hides included (internal notes, another tenant's rows). Keep a scoped child off the parent's DTO and includes and read it through its own endpoint, or repeat the predicate in a filtered include. When it depends on the caller (staff see the notes, a customer does not), write the includes as an `IIncludableQueryBuilder<TEntity, TKey, TIncludes>` class that takes the current-user service in its constructor, registered with `e.AddIncludes<T>()` (complex `For<…, TSortBy, TIncludes>()` only): the inline `Includes(...)` lambda gets no services. A to-one is no exception: a scoped reference that another entity includes on every row (a staff-only Employee as a ticket's Assignee) reaches every caller of that entity with each column its DTO maps, so map it to a narrow core DTO (Id, Name) there.
  - ⚠️ **Read scope is not write scope.** The write endpoints' existence checks run the *same* filter, so a read scope you widened deliberately — a manager who may see their reports' rows — silently grants that manager `PATCH`/`DELETE` on them too. When the two differ, keep the filter at read width and put the ownership check in a validator, which runs on a delete too (no prepper does).
- **Scope before any early return.** The idiomatic query-builder shape opens with `if (so == null) return query;` — for a security filter that is a hole, because every read that hands the filter a null search object would skip the scoping entirely: `List()` and `Count()` called without one, `POST /{entity}/list` or `/search` with the body `[]` (an empty list filters as one null search object), and every query of an entity whose key type is not the filter's, `Details(id)` included — a search object of another key type reaches the filter as null, and `GlobalFilteredQueryBuilderBase<TEntity>` is the int-keyed variant. Derive from `GlobalFilteredQueryBuilderBase<TEntity>` (it runs on every query and takes no search object; override `Build(IQueryable<TEntity> query, ISearchObject<int>? so)` — a worked one is [`entities.blueprints.md`](./entities.blueprints.md) → Read scope — the owner and its links), apply the ownership predicate unconditionally, and return `query.Where(_ => false)` when no identity resolves — an anonymous or stale-token call must see nothing, not everything. A seeder or hosted job has no request either, so its `IEntityService` reads see nothing too — and so does `Modify`, whose re-read of the stored row then finds none and saves nothing: give it an explicit identity through a context it sets (the shape of `WritableTenantContext` in [`entities.blueprints.md`](./entities.blueprints.md) → Multi-tenancy — IHasTenantId + global filter + primer). Its reads may go to the `DbContext` directly, as §Seeding via IEntityService reads keys, but its writes still go through the service, and a `Modify` there needs the identity. Don't equate "no `HttpContext`" with "system": work started from inside a request inherits that request's context.
- **Multiple global filters accumulate (AND).** Every registered filter whose `TEntity` the entity satisfies runs, and their predicates compose — so an `IHasUserId`-wide filter and a `ShoppingList`-specific one both apply. `TEntity` may be an interface, a base class, **or the concrete entity type**. ⚠️ A filter scoped to an interface or base class gets the query cast to that type: `query.ElementType` is that type, never the entity, so a check on it for one entity silently never matches. Give a rule that differs per entity (an administrator who sees every order, but not every cart) a filter on that entity, and scope the shared one to a marker interface the entity does not carry: filters accumulate, so a bypass in one does not lift the other. The one case that does *not* stack is the key variants of a single filter family (`FilterArchivablesQueryBuilder` vs `<Guid>`): one variant runs, preferring the key-matching one. Two filters deriving separately from `GlobalFilteredQueryBuilderBase<>` are always distinct families and never suppress each other. A filter scoped to a type **no registered entity satisfies** never runs at all — startup validation warns about this, which is your signal that a security filter is inert.
- **Role/permission tiers** (admin vs editor): declare claim policies (`AddAuthorization(o => o.AddPolicy("EditorOnly", p => p.RequireClaim(...)))`) and gate the baseline with `MapControllers().RequireAuthorization("AdminOrEditor")`. For "everyone reads, some roles write", one global filter carries the tier — worked recipe with the traps in [`entities.patterns.md`](./entities.patterns.md) § Role-gated write authorization filter. ⚠️ Key that filter on your controller types and let it fail closed — a write to a controller it has no entry for, the account controllers included, is refused — and remember `POST /{entity}/search` and `POST /{entity}/list` are reads. Make it an authorization filter, which runs before model binding, and exempt only a write whose action carries `[AllowAnonymous]` itself: a controller opened for anonymous reads with `[AllowAnonymous]` keeps its writes gated. ⚠️ `RequireClaim`/`RequireRole` and any hand-written claim read must use the spelling the *validated* principal carries, and getting it wrong costs rows, not errors (next bullet). The claim contract is one lookup away in `security.instructions` → *Claims emitted per scheme* and *Claim normalization*. The schemes do **not** all agree on the role claim type (`role`, Entra's `roles`, and the long `ClaimTypes.Role` URI are all in play), so read roles with `User.FindRoles()` and scopes with `User.HasScope()` rather than a single `HasClaim`; the external bearer, Entra ID, OpenID Connect and cookie (`SignInWithClaimsAsync`) schemes normalize the principal, so the canonical `sub`/`name`/`email`/`role` spellings are present alongside the provider's. The self-issued JWT (`AddJwtAuthentication`) runs no normalizer: it carries `role` and `name` as issued (`role` once Identity's `RoleClaimType` is set to it, `security.instructions` → *Roles end-to-end*), and `sub` arrives as `ClaimTypes.NameIdentifier`. The API key spells the role as the `ClaimTypes.Role` URI.
- **Verify per identity, not per endpoint.** Log in as each role (and each tenant) and compare `GET /{entity}/search` totals: an administrator sees more than an owner, a second tenant sees none of the first's. A filter that never ran, a role claim that did not survive validation, and a scope matching no registered entity all answer **200 with fewer rows** — invisible to a build, to DI validation, and to a single-user smoke test. Do this once per app after the first scoped entity works, then whenever a filter or claim changes.
- An attachment's content type follows its file name — never the `Content-Type` a client declared, whoever writes the row — and a download is served with `X-Content-Type-Options: nosniff` and, for every file but a PDF, `Content-Security-Policy: sandbox`, so it runs no script on the API's origin. Still restrict extensions at the app level when accepting uploads from untrusted users.

---

## Troubleshooting

*Grouped by symptom — fetch one group, not the whole table. Most rows are silent failures: a clean build, a 200, and a wrong result. If nothing matches: signatures → [`entities.signatures.md`](./entities.signatures.md), namespaces → [`entities.namespaces.md`](./entities.namespaces.md), a working example → [`entities.examples.md`](./entities.examples.md).*

### Troubleshooting — reads: data missing from responses

| Problem | Likely Cause | Fix |
|---|---|---|
| Navigation properties not loaded | Missing `Includes` config or wrong flag | Check `e.Includes(...)` and that the client sends the correct `includes` flag |
| Nested collection comes back **empty** in an API response | The navigation was never eager-loaded — almost never a mapping problem | Add the eager-load in `e.Includes(...)` (never `Filter(...)` — filters pick rows, includes load navigations). If the child DTO's shape genuinely differs from the entity, add a mapping rule (§Step 10); `AddMapping<…>()` alone changes nothing on Mapster |
| A relation loads, then vanishes from responses after adding another `Includes(...)` | `Includes(...)` registrations are **last-write-wins** — the second call replaced the first (single `IIncludableQueryBuilder`) | Merge all eager-loads into **one** `Includes` lambda (§Step 4) |
| Filter not applied | Query builder not registered or wrong `SearchObject` property name | Verify `e.AddFilter<>()` or `e.Filter(...)` and check property names |
| A list page comes back **short** (`items` < `pageSize`) while `/search` still **counts** the rows; the shortfall looks like an off-by-one in paging | An `IArchivable` principal behind a **required** FK. On `net10.0` the archived filter propagates into the `Include` as an inner join, so a dependent whose parent is archived drops out of `items`; the count query has no join. A sort that interleaves parents (`SortOrder`, `Title`) loses about one row per page, which is why it reads as a paging bug. Startup validation warns on the shape | Reference data: don't make it `IArchivable` — real `DELETE` + `OnDelete(Restrict)`, or an optional FK. An aggregate parent whose dependent you also query directly: mirror the filter on the dependent ([`entities.patterns.md`](./entities.patterns.md) → Soft Delete → *Before you make reference data `IArchivable`*) |
| `?q=` matches **nothing** — every search empty, 200, no error, no warning | The entity implements `IHasNormalizedContent` but nothing fills `NormalizedContent`: `[Normalized]` sits on the class instead of the property, or there is no attribute at all. The global `Q` filter then ANDs a match against `null` | Put `[Normalized(SourceProperties = [...])]` on the `NormalizedContent` **property** (§Step 1 — all-or-nothing note, §Normalizing). Rows saved before the attribute existed stay empty until re-saved |
| `?q=` returns **everything**, unfiltered | The entity doesn't implement `IHasNormalizedContent` and has no custom filter — startup logs *"?q= text search is silently ignored for: X"* — or its custom filter never reads `so.Q` — *"?q= text search is ignored by the custom filters of: X"* | Implement `IHasNormalizedContent` with a `[Normalized]` source (§Step 1), or read `so.Q` in the filter (`FilterQ`) |
| `?q=` finds fewer rows than it should, or none once a domain filter is on | A per-entity `Q` filter in your query builder ANDs on top of the global one | Delete it — keyword search is already global for `IHasNormalizedContent` entities (§Step 6 — *Don't write a `Q` filter*) |
| `?q=` returns nothing although the text is clearly in the row | `NormalizedContent` holds raw text while the query term is normalized — punctuation the normalizer deletes never matches | Write `NormalizedContent` through `[Normalized]` or `INormalizer.Normalize(...)` (§Normalizing — the normalize contract) |
| A computed / `[NotMapped]` field is `null` on a row nested inside another entity's response, but filled on the entity's own endpoint | Processors and after-mappers run only in their **own** entity's read pipeline — never inside another entity's projection | Expected. Render `null` as empty (not `0`), or fetch the child list from its own endpoint (§Step 7) |
| A row vanished after `DELETE` and no payload brings it back | The entity is `IArchivable`: the row is archived, lists hide it and `GET /{id}` 404s | Keep `IsArchived` on `TInputDto` and send `false`; read the row with `?archived=included` (or list the recycle bin with `?archived=only`) ([`entities.patterns.md`](./entities.patterns.md) → Soft Delete) |
| Mapping errors | Mapster/AutoMapper not configured or property name mismatch | Ensure `options.UseMapsterMapping()` is called; check DTO property names. `No map from X to Y`: under `UseManualMapping()` pass that map (Step 10) |

### Troubleshooting — writes: not persisting, or silently overwritten

| Problem | Likely Cause | Fix |
|---|---|---|
| Save not persisting | `SaveChanges()` not called | Base controllers call it automatically; direct `IEntityService` callers (services, jobs, seeding) must `await service.SaveChanges()` themselves. |
| A related collection gets emptied or its rows reassigned after saving the parent | The parent's DTO **carried** the collection, so `Related()` diffed it as *owned* and overwrote it to match — an empty list deletes every row (only `null` is a no-op). Common when the element entity is also independently managed via its own `.For<>()`/`IEntityService<T>` | First check the parent's `TInputDto`: dropping the collection from it makes the sync a no-op and lets both coexist, while the entity declares the collection without an initializer (§Step 1) — with `= []` the mapped entity keeps that `[]`, and every row is deleted. If the parent must send it, pick one authority — drop the `.For<>()`, or drop the `Related()` and load via `Include()` in the query builder (§Relationship Patterns — Decision Table) |
| Owned child rows are **gone** after a save that never touched them (a status-only PATCH) | An omitted collection reached the sync as `[]` (= delete all) instead of `null` (= untouched): the input DTO or the entity initializes it (`= []`), the input DTO declares it non-nullable, or the client sent an empty array | Declare it nullable, with no initializer, on the input DTO (`ICollection<TChildInputDto>? Lines { get; set; }`, §Step 5) and on the entity (§Step 1); a client that isn't editing the rows omits the property |
| A row is inserted **with a client-supplied id**, or SQL Server answers *"Cannot insert explicit value for identity column"* | A positive id that matches no stored row is treated as an explicit insert — a stale key for a row someone else deleted. Only negative temp keys are cleared; `0` and `null` were never set | Reload before saving instead of resending the stale row (§Step 8 — *How the sync classifies an incoming row*) |
| A computed total zeroes after a PATCH that didn't touch the lines | The prepper collapsed `null` (collection not sent) and `[]` (delete-all) into one branch and summed an absent collection | Branch on `null` and re-read the persisted children before summing (§Step 5; [`entities.examples.md`](./entities.examples.md) — Additional Patterns > Prepper) |
| Edits to entities saved in an earlier `SaveChanges` wave don't persist | EF change tracker is cleared after every `SaveChanges()` — the entity is now detached; later mutations are silently dropped | Re-attach with `await service.Modify(entity)` (or `Save`), then call `await service.SaveChanges()` again |
| `DELETE` archives the row but it still shows up in lists, `GET /{id}` and included collections | No archived query filter on the model — the registered builder translates the opt-ins only. Either the wiring never reached the context (non-generic `UseEntities()`, or `WireDbContext(...)` without `ArchivedQueryFilter`), or the `DbContext` was constructed by hand and never saw the service collection | Register with `UseEntities<TContext>(e => e.UseDefaults())`; for a hand-built context add `.AddArchivedQueryFilter()` to its options ([`entities.patterns.md`](./entities.patterns.md) → Soft Delete). Startup validation reports the DI case as an error |
| Restore 404s / a repeated `DELETE` 404s, only on an entity with a custom read service | The service implements `Details(id, ct)` only and inherits the default `Details(id, archived, ct)`, which cannot see archived rows | Override **both** `Details` overloads on the custom read service / repository |
| `DELETE` erases the row instead of archiving it | `IArchivable` not implemented, or `ArchivablePrimer` not registered | Implement `IArchivable`; use `UseDefaults()` |
| A `Restrict` FK lets the parent delete anyway (no 409) | SQLite enforces foreign keys only when the connection string sets `Foreign Keys=True` | Add it to the connection string ([`entities.setup.md`](./entities.setup.md) → P3) |
| Save/delete returns **409 Conflict** (`ProblemDetails` title "Conflict") on a valid-looking payload | A DB constraint rejected the change — required FK points at a nonexistent parent, duplicate unique key, or a delete under `Restrict` (§Error Handling); the response detail is generic — the constraint name is in the server log (warning) | Fix the data, or check it in a validator → field-level 400 (§Step 8 → Validators) |
| A user's edit silently overwrites another user's change — no 409 | No concurrency token, or it never round-trips: missing from the read or input DTO (the client then sends the default, which is not checked), an application-owned token nothing re-mints, or a token not declared a version stamp — a `[ConcurrencyCheck]` token without `[VersionStamp]` is a data column, compared with the stored row however a primer moves it | Implement `IHasConcurrencyToken`, or declare a token of your own `[VersionStamp]` and mint it in a primer, and put it on both DTOs ([`entities.patterns.md`](./entities.patterns.md) → Optimistic concurrency). Startup validation warns about a DTO without the property and about an undeclared token shaped like a stamp |
| Every PUT/PATCH answers **409 "Concurrency conflict"**, even with a single user | The entity initializes its token (`= Guid.NewGuid()`) and the input DTO has no property for it, so each mapped entity carries a token the row never held; or an input DTO initializes it, so a client that leaves it out sends that value; or the client resends the token it read before its own last save | Remove the initializers and add the property to both DTOs; take the new token from the `SaveResult` after each save |
| An owner `DELETE` answers **500** *"a circular dependency was detected in the data to be saved"*, or SQL Server refuses the migration with **Msg 1785** (*may cause cycles or multiple cascade paths*) | The owner holds a foreign key to one of its own child rows (a cover image among its images), so the two tables reference each other | [`entities.patterns.md`](./entities.patterns.md) → *An entity that references one of its own children* |
| Any endpoint answers **500 with an empty body** | The host registers no problem details: an unhandled exception goes out bare, with no `traceId` to find it in the log by | `builder.Services.AddProblemDetails()` and `app.UseExceptionHandler()` right after `builder.Build()`, as the project templates have them; the response then carries a `traceId` to find the request's log lines by (on .NET 9 and later: .NET 8 writes the 500 problem without one) |
| A dashboard/report endpoint answers **500** on a green build; the log says *"The LINQ expression … could not be translated"* or *"Translating this query requires the SQL APPLY operation"*, or a `NotSupportedException` | An untranslatable construct in the query: a record constructor in the projection, a correlated `SelectMany` (`CROSS APPLY` — absent on SQLite), **a method of your own called on the row**, date arithmetic between two columns on SQLite (`x.End - x.Start`), a decimal `Min`, `Max` or `OrderBy` on SQLite under EF Core 9 (`net8.0`), or a provider-specific `EF.Functions` member (`DateDiff*` is SQL Server only) | The full list with the translating alternative for each is in [`entities.patterns.md`](./entities.patterns.md) § Cross-entity aggregates & report endpoints |

### Troubleshooting — compiler errors

| Problem | Likely Cause | Fix |
|---|---|---|
| CS0246: type or namespace name could not be found | Namespace guessed or copied from wrong source | Look up the exact namespace in [`entities.namespaces.md`](./entities.namespaces.md) |
| CS0246 on `FilteredQueryBuilderBase<>` / `IFilteredQueryBuilder<>` / `ISortedQueryBuilder<>` / `IIncludableQueryBuilder<>` | Reached for `Regira.Entities.EFcore.QueryBuilders` (which holds the *concrete* implementations) | These bases and interfaces live in **`Regira.Entities.QueryBuilders.Abstractions`** — the EFcore namespace only holds the concrete `QueryBuilder<>`/`SortedQueryBuilder<>` types you rarely reference directly |
| CS1593: wrong number of args on `SortBy(...)` | Using two-arg lambda `(query, sortBy) =>` with a simple `For<>` builder that has no `TSortBy` type parameter | Simple builders take a 1-arg lambda: `e.SortBy(query => ...)`. The 2-arg form `(query, sortBy) =>` is only available with complex builders — `For<TEntity, TSearchObject, TSortBy, TIncludes>()` or `For<TEntity, TKey, TSearchObject, TSortBy, TIncludes>()` |
| CS1061: no `.AfterInput` after `.After<TImplementation>()` | The class-based `After<T>()` returns the untyped builder — `TDto`/`TInputDto` are dropped | Chain the typed `.After(...)`/`.AfterInput(...)` inline on the `UseMapping<TDto, TInputDto>()` builder; use `.After<T>()` only when nothing typed follows |
| CS1061: `RelatedEntityBuilder<…>` does not contain a definition for `<Nav>`, on `e.Related(x => x.Nav, x => …)` | The prepare lambda did not compile (often a missing `using` for an app helper such as `Prepare()`), so overload resolution fell through to the `configure` overload and reports that error instead | Fix the lambda, or name it so the compiler reports the real error: `e.Related(x => x.Nav, prepareFunc: x => …)` |
| `List(null)` compiler error | Ambiguous overload between typed and untyped variants | Omit the argument (`service.List()`) or cast: `service.List((TSearchObject?)null)`. **`Count` differs by interface:** the typed `IEntityService<…, TSearchObject>` has a parameterless `Count()`, but the universal `IEntityService<TEntity, TKey>` exposes only `Count(object? so)` — call `await service.Count(null)` when you hold the universal interface (e.g. seeding). |
| `SetSortOrder()` won't resolve on a child collection | The extension targets `IEnumerable<ISortable>`; it resolves on `ICollection<T>`/`IEnumerable<T>` only when the element type `T` statically implements `ISortable` (covariance) | If `T : ISortable`, call it directly: `items.SetSortOrder()`. If the element type isn't statically `ISortable`, cast first: `(items as IEnumerable<ISortable>)?.SetSortOrder()` |
| Wrong method name, parameters, or return type | Signature guessed or assumed | Look up the exact signature in [`entities.signatures.md`](./entities.signatures.md) |

### Troubleshooting — startup, DI and registration

| Problem | Likely Cause | Fix |
|---|---|---|
| No startup-validation lines in the log | The host runs as Production (`Hosting environment: Production`) — started without its launch profile (`dotnet run --no-launch-profile`) or published; the validation runs in Development only | Start with the launch profile or `ASPNETCORE_ENVIRONMENT=Development`, or turn it on everywhere with `o.ConfigureValidation(v => v.Enabled = true)` |
| Normalizer not running | Interceptor not wired — no `UseDefaults()` and no `WireDbContext(NormalizerInterceptors)` | Call `UseDefaults()` (or `e.WireDbContext(DbContextWiring.NormalizerInterceptors)`) — startup validation warns about this in Development |
| Primers not running | Interceptor not wired — no `UseDefaults()` and no `WireDbContext(PrimerInterceptors)` | Same as above |
| A validator never runs | Its scope matches no registered entity (a `Related()` child is validated through its parent); the write service calls `EntityWriteService`'s constructor without validators; a custom repository does not take `IEnumerable<IEntityValidator>`; or the write path takes them and skips them — a custom repository that never calls `ValidateItem`, an override of `Remove` that skips `base.Remove` | Startup validation warns about the first three; the last one it cannot see — §Step 8 → Validators |
| Reactor never runs | Interceptor not wired (no `UseDefaults()`, no `DbContextWiring.Reactors`); or the save ran inside a transaction that was never committed through EF | Wire it (startup validation warns); commit through the `IDbContextTransaction` — §Step 9 → Reactors |
| `EntityControllerBase<>` constructor errors / DI fails to resolve controller | Explicit constructor injecting `IEntityService<>` declared inside the controller class | Drop the `IEntityService<>` parameter — `EntityControllerBase<>` resolves its service internally via the framework; a constructor is needed only for what your own actions use |
| `EntityWrappingServiceBase` — infinite loop | Inner service is the wrapper itself | Ensure `UseEntityService<T>()` registers the wrapper; `AddTransient` registers the interface |
| Production logs *The license key is a trial key, which grants no license for production use* | The only key for `regira.entities` is a trial key | Register a Community or a Commercial key (§License requirement). Nothing is limited meanwhile, and development and tests need no key |
| Production logs *Regira.Entities runs in Production without a license key* | No key covering `regira.entities` loaded: `Regira:LicenseKeys` missing, misspelled or a single string instead of an array | Register the key (§License requirement); an unreadable key shows as an error under `Regira.Licensing`. Nothing is limited meanwhile |

### Troubleshooting — packages and provider versions

| Problem | Likely Cause | Fix |
|---|---|---|
| `dotnet restore` fails with "Detected package downgrade" | Project targets a framework that is lower than what a dependency requires | Use latest `<TargetFramework>` in the `.csproj` |
| Clean build, then `System.MissingMethodException` (e.g. `RelationalQueryCompilationContext..ctor`) on the **first query** | The EF Core **provider** package major doesn't match the EF Core version Regira targets for your TFM (Regira's EF Core packages multi-target) | Pin the provider (`Microsoft.EntityFrameworkCore.Sqlite`/`.SqlServer`/`Npgsql.EntityFrameworkCore.PostgreSQL`/`MySql.EntityFrameworkCore`) to the matching major: `net8.0`/`net9.0` → `9.x`, `net10.0` → `10.x` |

---

## See Also

- [Entities Examples](./entities.examples.md) - Code examples and patterns (incl. query-extensions reference)
- [Entities Patterns](./entities.patterns.md) - Feature recipes (soft delete, audit, hierarchy, bulk, interceptors, auto-truncate)
- [Entities Blueprints](./entities.blueprints.md) - Domain blueprints (contact data & addresses, stakeholders, entity labels, multi-tenancy, recursive entities, identity users, virtual entities)
- [Entities Namespaces](./entities.namespaces.md) - Namespace reference
- [Entities Signatures](./entities.signatures.md) - Exact method signatures for all interfaces and classes

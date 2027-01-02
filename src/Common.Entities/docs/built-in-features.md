# Ready to use Features

## Entity Services

### Wrapping service

**EntityWrappingServiceBase**: *Create a pipeline of services that wrap around an inner service.
Different responsibilities can be implemented in separate services.*

Samples:
- Auditing (Can also be done using Primers for write operations)
- Security
- Caching

<!-- no-compile -->
```csharp
.For<Order>(e =>
{
    // define custom EntityService interface
    e.AddTransient<IOrderService, OrderService>(); // optional: if you want to inject the service by custom interface
    e.UseEntityService<OrderService>();
})
```

The wrapper takes the entity's repository, `IEntityRepository<…>`, as its inner service — see
[Services → Replacing the repository for one entity](services.md#replacing-the-repository-for-one-entity), which
also covers a repository of its own with `HasRepository`.

Possible overrides:

<!-- no-compile -->
```csharp
// Read
Task<TEntity?> Details(TKey id, CancellationToken token = default)
Task<TEntity?> Details(TKey id, ArchivedFilter? archived, CancellationToken token = default) // an archived-explicit read goes straight to the inner service: override both
Task<IList<TEntity>> List(TSearchObject? so = null, PagingInfo? pagingInfo = null, CancellationToken token = default) // not virtual on the complex base
Task<IList<TEntity>> List(object? so, PagingInfo? pagingInfo, CancellationToken token = default)
Task<IList<TEntity>> List(IList<TSearchObject?> so, IList<TSortBy> sortBy, TIncludes? includes, PagingInfo? pagingInfo, CancellationToken token = default)
Task<long> Count(TSearchObject? so, CancellationToken token = default) // not virtual on the complex base
Task<long> Count(object? so, CancellationToken token = default)
Task<long> Count(IList<TSearchObject?> so, CancellationToken token = default)

// Write
Task Save(TEntity item, CancellationToken token = default)
Task Add(TEntity item, CancellationToken token = default)
Task<TEntity?> Modify(TEntity item, CancellationToken token = default)
Task Remove(TEntity item, CancellationToken token = default)
Task<int> SaveChanges(CancellationToken token = default)
```


### Input Exceptions

**EntityInputException**: returned as BadRequest (400), a `ValidationProblemDetails` — the body model binding answers
with too. Its `errors` map each key to its messages, and its `errorDetails` list every error in order with its args:

```json
{
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": { "Code": ["A code is required."], "Total": ["ValueTooLarge"] },
  "errorDetails": [
    { "key": "Code", "message": "A code is required." },
    { "key": "Total", "message": "ValueTooLarge", "args": { "max": 10000 } }
  ]
}
```

`Errors` holds every error, several per key, and is what the body is built from; with no errors, the exception's
message goes out under the empty key. A message is a text the client shows, or a translation key it pairs with its
own messages — the Regira front-end shows the translation when it has one, and the message as is when it has not. An
error's `Args` are the values a translation fills in (`{max}`); only scalar ones reach the client, and `args` is left
out of an error that has none.
The keys go out as thrown: System.Text.Json applies no dictionary-key policy, so `nameof(Order.Status)` reaches a
camelCase client as `Status`. A host that sets `DictionaryKeyPolicy`, or serializes with Newtonsoft's camelCase
resolver, camelCases them, and the args' names too.

```csharp
public abstract class EntityInputException(string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public IList<EntityInputError> Errors { get; set; }          // pre-initialized
    // a view over Errors, one message per key (joined by a space): setting a key replaces its messages, so a key
    // added to a caught rejection reaches the 400; assigning a dictionary copies its entries
    public IDictionary<string, string> InputErrors { get; set; }
}

public record EntityInputError(string Key, string Message, IReadOnlyDictionary<string, object?>? Args = null);

public class EntityInputException<T>(string message, Exception? innerException = null)
    : EntityInputException(message, innerException)
{
    public T? Item { get; set; }
}
```

Throw the generic form; **catch the non-generic base**. A `catch` on the closed `EntityInputException<TEntity>`
misses one a prepper threw for a *related* entity (`EntityInputException<Product>` during an `Order` write).
The base is what `EntityExceptionFilter` and `[EntityConstraintConflict]` match, and what a hand-written
`catch` should match too.


### Constraint Exceptions

**EntityConstraintException**: thrown by the EFcore write services when `SaveChanges()` fails on a database
**integrity-constraint** violation — unique index, foreign key, NOT NULL, check. Detection is per provider
(SQLSTATE class 23, SQLite error 19, SQL Server 547/515/2601/2627 — `DbUpdateException.IsConstraintViolation()`
in `Regira.Entities.EFcore.Extensions`); transient faults (deadlocks, timeouts) are **not** wrapped and keep
throwing `DbUpdateException` subtypes. A write built on a stale read is an `EntityConcurrencyException` — see
[Concurrency Exceptions](#concurrency-exceptions).

```csharp
public class EntityConstraintException(string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    // generic detail returned to clients — provider messages can leak index names and other users' values
    public const string ClientMessage = "A database constraint rejected the change.";
}
```

- **Every web write surface returns 409 Conflict** with `ClientMessage` as the `ProblemDetails` detail —
  hand-written actions included: the entity and attachment controller bases carry `[EntityConstraintConflict]`,
  and the application-wide `EntityExceptionFilter` that `ConfigureDefaultJsonOptions()` registers covers every
  other controller with the same body. The provider's constraint message is logged server-side (warning) by the write service.
- **Direct callers** (seeding, jobs, custom services): `IEntityService.SaveChanges()` throws
  `EntityConstraintException` for a constraint failure and lets only transient faults through as
  `DbUpdateException`; `DbContext.SaveChanges()` throws EF's `DbUpdateException` for both. `Message` is the same
  generic text (safe to render anywhere); the provider message is on `InnerException` and in the write service's
  warning log.
- The response is deliberately generic — check the rule in a [validator](services.md#entity-validators) when the
  client should receive a field-level 400 instead; a validator also runs on the delete a `Restrict` FK refuses.


### Concurrency Exceptions

Concurrency checks are opt-in: they apply only to an entity that implements `IHasConcurrencyToken` or declares
a token of its own, which an app adds when several users edit the same rows or a stale write must not win.

**EntityConcurrencyException**: thrown by the EFcore write services when `SaveChanges()` fails with EF Core's
`DbUpdateConcurrencyException` — an `UPDATE`/`DELETE` that matched no row, because the row no longer holds the
concurrency token the client sent, or another writer removed it. The EF exception stays on `InnerException`, with
the conflicting rows in `Entries`.

```csharp
public class EntityConcurrencyException(string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public const string ClientMessage = "The record was changed or removed since it was read. Reload it and try again.";
}
```

- **The client's token is what gets compared.** Every version stamp — a concurrency token the server moves on the
  write — is checked against the value that arrived with the write, not against the row the update reloads. The
  token travels as an ordinary DTO field: put it on both the read and the input DTO, without an initializer.
- **A token is a version stamp only when it is declared one:** the database generates it on update (`[Timestamp]` /
  `IsRowVersion()`), it is `IHasConcurrencyToken.ConcurrencyToken`, or it carries `[VersionStamp]`
  (`Regira.Entities.Attributes`) — declare an application-owned token so. **Any other `[ConcurrencyCheck]` /
  `IsConcurrencyToken()` token is a data column** (`[ConcurrencyCheck] public string? LastName`), whatever moves it:
  the value on the entity is written — a change or a clear, or what a primer made of it — and the check compares the
  stored row, so only a write racing the save is caught.
- **A token the client leaves out is not compared** (`null`, empty, or the CLR default): the write goes through,
  only a write racing it is caught, and the empty value never overwrites the token — with `IHasConcurrencyToken`
  the primer still mints a new one. `PATCH` carries the stored value unless its body sets the token; `DELETE`
  carries none. `[VersionStamp(Required = true)]` refuses such an update instead: `EntityInputException` → 400
  keyed by the token's C# property name,
  `"errors": { "ConcurrencyToken": ["Required on an update: send the value read with the record."] }`, thrown before anything
  is attached. It serves on the marker's implementing `ConcurrencyToken` property too. An insert is never refused,
  and `PATCH` still passes on the merge base.
- **The token must move on every write.** `IHasConcurrencyToken` takes care of it: `UseDefaults()` declares its
  `ConcurrencyToken` a concurrency token and `HasConcurrencyTokenDbPrimer` mints a new one on every insert and
  update. A token the database moves (SQL Server `rowversion`, PostgreSQL `xmin`) needs nothing; an
  application-owned token you declare yourself needs a primer of your own, or two clients holding the same value
  both pass.
- **Every web write surface returns 409 Conflict** with a `ProblemDetails` titled "Concurrency conflict" —
  distinct from the constraint 409 — through the same `[EntityConstraintConflict]` attribute and
  `EntityExceptionFilter`.
- **Direct callers** (seeding, jobs, custom services): `IEntityService.SaveChanges()` throws
  `EntityConcurrencyException`, with EF's exception inside; `DbContext.SaveChanges()` throws EF's
  `DbUpdateConcurrencyException` itself. A failed save keeps the change tracker; reload and retry in a fresh scope.
- **A write through the raw `DbContext` is checked against the token the entity was loaded with.** Copying a
  client's token onto a tracked entity changes only its current value, so a stale client still wins; set
  `db.Entry(entity).Property(x => x.ConcurrencyToken).OriginalValue` to the client's token for the check to apply.
- Startup validation warns when a DTO has no property for a version stamp — every write would be last-write-wins —
  and reports an error when the input DTO has no property for a required stamp — every update would answer 400. It
  warns about `[VersionStamp]` on a property the model does not treat as a concurrency token, and about a `Guid`, an
  integer, `byte[]`, `DateTime` or `DateTimeOffset` token not declared a version stamp — of a registered entity or a
  `Related()` child — which is compared as a data column. A data column needs no DTO property. An initializer on the
  token answers 409 to every write, loudly, so it is not checked.

### Forbidden and not-found exceptions

**EntityForbiddenException** and **EntityNotFoundException** refuse a write for a reason that is no input error: the
caller may read the row but not change it (403), or a row the write needs does not exist for the caller (404). The app
throws them from a validator, a prepper or a request handler; the write service passes them through, and every web
write surface answers with a `ProblemDetails` whose `detail` is the exception's message, through the same
`[EntityConstraintConflict]` attribute, `EntityExceptionFilter` and `EntityExceptionEndpointFilter` as the 400 and the
409s. Without a message, each sends its `ClientMessage`.

```csharp
public class EntityForbiddenException(string message = EntityForbiddenException.ClientMessage, Exception? innerException = null)
    : Exception(message, innerException)
{
    public const string ClientMessage = "You may not change this record.";
}

public class EntityNotFoundException(string message = EntityNotFoundException.ClientMessage, Exception? innerException = null)
    : Exception(message, innerException)
{
    public const string ClientMessage = "The record was not found.";
}
```

A row the caller may not see at all belongs out of the query, in a global filter, where its writes answer 404 by
themselves; an attachment upload runs no query, so its link validator throws `EntityNotFoundException` instead.


## DbContext

**SetDecimalPrecisionConvention**: *Automatically configures decimal properties.*

<!-- no-compile -->
```csharp
using Regira.DAL.EFcore.Extensions; // external namespace

// In DbContext class
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    modelBuilder.SetDecimalPrecisionConvention(18, 2);
}
```

**AddArchivedQueryFilter / SetArchivedQueryFilter**: *Applies `e => !e.IsArchived` as a named EF Core query
filter to every entity type implementing `IArchivable`, which is what makes a soft-deleted row disappear from
reads — including inside `Include(...)`.*

*With `UseEntities<TContext>(e => e.UseDefaults())` the filter is wired into the context's options
automatically (`DbContextWiring.ArchivedQueryFilter`) and applied at model finalization, so a `DbContext`
registered through `AddDbContext` needs no soft-delete configuration of its own. The two forms below are for a
context built outside that wiring.*

<!-- no-compile -->
```csharp
using Regira.Entities.EFcore.Extensions;

// a DbContext constructed by hand — tests, a design-time factory, a seeding tool
new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
    .UseSqlServer(connectionString)
    .AddArchivedQueryFilter()
    .Options);
```

<!-- no-compile -->
```csharp
using Regira.Entities.EFcore.Extensions;

// or from the model, for a setup that opted out of DbContextWiring.ArchivedQueryFilter
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    base.OnModelCreating(modelBuilder);
    // model configuration, including your own HasQueryFilter calls, goes above
    modelBuilder.SetArchivedQueryFilter();
}
```

**AddConcurrencyTokenConvention**: *Declares `ConcurrencyToken` an EF Core concurrency token on every entity type
implementing `IHasConcurrencyToken`.*

*With `UseEntities<TContext>(e => e.UseDefaults())` it is wired into the context's options automatically
(`DbContextWiring.ConcurrencyTokens`) and applied at model finalization, so an explicit
`.IsConcurrencyToken(false)` in `OnModelCreating` still opts one entity type out. Call it on the options builder of
a context built outside that wiring.*

<!-- no-compile -->
```csharp
using Regira.Entities.EFcore.Extensions;

new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
    .UseSqlServer(connectionString)
    .AddConcurrencyTokenConvention()
    .Options);
```

A model that ends up with no archived filter returns archived rows everywhere, and startup validation raises
an error naming the entity. See [Soft delete](#soft-delete) for the ordering rules and the read-side opt-ins.

**AddUtcDateTimeConvention / SetUtcDateTimeConvention**: *Rounds all `DateTime` properties through the
database as UTC: normalized to UTC on save, materialized with `DateTimeKind.Utc` on read (→ `Z` suffix in
JSON). Follows the process-wide `DateTimeDefaults.UseUtc` policy (inert when disabled); a property with its
own value converter is left alone, which doubles as the per-property opt-out. Use one of the two forms:*

*(With `UseEntities(e => e.UseDefaults())` the convention is wired automatically — the forms below are for
standalone EF usage without the entities stack.)*

<!-- no-compile -->
```csharp
using Regira.DAL.EFcore.Extensions; // external namespace

// In AddDbContext
services.AddDbContext<MyDbContext>(db =>
{
    db.UseSqlServer(connectionString)
        .AddUtcDateTimeConvention();
});

// Or in the DbContext class
protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
{
    configurationBuilder.SetUtcDateTimeConvention();
}
```

**AddAutoTruncateInterceptors**: *Truncates string properties based on MaxLength attribute before saving to database,
on `SaveChanges()` and `SaveChangesAsync()` alike. Adds the `AutoTruncateDbContextInterceptor`*.

<!-- no-compile -->
```csharp
using Regira.DAL.EFcore.Services; // external namespace

services.AddDbContext<MyDbContext>(db =>
{
    db.UseSqlServer(connectionString)
        .AddAutoTruncateInterceptors();
});
```

### Referencing one of your own children

An owner with an optional foreign key to one of its own child rows — while the child's foreign key back is
required, and therefore cascades — makes the two tables reference each other. Prefer marking the child instead:
a flag or a rank column identifies the same row with no foreign key.

Where the reference has to stay, two things need handling:

- **The schema.** SQL Server rejects a migration with two cascade paths between the same two tables
  ("may cause cycles or multiple cascade paths"). Map the reference `DeleteBehavior.ClientSetNull` — `NO ACTION`
  in the database, EF nulls the reference on the tracked owner. SQLite does not enforce this.
- **The delete.** Both rows are deleted in one save, and EF Core cannot order them: it refuses with
  "a circular dependency was detected in the data to be saved". A primer cannot fix it — the delete order comes
  from the **original** foreign-key values — so the reference has to be dropped in an `UPDATE` of its own.

`SaveChangesBreakingDeleteCycles` / `SaveChangesBreakingDeleteCyclesAsync` (`Regira.Entities.EFcore.Extensions`)
do that. Call them from the context's own overrides — both of them, or synchronous callers stay broken:

<!-- no-compile -->
```csharp
public override int SaveChanges(bool acceptAllChangesOnSuccess)
    => this.SaveChangesBreakingDeleteCycles(base.SaveChanges, acceptAllChangesOnSuccess);

public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken token = default)
    => this.SaveChangesBreakingDeleteCyclesAsync(base.SaveChangesAsync, acceptAllChangesOnSuccess, token);
```

Pass `acceptAllChangesOnSuccess` to the extension and `base.SaveChanges` itself as the delegate. The extension
nulls the optional side with a direct `UPDATE`, tells the change tracker the database no longer holds the
reference, and then runs the save exactly once with your flag, all inside one transaction. Nothing is accepted
before that save returns: a save the database rejects leaves every change pending, and the retry (EF's own or
yours) drops the reference again. `SaveChanges(false)` + `AcceptAllChanges()` therefore behaves exactly as it
does without the extension, and the count returned is the save's own — the `UPDATE` is not counted.

A save without such a pair is a single round trip and opens no transaction. The change tracker is read only
when the model has two entity types referencing each other and the provider is relational; any other context
pays a cached lookup and nothing else, and the in-memory provider, which orders no deletes, saves the pair on
its own. Already inside a transaction of your own — or a `TransactionScope` — the extension joins it rather
than opening a second one, which is what lets the pattern work under `EnableRetryOnFailure()` inside EF's own
`CreateExecutionStrategy().Execute(...)` recipe. A bare `BeginTransaction()` under a retrying strategy is
refused by EF's own `SaveChanges`, extension or not.

## Routing

**UseCentralRoutePrefix**: *Puts one base path in front of every controller route, so the controllers' `[Route]`
attributes stay resource-relative and the base is set in a single place. It ships in `Regira.Web`, which
`Regira.Entities.Web` brings.*

```csharp
using Microsoft.AspNetCore.Mvc;
using Regira.Web.Routing; // external namespace

// every controller is served under /api/...; the prefix can come from configuration
builder.Services.AddControllers(options =>
    options.UseCentralRoutePrefix(new RouteAttribute("api")));
```

- How it combines with each route, an absolute template included:
  [Regira.Web → RoutePrefixConvention](../../Common.Web/README.md#routeprefixconvention).
- [Mapped endpoints](web-endpoints.md#mapped-endpoints) are not controllers, so `UseCentralRoutePrefix` leaves them at
  the root: give them the same base where they are mapped, `app.MapEntityEndpoints(o => o.Prefix = "api")`. A host
  path (an IIS virtual directory, a reverse-proxy path) covers both alike. `app.UsePathBase("/api")` does too, but
  every route keeps answering without the base as well.

## Helper Services


### Defaults

<!-- no-compile -->
```csharp
using Regira.Entities.DependencyInjection.Extensions;

services.UseEntities<ContosoContext>(e => e.UseDefaults());
```

Registers a set of commonly used features for typical applications, including:
- `AddDefaultInterceptors()` — **automatic DbContext wiring**: `UseEntities<TContext>()` contributes the
  primer/normalizer/auto-truncate/reactor interceptors, the UTC date convention, the archived query filter and the
  concurrency-token convention to the context's options, so `AddDbContext` only needs the provider and the
  `DbContext` itself stays free of framework calls. Matches by assignability (an abstract-base registration also
  wires derived provider-specific contexts), in any registration order. Fine-grained control via
  `WireDbContext(DbContextWiring …)`: `None` opts out; without `UseDefaults()` pick pieces à la carte
  (e.g. `DbContextWiring.PrimerInterceptors`). A `DbContext` constructed outside the service collection is
  not covered — configure such a context's options builder directly
- `AddDefaultPrimers()`
  - `ArchivablePrimer`
  - `HasCreatedDbPrimer`
  - `HasLastModifiedDbPrimer`
  - `HasConcurrencyTokenDbPrimer`
- `AddDefaultPreppers()`
  - `AutoServerOwnedPrepper`
- `AddDefaultGlobalQueryFilters()`
  - `FilterIdsQueryBuilder`: a lookup by id rests on it. Without it, a route by id fails with an
    `InvalidOperationException` naming the missing registration whenever more than the requested row is in scope,
    rather than act on another row; one exception: a `string` key matches ignoring case and trailing spaces, so when
    the only row in scope differs from the requested key in no more than that, it is taken for the requested row. With
    the filter, that match is the one a case-insensitive collation that ignores trailing spaces makes: a route by `ABC`
    answers the stored row `abc` under its stored `Id`. A match an accent-insensitive collation makes (`cafe` for a
    stored `café`) is not taken: the lookup fails
  - `FilterArchivablesQueryBuilder`
  - `FilterHasCreatedQueryBuilder`
  - `FilterHasLastModifiedQueryBuilder`
- `AddDefaultEntityNormalizer()`
  - `DefaultNormalizer`
  - `ObjectNormalizer`
  - `DefaultEntityNormalizer`
  - `QKeywordHelper`


### Read behavior

<!-- no-compile -->
```csharp
services.UseEntities<AppDbContext>(o =>
{
    o.RefetchAfterSave = RefetchAfterSave.WhenProcessorsRegistered; // re-read only for entities with a processor
})
.For<Product>(e => e.SetReadBehavior(RefetchAfterSave.Never)) // per entity — fully replaces the global options
.For<Order, OrderSearchObject, OrderSortBy, OrderIncludes>(e =>
    e.SetReadBehavior(RefetchAfterSave.Always, OrderIncludes.Lines)); // re-read with these includes only
```

- `Details(id)` always eager-loads every registered include (the OR of all `TIncludes` flags); gate each
  navigation behind its flag so `List`/`Search` stay lean while `Details` still loads the full graph.
- **`RefetchAfterSave`** — what the save endpoints (`POST`, `PUT`, `PATCH`, `POST save`) answer with:
  - `Always` (default): the row re-read via the service's `Details(id)`, as `GET /{id}` answers it, without what a `DetailsQuery` handler
    of the app's own adds
  - `WhenProcessorsRegistered`: the same when the entity has a processor, otherwise as `Never`
  - `Never`: the saved input, mapped to the DTO. Generated keys and computed columns are there; references,
    collections that were not sent, values a database trigger writes and values a processor fills in are not. An
    after-mapper still runs. A column the client did not send (`[ServerOwned]`, or any on a `PATCH`) shows its stored
    value, also one a processor masks in other answers
- **`SetReadBehavior(...)`** — the per-entity override; when registered it fully replaces the global
  options for that entity.
- **`SetReadBehavior(refetchAfterSave, includes)`** — on a registration with its own includes enum, the re-read
  loads the named includes, plus what `Includes(...)` loads without a flag. Processors run and receive those flags.
  - The row is read through the service's `List` with includes, so an override of `Details` does not run for it. Fill
    `[NotMapped]` data it adds in a processor, and hide a stored value as described below, or leave the includes out
  - `0` re-reads the row without flagged includes; combined with `Never` the call throws an `ArgumentException`
- A processor runs for answers only. The rows a write reads for itself (the original that preppers and validators get and
  `[ServerOwned]` restores from, the merge base of a `PATCH`, the row a delete rule judges) are as stored, so a
  `[NotMapped]` member a processor fills is empty there. The answer of a `DELETE` is processed, and that of a save unless
  `Never` applies.
- A processor must not change a stored column: a client that sends back what it read would save the changed value over the
  stored one. That includes a member inside a JSON column, as the whole object is written: put a display value beside that
  object, not in it.
- To hide a stored value, leave the column out of every DTO. To show a mask, give it a `[NotMapped]` getter of its own on
  the entity (`public string? IbanMask => Iban == null ? null : "****";`) and that member on the DTO: it is mapped wherever
  the entity is, nested in another entity's response too. An after-mapper that blanks the column runs for the root only,
  so a nested DTO would carry the real value. Keep the column off the input DTO and mark it `[ServerOwned]`: a `PUT` of
  what was read does not carry it and would clear it. Set it from an action of its own, through the `DbContext`. Global
  filters (tenant, owner) do not run on it: repeat their predicate in that action's query and answer 404 when no row
  matches, or a caller can overwrite another tenant's value
- The attachment routes do not use these settings.

### Startup validation

`UseEntities()` registers a hosted service that validates the entity registrations at host start
(Development environment by default). It fails fast — with actionable messages — on controller ↔ `For<>()`
generic-arity mismatches (the controller check activates automatically when `Regira.Entities.Web` is
referenced, or explicitly via `ValidateEntityControllers()`), warns when primers/normalizers/reactors are registered
without their SaveChanges interceptor (an informational note instead when the `RegisterPrimerContainer` +
`ApplyPrimers()` pattern is detected), warns when `?q=` would be silently ignored for an entity (one with no normalized
content and either no custom filter or custom filters that never read `Q`: it builds each custom filter's query at
startup without `Q`, with a word and with a number, on a search object with no other field set; `ConfigureValidation(v => v.AllowIgnoredSearch<UserAccount>())` silences it for an entity that means it) and when an
attachments owner's collection is not mapped to the link's `ObjectId`, when an entity validator applies to no
registered entity or an entity's write path cannot run the validators in its scope, and when `UseRepository()` has no
repository type for a `For<>()` shape, and fails on a `[ServerOwned]` declaration nothing can enforce. With
[mapped endpoints](web-endpoints.md#mapped-endpoints) it also warns about mapped attachment downloads without
`UseAttachmentUris()`, whose DTOs would carry a null `Uri`, about entities no id filter applies to, whose routes by id
fail, and about an `AttachmentControllerBase` subclass that
does not override `CanAccess`, whose routes refuse every request ([Attachments → The shared attachment routes](attachments.md#the-shared-attachment-routes-attachmentcontrollerbase)). It checks what fails silently; a failure that is loud at
the first request is left to it. A check that cannot complete is skipped with a warning naming it, and a context the
checks cannot resolve is reported once. A run that completes every check and finds nothing logs one Information line, *"Entity registration
validation found no issues"*, so a clean start reads apart from validation that is off.
Configure via `UseEntities(o => o.ConfigureValidation(v => { v.Enabled = true; /* Production opt-in */ }))`.


### Preppers

| Prepper | Description |
|---------|-------------|
| **RelatedCollectionPrepper** | *Prepares related collections for saving by adding, updating, or removing items as necessary.* |
| **AutoServerOwnedPrepper**   | *Restores every `[ServerOwned]` scalar from the stored row on update. Registered for all entities by `AddDefaultPreppers()`.* |
| **ServerOwnedPrepper**       | *The fluent form: restores one property on update and mints it on create. Registered by `e.ServerOwned(...)`.* |

<!-- no-compile -->
```csharp
// use shortcut when configuring Entity (creates RelatedCollectionPrepper in background)
.For<Order>(e => {
    e.Related(x => x.OrderItems);
});
```

#### Server-owned fields

A field left off `TInputDto` maps onto the entity as `null`/default on PUT **and** PATCH, and is written
back that way: a status-only PATCH resets a generated `Code` or a computed `Total`, returns 200 and logs
nothing. Declare such a field server-owned and the write path restores it from the stored row instead.

<!-- no-compile -->
```csharp
public class Order : IEntity<int>
{
    public int Id { get; set; }
    [ServerOwned] public string? Code { get; set; }     // protect only
    [ServerOwned] public decimal Total { get; set; }
    public string? Status { get; set; }
}

// mint on create as well - the attribute carries no lambda
.For<Order>(e => e
    .ServerOwned(x => x.Code, _ => $"ORD-{Guid.NewGuid():N}"[..16])
    .Related(x => x.Lines, r => r.ServerOwned(x => x.UnitPrice)));   // also works on owned children
```

- **Create** mints when a `mintOnCreate` is supplied and the property is unset; a value already there
  (seeding, import) is kept. The attribute alone never mints.
- **Update** restores the stored value, so the field is immutable through the entity service — a workflow
  action saving through `IEntityService` included. A field only such an action may change needs a prepper of
  its own that skips the restore for that trusted writer.
- It is a **prepper**, not a primer: a domain/workflow service saving through the raw `DbContext` keeps its
  write. That is what lets a second writer legitimately own the same field - and what keeps
  `ArchivablePrimer`'s delete-to-update from being reverted.
- Scalars and FKs only (a `byte[]` column counts as a scalar). A navigation, a collection, a property without
  both accessors, and `IArchivable.IsArchived` (a restore has to be able to clear it) cannot be server-owned:
  the fluent form throws at registration, the attribute is skipped and reported by startup validation.

### Validators

A validator refuses a write; [Entity Validators](services.md#entity-validators) explains the stage — where it runs,
which validators apply to an entity, and what a refusal leaves behind. The `Regira.Entities.Validation.FluentValidation`
package runs `AbstractValidator<T>` rules in that stage, under the same scope rule: an `AbstractValidator<Party>`
checks a `Person` saved through any service. Every validator in scope runs, so a `PersonValidator` that calls
`Include(new PartyValidator())` in an assembly that also holds `PartyValidator` reports each `Party` message twice —
the scope rule already runs it. An `AbstractValidator<T>` runs only when a write service saves a `T`: one for a
`Related()` child (`AbstractValidator<OrderLine>`) or for an input DTO is registered by the assembly scan and never
runs, and startup validation does not warn about it. Validate children from the parent, with
`RuleForEach(x => x.Lines).ChildRules(...)` or `.SetValidator(new OrderLineValidator())`.

<!-- no-compile -->
```csharp
using FluentValidation;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.Validation.FluentValidation;

services.UseEntities<AppDbContext>(o =>
{
    o.UseDefaults();
    o.UseFluentValidation(typeof(OrderValidator).Assembly);   // registers the assembly's validators, scoped
});

public class OrderValidator : AbstractValidator<Order>
{
    public OrderValidator(AppDbContext db)
    {
        // Code's shape (required, length) is the input DTO's DataAnnotations; the rule here needs the other rows
        RuleFor(x => x.Code)
            .MustAsync(async (order, code, ct) => !await db.Orders.AnyAsync(o => o.Code == code && o.Id != order.Id, ct))
            .WithMessage("Code is taken");
        // db skips row security; on net10.0 the archived filter still applies. With scoped reads, check through the filtered read service (services.md → Entity Validators)
        RuleFor(x => x.CustomerId)
            .MustAsync((id, ct) => db.Customers.AnyAsync(c => c.Id == id, ct))
            .WithMessage(x => $"Customer {x.CustomerId} does not exist");
        RuleFor(x => x.Status)
            .Must((_, status, ctx) => ctx.GetOriginal() is not { } stored || stored.Status <= status)
            .WithMessage("Status change not allowed");
        RuleSet(EntityRuleSets.Remove, () =>
            RuleFor(x => x.Status).NotEqual(OrderStatus.Shipped).WithMessage("A shipped order cannot be deleted"));
    }
}
```

`Add` and `Modify` run the rules outside any rule set plus `EntityRuleSets.Add` / `EntityRuleSets.Modify`; `Remove`
runs `EntityRuleSets.Remove` alone, against the row as stored. `ctx.GetOriginal()` and `ctx.GetOperation()` read the write from any rule, and
only `Severity.Error` failures refuse it.

A failure's message is the error's [message](#input-exceptions), so `WithMessage("ValueTooLarge")` pairs a rule with a
translation key. The values the message was formatted with — `{ComparisonValue}`, `{MaxLength}` — go out as its args,
all but the attempted `{PropertyValue}`.

### Primers

The primers run in registration order, on `SaveChanges()` and on an explicit `ApplyPrimers()` alike, each over every
pending entry it matches.

**ArchivablePrimer**:
*Sets IsArchived to true instead of deleting entities implementing `IArchivable`.
To be combined with the archived query filter and `FilterArchivablesQueryBuilder` — see
[Soft delete](#soft-delete).*

| Primer                      | Description |
|-----------------------------|-------------|
| **HasCreatedDbPrimer**      | *Sets Created timestamp (UTC) on new entities implementing `IHasCreated`. Client-supplied values are normalized to UTC.* |
| **HasLastModifiedDbPrimer** | *Sets LastModified timestamp (UTC) when updating entities implementing `IHasLastModified`.* |
| **HasConcurrencyTokenDbPrimer** | *Mints a new `ConcurrencyToken` on every update of an entity implementing `IHasConcurrencyToken` — a soft delete included — and on insert when it is empty.* |

#### UTC timestamps

By default all timestamps are handled as UTC: primers write `DateTime.UtcNow` and normalize client-supplied
values (local kinds are converted, unspecified kinds are assumed UTC). `UseEntities(e => e.UseDefaults())`
also wires the UTC date convention into the DbContext options, so `DateTime` values read from the database
materialize with `DateTimeKind.Utc` and JSON responses carry the ISO 8601 `Z` suffix. On the way in,
`ConfigureDefaultJsonOptions()` reads request-body `DateTime` properties the same way — a local offset
(`…T19:00:00+02:00`) is converted, an offset-less value is taken as UTC — so a prepper compares the incoming value
with the stored one on one clock. (Standalone EF usage
can apply the same convention via `AddUtcDateTimeConvention()` / `SetUtcDateTimeConvention()` — see
[DbContext](#dbcontext) above.)

UTC handling is one policy per process (`Regira.Utilities.DateTimeDefaults.UseUtc`, on by default):

<!-- no-compile -->
```csharp
services.UseEntities<AppDbContext>(e => e.UseDefaults()); // UTC (default)
services.UseEntities<AppDbContext>(e => e.UseDefaults().UseUtc(false)); // local time; values used as given
```

When disabled, timestamps use `DateTime.Now` and filters compare dates as given. The UTC convention's
converter follows the same policy — it passes values through unchanged when UTC is disabled, so a wired
convention cannot shift locally-written values.


### Query Builders

| Query Builder                              | Description |
|--------------------------------------------|-------------|
| **FilterIdsQueryBuilder**                  | *Filters entities based on a collection of IDs.* |
| **FilterArchivablesQueryBuilder**          | *Translates `ISearchObject.Archived` (or `DefaultArchivedFilter` when it is `null`). Only the opt-ins compose anything: hiding archived rows is done by the archived EF query filter — see Soft delete below.* |
| **FilterHasCreatedQueryBuilder**           | *Filters entities based on Created timestamp range (input normalized to UTC).* |
| **FilterHasLastModifiedQueryBuilder**      | *Filters entities based on LastModified timestamp range (input normalized to UTC).* |
| **FilterHasNormalizedContentQueryBuilder** | *Filters entities based on normalized content keywords (input: `ISearchObject.Q`).* |

#### Soft delete

Soft delete needs one thing from the application: the entity implements `IArchivable`.
`UseEntities<TContext>(e => e.UseDefaults())` supplies the rest — `ArchivablePrimer`,
`FilterArchivablesQueryBuilder`, and the archived EF query filter itself, wired into the context's options
(`DbContextWiring.ArchivedQueryFilter`). The query filter is what hides archived rows — on lists, on
`Details(id)`, and inside `Include(...)`. A model that ends up without it still flags rows on `DELETE` while
nothing hides them; startup validation reports that as an error naming the entity.

A soft delete writes `IsArchived` — and what the other primers stamp on the update, `LastModified` and a new
concurrency token — and nothing else of the row. The delete-by-key idiom `Remove(new Order { Id = id })` therefore
archives the row without overwriting its stored values with the stub's empty ones.

The rows that depend on it stay as they are, archivable or not, loaded or not: archived lines stay hidden with their
order through the query filter, but nothing deletes, archives or detaches them. EF cascades a delete to the loaded
dependents the moment the parent is removed. The service's `Remove` marks an `IArchivable` without that cascade.
After a raw `DbContext.Remove`, `ArchivablePrimer` undoes it before the save:
- a dependent EF deleted is kept, with its own pending edits;
- one EF detached is still inserted;
- a foreign key EF nulled keeps the parent's key.

The cascade leaves no trace, so on the raw path a dependent removed in the same save as its soft-deleted parent is
kept as well. Remove it in a save of its own. A `Restrict` relationship with loaded dependents still throws on a raw
`Remove`, before any primer runs.

A `DbContext` constructed outside the service collection — `new AppDbContext(options)` in tests, a design-time
factory, a seeding tool — is not covered by that wiring and needs `.AddArchivedQueryFilter()` on its own
options builder (see [DbContext](#dbcontext)).

Reads opt back in through `ISearchObject.Archived` (`ArchivedFilter?`, bound from `?archived=`):

| `Archived` | Rows returned |
|------------|---------------|
| `Excluded` | non-archived only (composes nothing — the query filter already excludes them) |
| `Included` | archived and non-archived alike |
| `Only`     | archived only |
| `null`     | falls back to `DefaultArchivedFilter` on `UseEntities()` (default `Excluded`) |

Any caller who may list an entity may ask for `Included` or `Only` unless the application registers an
`IArchivedReadPolicy`. It is asked whenever a list, search (count included) or details request names one of them, and
a refusal throws `EntityForbiddenException`, answered with 403, before anything is read. A request that names no filter
gets `DefaultArchivedFilter` without asking, and the application's own service calls are never asked.

```csharp
using Microsoft.AspNetCore.Http;               // IHttpContextAccessor
using Regira.Entities.Services.Abstractions;   // IArchivedReadPolicy, ArchivedReadPolicy
using Regira.Security.Authentication.Jwt.Extensions;   // FindRoles() — package Regira.Security.Authentication

services.AddHttpContextAccessor();
services.AddSingleton<IArchivedReadPolicy>(sp =>
{
    var http = sp.GetRequiredService<IHttpContextAccessor>();
    return new ArchivedReadPolicy((entityType, archived)
        => http.HttpContext?.User.FindRoles().Contains("Administrator", StringComparer.OrdinalIgnoreCase) == true);
});
```

The archived filter is a named query filter (`"Regira:Archived"`), and EF Core 10 rejects a model that mixes
anonymous and named filters — so an anonymous filter the application configured on the same `IArchivable`
entity is re-registered under `"Regira:Model"`. It keeps applying unchanged. The wired convention runs at
model finalization, after everything `OnModelCreating` configured, so ordering takes care of itself; the
explicit `SetArchivedQueryFilter()` must be called **after** any `HasQueryFilter(...)` of your own, and only
once — calling it first leaves the later anonymous filter beside the named one and the model fails to build.
On `net10.0` the two opt-ins suspend the archived filter by name and nothing else: a query filter the
application configured itself keeps applying, as does every `IGlobalFilteredQueryBuilder`.

On `net8.0` (EF Core 9) there are no named query filters, so **no archived query filter is installed** — by
either route. Honouring the opt-ins would take the untargeted `IgnoreQueryFilters()`, which also suspends every
query filter the application defined — and because the write path resolves its row archived-inclusive on every
update, row security expressed as a `HasQueryFilter` would become a cross-tenant read *and* write. Archived
rows are excluded by `FilterArchivablesQueryBuilder` at the root of the query instead: soft delete works and
nothing is ever suspended, but archived rows are not filtered out of an `Include(...)`d collection. Row
scoping written as an
`IGlobalFilteredQueryBuilder` is a plain `Where` in the query pipeline rather than an EF query filter, so it
keeps applying on both target frameworks.

### Query Extensions

<!-- no-compile -->
```csharp
public static class QueryExtensions
{
    public static IQueryable<TEntity> FilterId<TEntity, TKey>(this IQueryable<TEntity> query, TKey? id)
    public static IQueryable<TEntity> FilterIds<TEntity, TKey>(this IQueryable<TEntity> query, ICollection<TKey>? ids)
    public static IQueryable<TEntity> FilterExclude<TEntity, TKey>(this IQueryable<TEntity> query, ICollection<TKey>? ids)

    public static IQueryable<TEntity> FilterCode<TEntity>(this IQueryable<TEntity> query, string? code)

    public static IQueryable<TEntity> FilterTitle<TEntity>(this IQueryable<TEntity> query, ParsedKeywordCollection? keywords)
    public static IQueryable<TEntity> FilterNormalizedTitle<TEntity>(this IQueryable<TEntity> query, ParsedKeywordCollection? keywords)

    public static IQueryable<TEntity> FilterCreated<TEntity>(this IQueryable<TEntity> query, DateTime? minDate, DateTime? maxDate)
    public static IQueryable<TEntity> FilterLastModified<TEntity>(this IQueryable<TEntity> query, DateTime? minDate, DateTime? maxDate)
    public static IQueryable<TEntity> FilterTimestamps<TEntity>(this IQueryable<TEntity> query, DateTime? minCreated, DateTime? maxCreated, DateTime? minModified, DateTime? maxModified)

    public static IQueryable<TEntity> FilterQ<TEntity>(this IQueryable<TEntity> query, ParsedKeywordCollection? keywords)
    public static IQueryable<TEntity> FilterArchivable<TEntity>(this IQueryable<TEntity> query, ArchivedFilter archived)

    public static IQueryable<TEntity> FilterHasAttachment<TEntity>(this IQueryable<TEntity> query, bool? hasAttachment)

    public static IQueryable<TEntity> SortQuery<TEntity, TKey>(this IQueryable<TEntity> query)
}
```


### Pagination

<!-- no-compile -->
```csharp
using Regira.DAL.Paging; // external namespace

public static class QueryExtensions
{
    public static IQueryable<T> PageQuery<T>(this IQueryable<T> query, PagingInfo? info)
    public static IQueryable<T> PageQuery<T>(this IQueryable<T> query, int? pageSize, int page = 1)
}
```

**Default & maximum page size** — configure these so List/Search endpoints page automatically instead of returning the full set. Enforced by the list and search requests the endpoints send (their handlers apply the shared `ApplyPagingDefaults` clamp); direct `IEntityService` calls keep full control.

<!-- no-compile -->
```csharp
// Global (all entities)
services.UseEntities<AppDbContext>(options =>
{
    options.UseDefaults();
    // make sure to put this after UseDefaults()
    options.DefaultPageSize = 50;   // applied when the request omits pageSize (null = off)
    options.MaxPageSize = 200;      // clamp larger requested pageSize values (null = 1,000)
    // or
    options.SetPageSize(pageSize: 50, maxPageSize: 200);
})
// Per-entity override (fully replaces the global values for that entity)
.For<Product>(e => e.SetPageSize(defaultPageSize: 25, maxPageSize: 100))
.For<AuditLog>(e => e.SetPageSize()); // opt out — never force-paged
```

> See [Web Endpoints → Paging](web-endpoints.md#paging) for the full behaviour.

## Entity Extensions

<!-- no-compile -->
```csharp
public static class EntityExtensions
{
    public static bool IsNew<TKey>(this IEntity<TKey> item)
    public static void SetSortOrder(this IEnumerable<ISortable> items)
}
```

## Entity Interfaces

| Interface | Properties | Services | Info |
|-----------|-----------|-------------|-------------|
| `IEntity<TKey>` | Id (TKey) | `FilterIdsQueryBuilder` | Define type of Primary Key |
| `IEntityWithSerial` | Id (int) | *see `IEntity<int>`* | Auto-incrementing int ID |
| `IHasCode` | Code (string) | *`Normalizers`* | Entities with short code |
| `IHasTitle` | Title (string) | *`Normalizers`* | Name, title, short description to display |
| `IHasDescription` | Description (string) | *`Normalizers`* | Entities with description field |
| `IHasCreated` | Created (DateTime) | `HasCreatedDbPrimer` | Track creation time (UTC) |
| `IHasLastModified` | LastModified (DateTime?) | `HasLastModifiedDbPrimer` | Track modification time (UTC) |
| `IHasTimestamps` | Created, LastModified | see `IHasCreated` & `IHasLastModified` | Both timestamps |
| `IArchivable` | IsArchived (bool) | `ArchivablePrimer`, `FilterArchivablesQueryBuilder`, archived query filter | Soft delete capability |
| `IHasConcurrencyToken` | ConcurrencyToken (Guid) | `HasConcurrencyTokenDbPrimer`, `AddConcurrencyTokenConvention` | Optimistic concurrency — a stale write answers 409 |
| `ISortable` | SortOrder (int) | *`Preppers`* -> `EntityExtensions.SetSortOrder` | Sortable as (child) collection |
| `IHasObjectId` | ObjectId (TKey) | *`Attachments`* | FK to owning entity |

## Overview

1. [Index](../README.md) — Overview of Regira Entities
1. [Entity Models](models.md) — Creating and structuring entity models
1. [Services](services.md) — Implementing entity services, repositories and the write pipeline
1. [Mapping](mapping.md) — Mapping Entities to and from DTOs
1. [Web Endpoints](web-endpoints.md) — Exposing entity operations as HTTP endpoints
1. [Normalizing](normalizing.md) — Data normalization techniques
1. [Attachments](attachments.md) — Managing file attachments
1. **[Built-in Features](built-in-features.md)** — Ready to use components
1. [Checklist](checklist.md) — Step-by-step guide for common tasks
1. [Practical Examples](examples.md) — Complete implementation examples

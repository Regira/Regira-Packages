# Entity Services

The `IEntityService` is the core service interface for managing entities. It provides standard CRUD operations and can be customized or extended as needed.

Possible combinations:

<!-- no-compile -->
```csharp
IEntityService<TEntity> // int ID
IEntityService<TEntity, TKey>
IEntityService<TEntity, TKey, TSearchObject>
IEntityService<TEntity, TSearchObject, TSortBy, TIncludes>
IEntityService<TEntity, TKey, TSearchObject, TSortBy, TIncludes>
```

## Service Layer Architecture

- The default implementation is `EntityRepository`. It hands reads to `EntityReadService` and writes to
  `EntityWriteService`, both working on the EF Core `DbContext`
- Helper services plug into each stage: query builders and processors into the reads, preppers and validators into
  the writes. Primers and normalizers run inside the `DbContext`'s `SaveChanges`, reactors once it is committed
- Replace the default for one entity with `HasRepository` (derive from `EntityRepository`) or `UseEntityService`
  (wrap it) — see [Replacing the repository for one entity](#replacing-the-repository-for-one-entity)
- Replace the default `EntityRepository` for every entity at once with `UseRepository` — see [Replacing the repository app-wide](#replacing-the-repository-app-wide)

```mermaid
flowchart TB
    caller["Controller · mapped endpoint · job"] -- request --> sender["IEntitySender"]
    caller -. direct call .-> service
    sender --> handler["Request handler"]
    handler -- "input DTO → entity<br/>entity → DTO" --> mapper["IEntityMapper"]
    handler --> service["IEntityService"]
    mapper --> engine["Mapster or AutoMapper"]
    mapper --> after["AfterMappers<br/>After · AfterInput"]
    service -- default --> repo["EntityRepository"]
    repo --> read["EntityReadService"]
    repo --> write["EntityWriteService"]
    read --> qb["Query builders<br/>global filters · filters · sorting · includes"]
    read --> proc["Processors"]
    write --> prep["Preppers"]
    write --> val["Validators"]
    read --> db[("DbContext")]
    write --> db
    db --> icpt["SaveChanges interceptors<br/>primers · normalizers · reactors"]

    classDef helper fill:#fff4d6,stroke:#c9a227,color:#000
    classDef choice stroke-dasharray:5 5
    class after,qb,proc,prep,val,icpt helper
    class engine choice
```

The highlighted boxes are the helper services an application registers, and the dashed one is the mapping engine it
picks with `UseMapsterMapping()` or `UseAutoMapper()`, or its own maps with `UseManualMapping()` — each supplies the
`IEntityMapper`, which runs the AfterMappers once the entity is mapped. The others are the framework's defaults.
The endpoints send their requests through `IEntitySender` ([Entity Operations](web-endpoints.md#entity-operations)),
which adds what an endpoint answers — paging defaults, DTO mapping, the re-read after a save. Code that calls
`IEntityService` directly gets the same filters, preppers and validators without those.

### Read and save flow

A list or details read builds one query, runs it, and hands the rows to the processors:

```mermaid
flowchart LR
    so["Search object<br/>sort · includes · paging"] --> filters["Filters<br/>global + entity"]
    filters --> sort["Sorting"] --> page["Paging"] --> incl["Includes"] --> query[("Query")]
    query --> proc["Processors"] -. entity operations .-> map["Mapping<br/>+ AfterMappers"]
```

A save, as the `SaveCommand` of a `POST` or `PUT` runs it:

```mermaid
sequenceDiagram
    participant E as Endpoint or sender
    participant H as SaveCommand handler
    participant M as IEntityMapper
    participant S as IEntityService
    participant D as DbContext
    participant R as Reactors
    E->>H: SaveCommand(input DTO)
    H->>H: check the input DTO (DataAnnotations)
    H->>M: map input DTO to entity (+ AfterInput)
    opt update
        H->>S: does the row exist? (else 404)
    end
    H->>S: Save(entity)
    S->>S: preppers, then validators (400 on a refusal)
    S->>D: track the entity
    H->>S: SaveChanges()
    S->>D: SaveChanges()
    D->>D: primers, normalizers, write and commit
    D-)R: committed changes, in a DI scope of their own
    H->>S: Details(id) with includes and processors
    H->>M: map entity to DTO (+ AfterMappers)
    H-->>E: SaveResult
```

The controllers leave the input check to MVC, which has answered an invalid request body by then. A delete runs the
validators too, against the row as stored, and no prepper.

## Standard EntityRepository Methods

### Read Operations

<!-- no-compile -->
```csharp
// Get single entity details by ID
Task<TEntity?> Details(TKey id, CancellationToken token = default)

// List with custom SearchObject (enhanced filtering)
Task<IList<TEntity>> List(TSearchObject? so = null, PagingInfo? pagingInfo = null, CancellationToken token = default)
// List with sorting and includes (complex filtering)
Task<IList<TEntity>> List(IList<TSearchObject?> so, IList<TSortBy> sortBy, TIncludes? includes = null, PagingInfo? pagingInfo = null, CancellationToken token = default)

// Count with custom (nullable) SearchObject
Task<long> Count(TSearchObject? so, CancellationToken token = default)
// Count with multiple SearchObjects
Task<long> Count(IList<TSearchObject?> so, CancellationToken token = default)
```

> **Paging at the service layer:** `List` only pages when you pass a `PagingInfo` with a positive `PageSize`; otherwise it returns the full set. The configurable default/maximum page size (`DefaultPageSize` / `MaxPageSize`, or per-entity `e.SetPageSize(...)`) is applied by the list and search requests the endpoints send ([Entity Operations](web-endpoints.md#entity-operations)), not here — so direct service calls keep full control. See [Web Endpoints → Paging](web-endpoints.md#paging).

### Write Operations

- Write methods (`Add`, `Modify`, `Save`, `Remove`) **do NOT automatically persist changes**
- You **must call** `SaveChanges()` to commit all changes to the database
- After a **successful** `SaveChanges()` the EF change tracker is cleared — all entities saved in that call are now detached. To update one later, pass it through `Modify()` or `Save()` again before the next `SaveChanges()`. A **failed** `SaveChanges()` leaves every entry tracked (stock EF Core semantics), so you can fix or remove the offending entity and retry the same call
- A database **integrity-constraint violation** (unique index, foreign key, NOT NULL, check) surfaces as `EntityConstraintException` — catch that, not `DbUpdateException`, around direct `SaveChanges()` calls (seeding, jobs). Transient faults (deadlocks, timeouts) are not wrapped and still throw `DbUpdateException` subtypes. See [Built-in Features → Constraint Exceptions](built-in-features.md#constraint-exceptions)
- A write built on a **stale read** — a concurrency token the row no longer holds, or a row another writer removed — surfaces as `EntityConcurrencyException`; catch that, not `DbUpdateConcurrencyException`. See [Built-in Features → Concurrency Exceptions](built-in-features.md#concurrency-exceptions)
- An entity read with `Details(id)` can go straight back into `Modify()` with its navigations loaded. When a foreign key — on the entity or on a `Related()` child — was set to another key, `Modify()` drops the reference navigation still pointing at the stored principal and removes the row from that principal's loaded collections (it may still be in the graph through another path), so the new key is saved rather than overwritten by EF's attach fixup; the entity then carries that navigation as `null`. A `Related()` child stays with the parent whose collection lists it, whatever its own parent key says; move it through the collections. To clear a relation, set both the foreign key and the navigation to `null`: an empty key beside a loaded navigation is left to the navigation, which is what a request that sends only the nested object relies on
- A write saves its own entity and the navigations declared as written with it: a `Related()` collection, the attachments, a navigation marked `[WriteNested]` (`Regira.Entities.Attributes`), or one a custom prepper declares by implementing `INestedWriteDeclaration`. A declaration opens that one navigation: the objects it holds are written, and their own navigations are checked the same way, against a nested `Related()` for a `Related()` child and against nothing for `[WriteNested]`. An owned type is part of its owner, and its navigations are checked as the owner's are. Through any other navigation, `Add` and `Modify` refuse an untracked object without a key, a row of another type the write would insert, with an `EntityInputException` keyed to the navigation path (`Category`, `Lines[0]`, `Category.Supplier`, `Lines[2].Category`), before any prepper runs and whether or not `Modify` finds its row. A one-to-one detail that holds its owner's key, created with its owner, is such a row until its navigation is marked `[WriteNested]`. An object with a key names an existing row: a reference's key goes into the foreign key (a shadow foreign key is set once the entity is tracked) and the object is dropped, an item of a collection is left out, and the row itself is never changed. While the preppers and validators run, such a reference of the entity, or of an object it owns, holds an untracked object with only that key, so a rule reading `item.Category?.Id` sees the row the client named (no constructor of the type runs for it, so every other member, collections and members with an initialiser included, is `null` or its default: read the key only, and the row itself for the rest), and a prepper that sets the reference to another row, or to `null`, or edits the key of that object, decides what is written. The key is settled after the preppers and before the validators, so the validators judge the key that is written: after a prepper clears the reference, the foreign key the client sent; after it edits the object's key, that key. A key that no such object can hold (a shadow or read-only principal key) leaves the reference `null` while the preppers and validators run, its key in the foreign key; with a shadow foreign key the write throws `InvalidOperationException`, since no rule could see the row: give the key a setter or a backing field EF can find, or map the foreign key as a property. Below a declared navigation the reference is `null` already while the preppers run, its key in the foreign key. A reference whose foreign key is the entity's own primary key may name that row only: another key answers the same `EntityInputException`. A key part counts as missing only when the store generates it and it holds its default; on a generated numeric key a negative value is a client placeholder, so a row seeded with a negative id on a generated key cannot be named this way. The whole graph is checked before anything changes: a refused write leaves the input as it was. After an accepted `Add` or `Modify`, the input holds what is written: each undeclared reference is `null` beside its foreign key, and each undeclared collection holds only the items it wrote. An object the context already tracks was put there by the application and is written as it stands. A write service of the application's own lets a whole graph through by overriding `GuardNestedWrites` to return `null`

<!-- no-compile -->
```csharp
Task Save(TEntity item, CancellationToken token = default) // calls Add() or Modify() internally
Task Add(TEntity item, CancellationToken token = default)
Task<TEntity?> Modify(TEntity item, CancellationToken token = default)
Task Remove(TEntity item, CancellationToken token = default)
// Persist all changes to database
Task<int> SaveChanges(CancellationToken token = default)
```

## Repository helper services

### Query Builders

Query builders are used to filter, sort entities and include navigation properties.

#### Filter Query Builders

- Uses the configured `TSearchObject`
- Inline shortcut is available `.Filter((query, so) => ...)`
- If no SearchObject is configured, a basic `SearchObject<TKey>` is provided

```csharp
// interface
public interface IFilteredQueryBuilder<TEntity, TKey, in TSearchObject>
    where TSearchObject : ISearchObject<TKey>
{
    IQueryable<TEntity> Build(IQueryable<TEntity> query, TSearchObject? so);
}
// base class
public abstract class FilteredQueryBuilderBase<TEntity, TKey, TSearchObject> : IFilteredQueryBuilder<TEntity, TKey, TSearchObject>
    where TSearchObject : ISearchObject<TKey>
{
    public abstract IQueryable<TEntity> Build(IQueryable<TEntity> query, TSearchObject? so);
}
```
#### Global Filter Query Builders

- Global filters apply to all entities implementing an interface and are **registered globally**
- uses the configured `TSearchObject` for the Entity who's Filter is being executed
- if no SearchObject is configured, a basic `SearchObject<TKey>` is provided

<!-- no-compile -->
```csharp
// interface
public interface IGlobalFilteredQueryBuilder
{
    IQueryable<TEntity> Build<TEntity, TKey>(IQueryable<TEntity> query, ISearchObject<TKey>? so);
}
public interface IGlobalFilteredQueryBuilder<TEntity, TKey> : IGlobalFilteredQueryBuilder
{
    IQueryable<TEntity> Build(IQueryable<TEntity> query, ISearchObject<TKey>? so);
}
// base class
public abstract class GlobalFilteredQueryBuilderBase<TEntity> : GlobalFilteredQueryBuilderBase<TEntity, int>;
public abstract class GlobalFilteredQueryBuilderBase<TEntity, TKey> : FilteredQueryBuilderBase<TEntity, TKey, ISearchObject<TKey>>,
    IGlobalFilteredQueryBuilder<TEntity, TKey>
{
    IQueryable<TEntity> IGlobalFilteredQueryBuilder<TEntity, TKey>.Build(IQueryable<TEntity> query, ISearchObject<TKey>? so)
        => Build(query, so);
    IQueryable<T> IGlobalFilteredQueryBuilder.Build<T, TK>(IQueryable<T> query, ISearchObject<TK>? so)
        // a search object of a foreign key type coerces to null — the filter then applies its
        // key-agnostic default (e.g. hide archived rows); it must NOT step aside, or a
        // soft-delete/security default would be silently dropped
        => Build(query.Cast<TEntity>(), so as ISearchObject<TKey>).Cast<T>();
}
```

A search object of a foreign key type coerces to `null`, so a keyed filter falls back to its key-agnostic
default (e.g. a security filter's scoping predicate) rather than being dropped. The query builder runs **one
variant per filter family**, preferring the one whose key type matches the search object; when an entity uses
a non-int key, register the matching variants with `AddDefaultGlobalQueryFilters<TKey>()` so its typed fields
(Id/Ids) are honoured too. Key-agnostic defaults apply even when only the int variant is registered.

`RemoveGlobalQueryFilters()` removes every global filter registered before it, the ones `UseDefaults()` adds among
them, so an application can start over with its own; register those after it with `AddGlobalFilterQueryBuilder<>()`.
The archived filter goes too, so archived rows are listed until one is registered again. It extends
`IServiceCollection` — the `UseEntities<TContext>()` builder is one, so it chains there — not
`EntityServiceCollectionOptions`.

#### Sort Query Builder

- Uses the configured `TSortyBy`
- Inline shortcut is available
- If no SortBy enum is configured, a basic `EntitySortBy` is provided
- Implement interface, no base class provided

```csharp
// interface
public interface ISortedQueryBuilder<TEntity, TKey, TSortBy>
    where TEntity : IEntity<TKey>
    where TSortBy : struct, Enum
{
    IQueryable<TEntity> SortBy(IQueryable<TEntity> query, TSortBy? sortBy = null);
}
```

#### Include Query Builder

- Uses the configured `TIncludes`
- Inline shortcut is available
- If no Includes enum is configured, a basic `EntityIncludes` is provided
- Implement interface, no base class provided

```csharp
// interface
public interface IIncludableQueryBuilder<TEntity, TKey, TIncludes>
    where TEntity : IEntity<TKey>
    where TIncludes : struct, Enum
{
    IQueryable<TEntity> AddIncludes(IQueryable<TEntity> query, TIncludes? includes = null);
}
```

### Entity Processors

- Processors fill `[NotMapped]` members of entities after fetching from database; they never change a stored column (see
  [Read behavior](built-in-features.md#read-behavior))
- They run for answers, not on the rows a write reads for itself
- Inline shortcut is available
- Implement interface, no base class provided

*Fill `[NotMapped]` properties here.*

```csharp
// interface
public interface IEntityProcessor<TEntity, TIncludes>
    where TIncludes : struct, Enum
{
    Task Process(IList<TEntity> items, TIncludes? includes, CancellationToken token = default);
}
```

### Entity Preppers

- Prepare entities before saving
- Inline shortcut is available
- Can be registered globally (apply to an interface/base type) or per entity 
- The original item is passed to enable advanced operations 

*Prepare child collections here, or calculated fields.*

<!-- no-compile -->
```csharp
// interface
public interface IEntityPrepper<in TEntity> : IEntityPrepper
{
    Task Prepare(TEntity modified, TEntity? original, CancellationToken token = default);
}
// base class
public abstract class EntityPrepperBase<TEntity> : IEntityPrepper<TEntity>
{
    public abstract Task Prepare(TEntity modified, TEntity? original, CancellationToken token = default);
}
```

#### Server-owned fields

`[ServerOwned]` on a scalar (or `e.ServerOwned(x => x.Code, mint)` for the fluent form, which also mints on
create) restores that property from the stored row on update, so a PUT/PATCH that omits it cannot null it.
Enforced by `AutoServerOwnedPrepper`, registered by `UseDefaults()`. Being a prepper, it guards the
`IEntityService` write path only and leaves a workflow service's raw `DbContext` write alone. It has no
bypass, so a workflow action saving through `IEntityService` is restored too — guard such fields with your
own prepper and a scoped "trusted writer" flag instead. See
[Built-in features](./built-in-features.md#server-owned-fields).

#### Related child collections

`e.Related()` is the shortcut for synchronizing owned child collections. It registers a `RelatedCollectionPrepper` that diffs the incoming collection against the stored one before `SaveChanges()`, marking items as added, modified or removed.

> **One writer per save path.** A collection synchronized with `Related()` is *owned* by the parent. Adding a `.For<>()`/`IEntityService<T>` for the same child is **allowed** — the registrations don't conflict, since `Related()` registers only a save-time prepper for the parent — but it is safe only under one condition: **the parent's input DTO must leave the collection `null`.**
>
> - **`null` on the parent DTO → the sync is a no-op.** It short-circuits before diffing, so the child's own service is the sole writer. This is the supported way to give an owned child its own read/PATCH endpoints.
> - **Collection present → the parent wins.** Its next save re-diffs the collection and silently reverts rows written through the standalone service. Watch the difference between absent and empty: `null` touches nothing, `[]` **deletes every row** — including when the navigation was never eager-loaded, since the prepper loads the rows from the store to diff against.
>
> **Key-type caveat:** deletions only happen when *every* incoming item has a non-null `Id`. With `int`/`Guid` keys that always holds; with a `string` key, one new child carrying a null `Id` suppresses **all** deletions in that save.
>
> Startup validation warns on the pairing because it cannot inspect your DTO shape — see §Validation. If the parent genuinely must send the collection, pick one authority: drop the `.For<>()`, or drop the `Related()` and load the navigation with `Include()` in the query builder.

The signature is `Related(navigationExpression, prepareFunc, configure)`, where both `prepareFunc` and `configure` are optional:

- **`prepareFunc`** — a parent-level prepare callback, invoked with the parent entity.
- **`configure`** — a `RelatedEntityBuilder` callback for shaping the child collection. Use `builder.Related(...)` to synchronize a nested sub-collection (recursively, to any depth) and `builder.Prepare(...)` to run a per-item prepare on each child.

For an `int`-keyed child, every builder infers the type argument, whatever the parent's key, and takes `configure` in second position too, so `e.Related(x => x.Lines, r => r.ServerOwned(x => x.UnitPrice))` needs no parameter name. A child with another key type takes the two-type-argument form below, which always reads its second argument as `prepareFunc`, so it names `configure:`.

<!-- no-compile -->
```csharp
// Sync the collection, with an optional parent-level prepare:
e.Related<TRelated, TRelatedKey>(x => x.Collection, parentEntity => { /* ... */ });

// Nest sub-collections or add a per-item prepare via the RelatedEntityBuilder:
e.Related<TRelated, TRelatedKey>(x => x.Collection, configure: builder =>
{
    builder.Related(item => item.SubCollection);        // sync a nested sub-collection
    builder.Prepare(item => item.RecalculateTotals());  // per-item prepare on each TRelated
});

// Combine both — a parent-level prepare alongside the nested configuration:
e.Related<TRelated, TRelatedKey>(x => x.Collection,
    parentEntity => { /* parent-level prepare */ },
    builder =>
    {
        builder.Related(item => item.SubCollection);
        builder.Prepare(item => item.RecalculateTotals());
    });
```

### Entity Validators

A validator checks what the input alone cannot tell: the entity as the preppers left it (a total they computed), the
row as stored (`Original`, or `Item` on a delete) and other rows (a reference that must exist, a code that must be
unique). The shape of the input — required fields, lengths, formats, ranges — belongs on the input DTO: its
DataAnnotations are checked before the input is mapped, so an invalid request never reaches the preppers
([Entity Operations → Input validation](web-endpoints.md#entity-operations)). Code that calls `IEntityService` directly
skips that check; the validators run on every write path.

- Refuse a write: run inside `Add` / `Modify` / `Save` after **every** prepper (the global ones and the `Related()`
  sync included, whatever the registration order), and inside `Remove`, where no prepper runs
- Every validator in scope runs and adds its errors to one context; the write service then throws one
  `EntityInputException<TEntity>` of the entity it saves, before the entity itself is tracked (its incoming
  `Related()` rows already are), so the client gets every error in one 400, `DELETE` included
- Inline shortcut is available: `e.Validate(ctx => …)` or `e.Validate(async ctx => …)`, and
  `e.Validate(async (ctx, db, token) => …)` with the `DbContext` and the write's cancellation token for its queries. The
  write awaits an async delegate, so an error added after an `await` still refuses it
- A `Modify` whose stored row is not found runs no prepper and no validator, starts tracking nothing and answers `null`
  (not found), so the rest of a batch still saves. An item the caller itself loaded with tracking stays tracked:
  detach it, or its edits fail the `SaveChanges()` (a deleted row) or are saved after all (a row a global filter hides)
- An `Add` or `Modify` that a validator refuses, or that a prepper throws in, takes back what its preppers marked —
  the rows a `Related()` sync added, changed or deleted, and a row a prepper added or loaded with tracking, its edits
  with it — and leaves the item itself untracked, even when the caller tracked it. A prepper's plain edit to another
  row the scope already tracked stays, since EF notices it only at `SaveChanges()`. A batch (a seeder, an import) can
  catch the exception of one item and go on with the next in the same scope
- Scoped like preppers and global filters — to the entity, a base class or an interface (table below) — but matched
  against the item's **runtime** type: a validator on `Person` also runs when a `Person` is saved through the
  `Party` service, and the exception is still the service's own `EntityInputException<Party>`
- The place of registration never narrows the scope: a validator on an interface registered inside one `For<>()`
  checks every entity implementing it, so register such a validator once, with `options.AddValidator<T>()`; a class
  registered twice runs once
- A lookup through the `DbContext` skips row security: global filters (tenant, owner) scope the entity services'
  reads, not `db`, so `db.Customers.AnyAsync(…)` accepts another tenant's `CustomerId` and its 400 tells the client
  that id exists. Where reads are scoped, check the reference through the filtered read service — a class validator
  taking `IEntityReadService<Customer, int>` and refusing when `await customers.Details(id, token)` is `null` — or
  repeat the scope's predicate in the query. A validator never takes `IEntityService<>`: its write service imports
  every validator, so the container meets a circular dependency and no entity service in the app resolves
- Queries on `db` track nothing while the validators run, `Find` / `FindAsync` included, so a uniqueness check that
  returns the row being written — `db.Orders.FirstOrDefaultAsync(o => o.Code == ctx.Item.Code, token)` on a `PUT`
  that keeps its code — leaves the write free to track its own instance. Only an explicit `AsTracking()` opts back
  in, and the write then throws because another instance with the same key is tracked
- Children are validated through their parent: a validator checks the entity a write service saves, not the rows a
  `Related()` sync writes — check `Lines` from the `Order` validator, with keys like `Lines[0].Quantity`
- The context carries `Item`, `Original` (the stored row on `Modify`), `Operation` (`Add` / `Modify` / `Remove`;
  a soft delete of an `IArchivable` is a `Remove`) and the `Errors` added so far; `AddError(key, message)` takes the property path, `""` for the whole entity
- The message is yours to choose: a text the client shows, or a translation key it pairs with its own messages
  (`ValueTooLarge`) — the Regira front-end shows the translation when it has one and the message as is otherwise.
  `AddError(key, message, args)` adds the values a translation fills in — an anonymous object, `new { max = 20 }`, or
  a dictionary; they go out in the 400's [`errorDetails`](built-in-features.md#input-exceptions), scalar values only
- On `Remove`, `Item` is the row as stored — the caller's instance when none is found — so a delete by key,
  `Remove(new Order { Id = id })`, is judged by the row's state
- Validators read and never write — `ctx.Item` is the instance that gets saved, so a value a validator sets is still
  written; changing the entity is a prepper's job. A primer runs later, on `SaveChanges()`, so a value a primer
  stamps is not there yet
- A custom write service passes `IEnumerable<IEntityValidator>` to the `EntityWriteService` constructor (the
  constructor without it runs no validators); a service over another store calls
  `validators.ValidateItem(item, original, operation)` itself — for a delete, with the stored row — and
  `validators.AnyApplyTo(item.GetType())` tells whether any of them can refuse the write. Startup validation warns
  about a write path that cannot run them
- An override of `Remove` that skips `base.Remove` skips the validators; mark extra rows for a delete in an override
  of `RemoveItem`, which runs once the validators passed
- A validator scoped wider than what it checks — to `IEntity`, say — implements `ISelectiveEntityValidator` and its
  `Covers(entityType)`, so it runs only for the types it covers and startup validation counts it only for those
- Unit-test a validator with an `EntityValidatorContext<TEntity>(operation, item, original)`: run `Validate` on it
  and read its `Errors`
- `AbstractValidator` rules run in this stage through the [FluentValidation adapter](built-in-features.md#validators)

| Scope | Runs for |
|-------|----------|
| `EntityValidatorBase<Order>` | `Order` only |
| `EntityValidatorBase<Party>` | `Person` and `Organization`, whichever service saves them |
| `EntityValidatorBase<IArchivable>` | every entity implementing `IArchivable` |

<!-- no-compile -->
```csharp
// interface
public interface IEntityValidator<in TScope> : IEntityValidator
{
    Task Validate(IEntityValidatorContext<TScope> context, CancellationToken token = default);
}
// base class
public abstract class EntityValidatorBase<TScope> : IEntityValidator<TScope>
    where TScope : class
{
    public virtual bool CanValidate(TScope item) => true;
    public abstract Task Validate(IEntityValidatorContext<TScope> context, CancellationToken token = default);
}
```

<!-- no-compile -->
```csharp
.For<Order>(e =>
{
    // the row as stored: on a delete, Item is the stored row
    e.Validate(ctx =>
    {
        if (ctx.Operation == EntityWriteOperation.Remove && ctx.Item.Status == OrderStatus.Shipped)
            ctx.AddError(nameof(Order.Status), "A shipped order cannot be deleted.");
    });
    // other rows
    e.Validate(async (ctx, db, token) =>
    {
        // db skips row security; on net10.0 the archived filter still applies. With scoped reads (tenants, owners), check through the filtered read service (above)
        if (ctx.Operation != EntityWriteOperation.Remove && !await db.Customers.AnyAsync(c => c.Id == ctx.Item.CustomerId, token))
            ctx.AddError(nameof(Order.CustomerId), $"Customer {ctx.Item.CustomerId} does not exist.");
    });
    // a value a prepper computed
    e.AddValidator<CreditLimitValidator>();
})

// a class validator takes its services from DI
public class CreditLimitValidator(AppDbContext db) : EntityValidatorBase<Order>
{
    public override async Task Validate(IEntityValidatorContext<Order> ctx, CancellationToken token = default)
    {
        if (ctx.Operation == EntityWriteOperation.Remove)
            return;
        var limit = await db.Customers
            .Where(c => c.Id == ctx.Item.CustomerId)
            .Select(c => c.CreditLimit)
            .FirstOrDefaultAsync(token);
        // Total is summed from the lines by a prepper, so it is known at this stage and not before
        if (ctx.Item.Total > limit)
            ctx.AddError(nameof(Order.Total), "ValueTooLarge", new { max = limit });
    }
}
```

<!-- no-compile -->
```csharp
using Regira.Entities.DependencyInjection.Validators;   // AddValidator on the options and on IServiceCollection

// global: one validator for every entity implementing the interface
services.UseEntities<AppDbContext>(o =>
{
    o.AddValidator<ArchivedIsReadOnlyValidator>();
    // or a delegate: o.AddValidator<IArchivable>(ctx => …) or async ctx => …,
    // and async (ctx, db, token) => … with AddValidator<AppDbContext, IArchivable>
});
// the same overloads extend IServiceCollection, for a registration outside UseEntities()
services.AddValidator<ArchivedIsReadOnlyValidator>();

// the row as stored decides: an archived row takes no edits until it is restored
public class ArchivedIsReadOnlyValidator : EntityValidatorBase<IArchivable>
{
    public override Task Validate(IEntityValidatorContext<IArchivable> ctx, CancellationToken token = default)
    {
        // a restore sets IsArchived back to false, and passes
        if (ctx.Operation == EntityWriteOperation.Modify && ctx.Original?.IsArchived == true && ctx.Item.IsArchived)
            ctx.AddError("", "An archived record is read-only. Restore it first.");
        return Task.CompletedTask;
    }
}
```

### Entity Primers

- Run by an EF Core `SaveChangesInterceptor` when the DbContext saves
- Run on both `SaveChanges()` and `SaveChangesAsync()`. On the synchronous call a primer that awaits is waited on
  without the caller's synchronization context — its own awaits do not deadlock the caller, but it holds the calling thread for its I/O, so
  prefer `SaveChangesAsync()` when primers do I/O
- The interceptor is wired into the DbContext options automatically by `UseEntities(e => e.UseDefaults())`;
  without `UseDefaults()`, select it with `e.WireDbContext(DbContextWiring.PrimerInterceptors)`
- Can be registered **globally** (apply to an interface or base type) or **per entity**
- Timestamp primers (`HasCreatedDbPrimer`, `HasLastModifiedDbPrimer`) write UTC values by default; the
  auto-wired UTC date convention (`UseDefaults()`) makes dates read from the database materialize as
  `DateTimeKind.Utc` and serialize to JSON with the `Z` suffix; `ConfigureDefaultJsonOptions()` reads
  request-body `DateTime` properties as UTC too, so a prepper sees both sides on one clock (standalone EF: `.AddUtcDateTimeConvention()` /
  `SetUtcDateTimeConvention()` — `Regira.DAL.EFcore.Extensions`). Disable UTC handling with
  `UseEntities(e => e.UseUtc(false))` → local time, values used as given; the convention's converter follows
  the same policy (one process-wide decision: `Regira.Utilities.DateTimeDefaults.UseUtc`, on by default)

<!-- no-compile -->
```csharp
// interface
public interface IEntityPrimer<in T>
{
    Task PrepareAsync(T entity, EntityEntry entry, CancellationToken token = default);
    bool CanPrepare(T entity);
}
// base class
public abstract class EntityPrimerBase<T> : IEntityPrimer<T>
{
    public virtual async Task PrepareManyAsync(IList<EntityEntry> entries, CancellationToken token = default)

    public abstract Task PrepareAsync(T entity, EntityEntry entry, CancellationToken token = default);
    public virtual bool CanPrepare(T? entity) => entity != null;
}
```

### Entity Reactors

- Run once the changes of a save are **committed** — the place for side effects that must not happen for a write
  that fails or rolls back: sending mail, calling another system, enqueueing a background job, starting a
  follow-up workflow when a status changes. What must be part of the save itself stays a primer
- Committed means: at once for a save that commits on its own, at `Commit()` for the saves inside an explicit
  `BeginTransaction()` — also for contexts sharing that transaction through `UseTransaction`, whichever of them
  commits it — and when an ambient `TransactionScope` completes. A failed save, a rollback, or a transaction
  disposed without committing reacts to nothing
- One commit is one batch: the saves of a transaction are reacted to together at its commit, in the order they
  were saved. A row saved twice in a transaction is listed twice
- One save is one transaction. Every write the library makes — a generated endpoint, `IEntityService.SaveChanges()`,
  the related rows a prepper changes, an attachment upload — flushes in a single `SaveChanges`, which EF wraps in a
  transaction of its own. A unit of work that spans several saves or several services is the application's:
  `BeginTransaction()` inside `CreateExecutionStrategy().Execute(...)`, or a `TransactionScope` with
  `TransactionScopeAsyncFlowOption.Enabled`. The library joins either, and its reactors wait for that commit
- A rollback to a savepoint does not say which saves it undid, so the reactions of every save made before it in that
  transaction still run when it commits: a reactor that must not act on a change that never happened reads the
  stored row first, as `AttachmentFileReactor` does
- Not seen: a transaction committed outside EF, on the `DbTransaction` itself — its reactions never run. A
  transaction begun outside EF and handed to `UseTransaction` is known to have ended only when it commits or rolls
  back through EF: on Npgsql, which reuses the transaction object of a pooled connection, one disposed without either
  leaves its reactions to the next such transaction on that connection
- Receive an `IEntityChange<TEntity>`: `Kind` (`Added`/`Modified`/`Deleted` — a soft delete is `Modified`),
  `Entity` (the committed row, generated keys filled in), `Original` (the row as stored before the save) and
  `ChangedProperties`, with the `HasChanged(x => x.Status)` and `ChangedTo(x => x.Status, value)` helpers. Values
  are detached snapshots without navigations, each with its own copy of every complex and primitive collection.
  Their members are written as EF materializes a row: through the backing field under the default access mode, so a
  setter's logic does not run, and an indexer property through its indexer
- The stored values are read during the save: the stored rows of its updates and deletes, whatever the entries
  hold, one query per entity type (a row at a time for a composite, converted or owned key, an optional complex
  property or a complex collection; the stored complex collections take one more query per type) — only for entity types a
  reactor is registered for. `ExecuteUpdate` /
  `ExecuteDelete` bypass the change tracker, so no reactor sees them
- Run in process, inside the call that commits, which returns once they have run: `SaveChanges()` for a save that
  commits on its own; `Commit()` / `CommitAsync()` for the saves inside `BeginTransaction()`, whose own
  `SaveChanges()` returns before anything reacts; the `Dispose()` that ends a completed `TransactionScope`, which
  runs them synchronously
- Run one after the other in registration order, each over the changes it covers, in a DI scope of their own with
  a fresh `DbContext` that the reactions of one commit share — a reactor that writes saves its own unit of work, and
  that save runs the reactors of what it wrote (up to 8 levels deep). Hand slow work to a job system
- React row by row, or to the changes of a commit together: a **batch reactor** (`e.ReactMany(...)`, or a class on
  `EntityBatchReactorBase<T>`) gets the changes its `CanReact` selects in one call. Use it wherever many rows can
  change at once — an import, a bulk update — so the reaction is one message, one enqueued job, one query or one
  save, where a reactor per row makes one for each, inside the call that commits
- A reactor that writes makes a second commit: not atomic with the first, and a failure is only logged. Keep it for
  data that may lag behind the row, guard its `CanReact` so its own save does not trigger it again, and save once
  for the batch: the reaction's `DbContext` keeps what it saved, so a save per row slows down with every row
- A reactor that throws is logged and skipped — for that row, or for its batch: the save still succeeds and the
  other reactors still run. A scoped service that fails when the reaction's scope is disposed is logged the same way
- A reaction happens at most once: a crash between the commit and the reaction loses it, the enqueue to a job
  system included, and nothing retries a reactor that threw. Work that must happen writes a row of its own in the
  same save (an outbox), and a hosted service delivers each row at least once, the row's id serving the receiver as
  its deduplication key
- Wired into the DbContext options by `UseEntities(e => e.UseDefaults())`; without `UseDefaults()`, add
  `DbContextWiring.Reactors` to `e.WireDbContext(...)`
- Can be registered **globally** (`options.AddReactor<T>()` — a reactor on an interface or base type reaches every entity it covers) or **per entity** (`e.AddReactor<T>()` — that entity only, whatever type the reactor is written against)

<!-- no-compile -->
```csharp
services.UseEntities<MyDbContext>(e => e.UseDefaults())
    .For<Order>(e =>
    {
        // inline: the second argument is the reaction's own scoped service provider
        e.React(x => x.Status, OrderStatus.Shipped, (change, services, token) =>
            services.GetRequiredService<IOrderMailer>().SendShipped(change.Entity.Id, token));
        // class-based
        e.AddReactor<OrderInvoicingReactor>();
        // batch: the changes of one commit in one call
        e.AddReactor<OrderShippedPublisher>();
    });

public class OrderInvoicingReactor(IOrderInvoicer invoicer) : EntityReactorBase<Order>
{
    public override bool CanReact(IEntityChange<Order> change) => change.ChangedTo(x => x.Status, OrderStatus.Delivered);
    public override Task React(IEntityChange<Order> change, CancellationToken token = default)
        => invoicer.CreateFor(change.Entity.Id, token);   // IOrderInvoicer: the app's own service
}

public class OrderShippedPublisher(IOrderBus bus) : EntityBatchReactorBase<Order>
{
    public override bool CanReact(IEntityChange<Order> change) => change.ChangedTo(x => x.Status, OrderStatus.Shipped);
    public override Task ReactMany(IReadOnlyList<IEntityChange<Order>> changes, CancellationToken token = default)
        => bus.PublishShipped(changes.Select(change => change.Entity.Id).Distinct().ToArray(), token);   // IOrderBus: the app's own service
}
```

## Dependency Injection

### Configuration Example

Every helper service registers per entity, on the `For<>()` builder; most also register globally, on the
`UseEntities()` options, where one written against an interface or base type reaches every entity it covers:

| Helper | Global (`options.…`) | Per entity (`e.…`) |
|--------|----------------------|--------------------|
| Filter query builder | `AddGlobalFilterQueryBuilder<T>()` | `Filter(...)`, `AddFilter<T>()` |
| Sort / include query builder | — | `SortBy(...)`, `Includes(...)`, `AddSortBy<T>()`, `AddIncludes<T>()` |
| Processor | — | `Process(...)`, `AddProcessor<T>()` |
| Prepper | `AddPrepper<T>()`, `AddPrepper<TScope>(item => …)` | `Prepare(...)`, `AddPrepper<T>()`, `Related(...)`, `ServerOwned(...)` |
| Validator | `AddValidator<T>()`, `AddValidator<TScope>(ctx => …)` | `Validate(...)`, `AddValidator<T>()` |
| Primer | `AddPrimer<T>()` | `AddPrimer<T>()` |
| Normalizer | `AddNormalizer<T>()` | `AddNormalizer<T>()` |
| Reactor | `AddReactor<T>()` | `React(...)`, `ReactMany(...)`, `AddReactor<T>()` |
| AfterMapper | `AddAfterMapper<T>()`, `AfterMap<TSource, TTarget>(...)` | `UseMapping<TDto, TInputDto>().After(...)`, `.AfterInput(...)` |

This example uses each of them:

<!-- no-compile -->
```csharp
// Configure DbContext — only the provider; UseEntities(e => e.UseDefaults()) wires the interceptors
services.AddDbContext<MyDbContext>(db =>
{
    db.UseSqlServer(connectionString);
});

// Configure Entity Services with all helper services
services
    .UseEntities<MyDbContext>(options =>
    {
        // the interceptors, and the built-in filters, preppers, primers and normalizers
        options.UseDefaults();
        options.UseMapsterMapping();

        // Global helper services (apply to every entity implementing an interface or base type)
        options.AddGlobalFilterQueryBuilder<TenantQueryFilter>();   // row scoping for every ITenantOwned entity
        // using Prepper shortcut (inline implementation)
        options.AddPrepper<IHasAggregateKey>(x => x.AggregateKey ??= Guid.NewGuid());
        options.AddValidator<ArchivedIsReadOnlyValidator>();        // see Entity Validators
        options.AddPrimer<HasCreatedByPrimer>();                    // stamps the user on every IHasCreatedBy
        options.AddReactor<AuditTrailReactor>();                    // an EntityReactorBase<IEntity>: every committed change
    })
    
    // Category
    .For<Category, Guid>(e =>
    {
        // Query Filter
        e.AddFilter<CategoryQueryFilter>();
        
        // Sorting — a simple entity takes one fixed order; the request's ?sortBy= is honored only on complex entities
        e.SortBy(query => query.OrderBy(x => x.Name));

        // Processor
        e.AddProcessor<CategoryProcessor>();
    })
    
    // Product
    .For<Product, ProductSearchObject, ProductSortBy, ProductIncludes>(e =>
    {
        // Query Filter (inline)
        e.Filter((query, so) =>
        {
            // filtering on Id is implemented by global filter
            if (so?.MinPrice != null)
                query = query.Where(x => x.Price >= so.MinPrice);
            if (so?.MaxPrice != null)
                query = query.Where(x => x.Price <= so.MaxPrice);
            return query;
        });
        
        // Sorting
        e.SortBy((query, sortBy) =>
        {
            return sortBy switch
            {
                ProductSortBy.Name => query.OrderBy(x => x.Name),
                ProductSortBy.NameDesc => query.OrderByDescending(x => x.Name),
                ProductSortBy.Price => query.OrderBy(x => x.Price),
                ProductSortBy.PriceDesc => query.OrderByDescending(x => x.Price),
                _ => query.OrderBy(x => x.Id)
            };
        });
        
        // Include — one registration per entity (a second call replaces the first).
        // Order inside an include when the relation carries sorted rows. Archived rows need no
        // predicate here on net10.0: the archived filter is an EF query filter, so it also
        // applies inside Include(...) — see Built-in features > Soft delete for the net8.0 gap.
        e.Includes((query, includes) =>
        {
            if (includes?.HasFlag(ProductIncludes.Category) == true)
                query = query.Include(x => x.Category);
            if (includes?.HasFlag(ProductIncludes.Reviews) == true)
                query = query.Include(x => x.Reviews!.OrderBy(r => r.SortOrder));
            return query;
        });
        
        // Processor
        e.Process((items, includes) =>
        {
            foreach (var item in items)
            {
                // Calculate display properties
                item.DisplayPrice = $"${item.Price:F2}";
            }
            return Task.CompletedTask;
        });
        
        // Prepper
        e.Prepare(item =>
        {
            // Ensure SKU is set
            item.Sku ??= GenerateSku(item);
        });
        
        // Primer
        e.AddPrimer<ProductPrimer>();
        
        // Related entities — simple: just sync the collection
        e.Related(x => x.Reviews);
    })
    
    // Order
    .For<Order, int, OrderSearchObject, OrderSortBy, OrderIncludes>(e =>
    {
        e.AddFilter<OrderQueryFilter>();
        
        // OrderOrThenBy / OrderOrThenByDescending (Regira.Entities.EFcore.Extensions) start the
        // ordering or continue it with ThenBy — the lambda is called once per requested sort value
        e.SortBy((query, sortBy) => sortBy switch
        {
            OrderSortBy.OrderNumber => query.OrderOrThenBy(x => x.OrderNumber),
            OrderSortBy.OrderDate => query.OrderOrThenBy(x => x.OrderDate),
            OrderSortBy.TotalAmount => query.OrderOrThenBy(x => x.TotalAmount),
            _ => query.OrderOrThenByDescending(x => x.OrderDate)
        });
        
        e.AddIncludes<OrderIncludableQueryBuilder>();
        
        e.AddProcessor<OrderProcessor>();
        
        // Complex prepper with DbContext
        e.Prepare(async (item, dbContext) =>
        {
            // Recalculate order totals
            item.TotalAmount = item.OrderItems?.Sum(x => x.Quantity * x.UnitPrice) ?? 0;
            await Task.CompletedTask;
        });

        // Server-owned field — restored from the stored row on update, minted on create
        e.ServerOwned(x => x.OrderNumber, _ => $"ORD-{Guid.NewGuid():N}"[..16]);
        
        // Simple related with parent-level prepare
        e.Related(x => x.OrderItems, item => item.OrderItems?.SetSortOrder());
        // Configure overload — nest sub-collections or add per-item prepare
        // e.Related(x => x.OrderItems, builder =>
        // {
        //     builder.Related(oi => oi.Options);
        //     builder.Prepare(oi => oi.RecalculateTotals());
        // });

        // Validators — run after every prepper, so they see the recalculated total
        e.Validate(ctx =>
        {
            if (ctx.Operation == EntityWriteOperation.Remove && ctx.Item.Status == OrderStatus.Shipped)
                ctx.AddError(nameof(Order.Status), "A shipped order cannot be deleted.");
        });
        e.AddValidator<CreditLimitValidator>();

        // Normalizer — runs inside SaveChanges, after the primers
        e.AddNormalizer<OrderNormalizer>();

        // Reactors — run once the save is committed
        e.React(x => x.Status, OrderStatus.Shipped, (change, services, token) =>
            services.GetRequiredService<IOrderMailer>().SendShipped(change.Entity.Id, token));
        e.AddReactor<OrderInvoicingReactor>();

        // Mapping + AfterMapper — UseMapping returns the mapping builder, so it goes last
        e.UseMapping<OrderDto, OrderInputDto>()
            .After((order, dto) => dto.LineCount = order.OrderItems?.Count ?? 0);
    });
```

**Registration Order Matters**

1. **Global services** execute first (registered on `EntityServiceCollectionOptions`)
2. **Entity-specific services** execute next (registered on entity builder)

### Replacing the repository for one entity

A rule that belongs to one stage — a filter, a prepper, a validator — is a helper service. The service itself is
replaced for what has no stage: methods of its own, a concern around every call, another data source.

| Registration | The class | Registered as |
|--------------|-----------|---------------|
| `e.HasRepository<T>()` | derives from `EntityRepository` — overrides members, adds methods | the entity's `IEntityRepository<…>` and `IEntityService<…>` |
| `e.UseEntityService<T>()` | derives from `EntityWrappingServiceBase` and wraps the repository, or implements `IEntityService<…>` over another store | the entity's `IEntityService<…>` |

```mermaid
flowchart LR
    caller["Endpoints · jobs"] --> svc["IEntityService"]
    svc -- UseEntityService --> wrapper["ProductService<br/>wraps"]
    svc -. no wrapper .-> repo["IEntityRepository"]
    wrapper --> repo
    repo -- HasRepository --> custom["ProductRepository<br/>derives from EntityRepository"]
    repo -. default .-> def["EntityRepository"]
    custom --> rw["Read and write services"]
    def --> rw
```

```csharp
using Microsoft.Extensions.Logging;
using Regira.Entities.EFcore.Services;

public class Product : IEntityWithSerial
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public bool IsFeatured { get; set; }
}
public record ProductSearchObject : SearchObject
{
    public bool? IsFeatured { get; set; }
}

// HasRepository: a method of its own beside the standard ones
public interface IProductRepository : IEntityRepository<Product, int, ProductSearchObject>
{
    Task<IList<Product>> ListFeatured(CancellationToken token = default);
}
public class ProductRepository(
    IEntityReadService<Product, int, ProductSearchObject> readService,
    IEntityWriteService<Product, int> writeService)
    : EntityRepository<Product, int, ProductSearchObject>(readService, writeService), IProductRepository
{
    // through the read pipeline, so the global filters (row security) and the entity's filters apply
    public Task<IList<Product>> ListFeatured(CancellationToken token = default)
        => List(new ProductSearchObject { IsFeatured = true }, null, token);
}

// UseEntityService: behaviour around a call, the repository left as it is
public class ProductService(IEntityRepository<Product, int, ProductSearchObject> repository, ILogger<ProductService> logger)
    : EntityWrappingServiceBase<Product, int, ProductSearchObject>(repository)
{
    public override async Task Remove(Product item, CancellationToken token = default)
    {
        logger.LogInformation("Removing product {Id}", item.Id);
        await base.Remove(item, token);
    }
}
```

<!-- no-compile -->
```csharp
services.UseEntities<ShopDbContext>(o => o.UseDefaults())
    .For<Product, int, ProductSearchObject>(e =>
    {
        e.Filter((query, so) => so?.IsFeatured is { } featured ? query.Where(x => x.IsFeatured == featured) : query);
        e.HasRepository<ProductRepository>();
        e.AddTransient<IProductRepository, ProductRepository>();   // inject it by its own interface
        e.UseEntityService<ProductService>();                      // after HasRepository: the last IEntityService registration wins
    });
```

- The wrapper takes the **repository**, `IEntityRepository<…>`, never `IEntityService<…>`: that resolves to the
  wrapper itself, and the container meets a circular dependency
- Both registrations add an `IEntityService<…>`, and the last one wins — so `HasRepository` goes before
  `UseEntityService`, or the repository replaces the wrapper
- `Save` routes to the wrapper's own `Add` or `Modify`, so logic around a create or an update goes there; the
  members a wrapper can override are listed under [Built-in Features → Wrapping service](built-in-features.md#wrapping-service)
- An override of `Details(id)` on an `IArchivable` entity overrides `Details(id, archived)` too: a read with
  `?archived=` and the re-read after a save go through the second. With named includes the re-read goes through `List`
  instead (see [Read behavior](built-in-features.md#read-behavior))
- Implemented over another store — reference data in memory, a remote API — the class is an `IEntityService<…>` of its
  own, registered with `UseEntityService`; it runs no preppers or validators unless it calls them (see
  [Entity Validators](#entity-validators))

### Replacing the repository app-wide

`options.UseRepository(...)` swaps the default `EntityRepository` for your own generic repository in every
`For<>()` that does not name one itself (`e.HasRepository<T>()` and `e.UseEntityService<T>()` still win;
`e.AddDefaultService()` registers your repository as well).
Pass the classes unbound; each is matched to a `For<>()` by its number of type parameters, the same as the
`EntityRepository` it derives from — `AppRepository<TEntity>` serves `For<TEntity>()`, `AppRepository<TEntity, TKey>`
serves `For<TEntity, TKey>()`, and so on up to the five-parameter complex shape.

```csharp
using Regira.Entities.EFcore.Services;

public class AppRepository<TEntity, TKey>(
    IEntityReadService<TEntity, TKey, SearchObject<TKey>> readService,
    IEntityWriteService<TEntity, TKey> writeService)
    : EntityRepository<TEntity, TKey>(readService, writeService)
    where TEntity : class, IEntity<TKey>
{
    public override Task Save(TEntity item, CancellationToken token = default)
    {
        // behaviour shared by every entity
        return base.Save(item, token);
    }
}

// For<TEntity>() with an int key
public class AppRepository<TEntity>(
    IEntityReadService<TEntity, int, SearchObject<int>> readService,
    IEntityWriteService<TEntity, int> writeService)
    : AppRepository<TEntity, int>(readService, writeService), IEntityRepository<TEntity>
    where TEntity : class, IEntity<int>;
```

<!-- no-compile -->
```csharp
services
    .UseEntities<MyDbContext>(options =>
    {
        options.UseDefaults();
        options.UseRepository(typeof(AppRepository<>), typeof(AppRepository<,>));
    })
    .For<Product>()                 // AppRepository<Product>
    .For<Category, Guid>();         // AppRepository<Category, Guid>
```

To see every read and write — logging, timing, auditing — override every member the repository has: `Add`,
`Modify`, `Save`, `Remove` and `SaveChanges`; both `Details` overloads; `List` and `Count` with the search object
and with an `object`, which the generated controllers use to look a row up before a save or a delete; and, on the
complex shapes, `List` and `Count` with a list of search objects. Each member hands its call straight to the read or
write service, so one call reaches one member. The exception is `Details(id, archived)`: it returns `Details(id)`
when the filter changes nothing — none given, or an entity that is not `IArchivable` — so log there only when it does
not hand over. `Save` never passes through `Add` or `Modify`. Keep the shared logic in one class that each shape's
repository calls.

A `For<>()` whose shape has no matching class keeps the default `EntityRepository`, and the startup validation
logs a warning naming those entities. A class that cannot serve an entity — a type constraint the entity does
not meet, or a missing interface of the `EntityRepository` it replaces — throws at that `For<>()`.

**Tip**:

<!-- no-compile -->
```csharp
// Use extension methods to configure Entities.
// Take the interface as the 'this' parameter; return the concrete EntityServiceCollection<TContext>
// (every For<>() returns it, and only it implements IServiceCollection — chains stay composable).
public static class ProductServiceCollectionExtensions
{
    public static EntityServiceCollection<TContext> AddProducts<TContext>(this IEntityServiceCollection<TContext> services)
        where TContext : DbContext
        => services.For<Product>(e =>
        {
            // put logic here ...
        });
}

// Resulting:
services
    .UseEntities<MyDbContext>(/* ... */)
    .AddProducts()
    .AddCategories()
    .AddOrders();
```

## Overview

1. [Index](../README.md) — Overview of Regira Entities
1. [Entity Models](models.md) — Creating and structuring entity models
1. **[Services](services.md)** — Implementing entity services, repositories and the write pipeline
1. [Mapping](mapping.md) — Mapping Entities to and from DTOs
1. [Web Endpoints](web-endpoints.md) — Exposing entity operations as HTTP endpoints
1. [Normalizing](normalizing.md) — Data normalization techniques
1. [Attachments](attachments.md) — Managing file attachments
1. [Built-in Features](built-in-features.md) — Ready to use components
1. [Checklist](checklist.md) — Step-by-step guide for common tasks
1. [Practical Examples](examples.md) — Complete implementation examples

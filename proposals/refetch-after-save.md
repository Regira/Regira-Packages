# The re-read after a save

As of 2026-12-23. Sources: the repository at `6e0b0037` (6.7.1 plus guide edits), read; and a scratch console on the published 6.7.1 packages (`net11.0`, EF Core 11.0.1, in-memory SQLite) that sends the same `SaveCommand` and `PatchCommand` as the generated endpoints. Nothing on this page has been built in the library.

**Status: accepted on 2026-12-23 for a 6.x minor, built on `List` (see *Decisions*). Built on 2026-12-23 as a patch (6.7.2), since it only adds overloads and a property to existing types, and without *finding 1*, as proposed: the lookup is an overload of `EntityRowLookup.FetchRow` that takes includes, and the delegate is `EntityReadOptions<TEntity>.Refetch`. Still open: the measurement on SQL Server over a network, so the guides claim no speed gain.**

## Request

After a save, the endpoint fetches the whole entity again for its response. That is not always wanted and can be costly. Can it change or become configurable, or should it wait for v7?

## Recommendation

It is already configurable, but all or nothing. No part of this has to wait for v7.

1. **Fix the docs now.** `RefetchAfterSave` switches the re-read off, globally or per entity, but no guide says what the response then lacks, and one example points the wrong way.
2. **Add the middle way in a 6.x minor:** the app names the includes the re-read loads, per entity. Opt-in, default unchanged.
3. **Build it on the `List` that every such service already has**, not on a new `Details` overload. It needs no new interface member, and *finding 1* of [write-path-reads.md](write-path-reads.md) can use the same lookup.
4. **Only the app chooses, not the request.**
5. **Keep the default in v7 too.** The response of a save then stays the response of `GET /{id}`.

## What happens today

The save handler ends in `EntitySaveHelper.ResolveSavedItem`, called from one place (`EntityHandlerServices.cs:98`). `POST`, `PUT`, `PATCH` and `POST save` all come through it, from the controllers and the mapped endpoints alike, and so does a job that sends a `SaveCommand`. It calls `Details(id, ArchivedFilter.Included)`: every include flag, then the processors.

The attachment routes do not use it and ignore the setting. Uploading or replacing a file answers with the saved item. Updating a link reads the link back through `List`, without an include flag.

### What `RefetchAfterSave` covers

Set for all entities with `o.RefetchAfterSave`, or for one with `e.SetReadBehavior(...)`:

| Value | The response is |
|---|---|
| `Always` (default) | the row re-read, as `GET /{id}` answers it |
| `WhenProcessorsRegistered` | as `Always` when the entity has a processor, otherwise as `Never` |
| `Never` | the saved input, mapped to the DTO |

What a client loses with `Never`:

| Part of the response | With `Never` |
|---|---|
| Generated keys, computed columns | Present: EF Core reads them back in the save |
| Values from a database trigger | Missing |
| A reference (`customer`) | Missing; only its key is there |
| Rows of a collection that was sent | Present, but without their own references (`product`) |
| A collection that was not sent | Missing, although its rows are still stored |
| Values a processor fills in | Missing |

All of these were run. A processor that *hides* a value is skipped too: with one that masks a column, `Never` returned the real value (run), where `GET` returns the mask.

### Queries per save

An order with a customer, lines with their product, and 50 events, each behind an include flag. The input has two lines. Split queries, all statements counted, writes included:

| | Default | `Never` | Prototype: lines only | Prototype: no includes |
|---|---|---|---|---|
| `POST` | 6 | 3 | 5 | 4 |
| `PUT` | 10 | 7 | 9 | 8 |
| `PATCH` | 9 | 6 | 8 | 7 |
| `POST`, with a processor that runs one query | 7 | 3 | 6 | 5 |
| `PUT`, same | 13 | 9 | 12 | 11 |
| `PATCH`, same | 13 | 9 | 12 | 11 |

- `WhenProcessorsRegistered` equals `Never` without the processor, and the default with it.
- With split queries, each collection left out saves one statement, on every save.
- In single-query mode the re-read is one statement whatever it includes, so the gain is in rows: on the `PUT`, the default re-read returned 100 joined rows (2 lines × 50 events), the lines-only one 2.
- By default the processor runs three times on this `PUT` and four times on the `PATCH`. Only the last run is for the response; the others are *finding 5* of [write-path-reads.md](write-path-reads.md).

Time was not measured: a local in-memory database says nothing about round trips.

## The gap

A form that shows the response of its save usually needs the collections it edits, but not a large history or other heavy related data. `Never` keeps the collections and drops processors and database values. `Always` loads everything. An app that wants something in between has to replace the save handler per entity, as the prototype did.

## Proposed setting

An overload on the builders with a `TIncludes`, beside the existing one:

<!-- no-compile -->
```csharp
e.SetReadBehavior(RefetchAfterSave.Always, OrderIncludes.Lines | OrderIncludes.LineProducts);
```

- The re-read loads the flags named here, plus whatever `Includes()` loads without a flag. It still runs the processors, which receive those flags.
- A flag value of `0` re-reads the row without flagged includes.
- With `WhenProcessorsRegistered`, the includes count only when it re-reads. With `Never` they mean nothing, so the call throws `ArgumentException`.
- As today, the last call defines the entity's whole read behaviour. There is no global form, because the flags belong to one entity.

### The lookup

The re-read is a lookup by id with chosen flags. The service interface with a `TIncludes` can already do that:

<!-- no-compile -->
```csharp
// beside FetchRow in EntityRowLookup; returns null for the default key, as FetchRow does
var rows = await service.List([SearchObjectCoercion.Coerce<TSearchObject>(new { Id = id, Archived = archived })],
    [], includes, new PagingInfo { PageSize = 2 }, token);
return EntityRowLookup.Requested<TEntity, TKey>(id, rows);
```

`ResolveSavedItem` knows only `TEntity` and `TKey`. The builder knows all the types, so it stores a delegate with the options, and `ResolveSavedItem` calls that when it is there. The prototype ran this lookup, but from a replaced save handler; the delegate is not tried.

### Why not a `Details` overload

*Finding 1* and the `TODO` in `IEntityReadService.cs` suggest `Details(id, includes, …)`. Compared:

| | `Details` overload | `List` by id |
|---|---|---|
| Public interface | A new member, with a default that existing services inherit | Unchanged |
| A custom service that does not know about it | Silently loads everything | Works: it already implements `List` |
| An override of `Details` | Skipped, unless the base classes detect it | Skipped; an override of `List` runs |
| Existing calls | `Details(id, null)` would bind to a nullable `includes` parameter without a compile error (checked). Avoidable by making every parameter required | Unaffected |

`PATCH` already reads its merge base through `List`, and so does the update of an `IArchivable` whose input has no `IsArchived`.

For *finding 1*, `Modify` can use the same lookup on its read service. *Finding 5* then wants that read without processors, which `List` cannot do, so the two write-side findings still need a way to skip them. The re-read keeps processors and does not depend on that.

### Special cases

| Case | What happens |
|---|---|
| Entity without a `TIncludes` | No overload; the existing three values remain. Its only flag is `All`, so there is nothing to choose. An app that needs a choice registers the entity with an includes enum |
| Repository or wrapping service that overrides `Details` | Not called for the re-read of an entity with this setting; an override of `List` with includes is (run, for a repository). An app that masks or adds data in `Details` moves that to a processor, or does not use the setting. The guide has to say so |
| Custom read service | Works through its own `List` |
| Registered service without the `TIncludes` interface | Falls back to `Details`: a full response rather than a wrong one |
| Archived row | Found: the lookup asks `ArchivedFilter.Included`, as today (run) |
| Row security | Every filter runs. A row outside the scope answers 404 before the save (run, with an entity filter as the scope) |
| Save that moves the row out of the caller's scope, or a concurrent delete | The re-read finds nothing and the response is the saved input, as today (the move was run) |
| Attachment routes | Unchanged; they never read the setting |

## Should a request be able to choose?

**No, only the app.**

- `?includes=` on lists is a precedent, so it would not be a new risk. But it would have to work on four routes, in controllers and mapped endpoints, in the commands and in the API description, for a choice that is nearly always fixed per screen.
- What a save returns would then differ per call, and a client that stores the response has to know which parts are missing.
- A client that needs more after a save can call `GET /{id}`.
- Code that needs no response calls `IEntityService` directly, which never re-reads. An action such as a reorder gets its own endpoint, as the guides already advise for domain actions.

If clients do ask for it later, the HTTP way is `Prefer: return=minimal` (RFC 7240): a choice between a body and none, not a list of flags.

## 6.x or v7

| Change | When |
|---|---|
| Guide and docs fix | Next patch |
| `SetReadBehavior` with includes, and the lookup | A 6.x minor, preferably with *finding 1*, so both settings are explained together |
| Another default | Not proposed, so no row in [v7.md](v7.md) |

A default of `WhenProcessorsRegistered` or `Never` would save queries for everyone, but references and unsent collections would vanish from responses without an error, and adding a processor would change the response again. An app can choose that today in one line.

## Guide fix

- `entities.signatures.md` is the only AI guide that names the setting, with a comment on its values. `entities.instructions.md` should explain it where it describes the save response, with the table of what `Never` loses. `entities.patterns.md` (*Entity operations outside a controller*) promises a re-read and should link there.
- `docs/built-in-features.md` (*Read behavior*) lists the values without the consequences. Its example says `WhenProcessorsRegistered` re-fetches "only when needed", but without a processor the includes are lost as well.
- Both should warn that `Never` skips a processor that hides a value.
- The XML comments call `Always` the "current default"; "default" is enough.

## Decisions

Taken by the owner on 2026-12-23:

1. **The setting comes in a 6.x minor.** Changed to a patch once built (see *Status*). Whether it ships together with *finding 1* is settled when the release is planned; the recommendation is to do so.
2. **`List` underneath.** If building it shows that `List` has too much impact, the lookup goes through `Details` instead, in the form without the overload trap (*Why not a `Details` overload*). Nothing found so far points that way: `List` leaves the public interface unchanged. The last bullet of *finding 1* and the `TODO` in `IEntityReadService.cs` change with the build.
3. **An override of `Details` does not run for this re-read.** The app opts in per entity, and the guide says so. No startup warning.
4. **The name is an overload of `SetReadBehavior`**, so one call defines the behaviour.
5. **The default stays `Always`, in v7 too.**

## Acceptance

- Without the new overload, the statements and responses of every save stay as they are, and an overridden `Details` still runs for the re-read.
- With it, on `POST`, `PUT`, `PATCH` and `POST save`, from a controller and a mapped endpoint: only the named includes are loaded, and each processor runs once on the response and receives those flags.
- The split-query counts match the table: 9 statements for the `PUT` with lines only, against 10.
- A database-side value is in the response.
- An archived row comes back re-read; a row outside a global filter answers 404; a row that left the scope answers with the saved input.
- A repository's and a wrapping service's override of `List` runs; a custom read service works without a change; a service without the `TIncludes` interface falls back to `Details`.
- `Never` with includes throws at registration. A later `SetReadBehavior` call replaces the earlier one entirely, includes too.
- The attachment routes send the same statements as before.
- The guides, `entities.signatures.md`, the docs and `CHANGELOG.md` are updated in the same change.
- Before the guide claims a speed gain: measured on SQL Server over a network, with the bytes received.

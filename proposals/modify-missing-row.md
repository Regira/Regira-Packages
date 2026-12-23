# `Modify` on a missing row fails the rest of the batch

As of 2026-12-22. Sources: `Regira.Entities.EFcore`, read at tag `v6.7.1` (`aa1fa88`); and a scratch console on the published 6.7.1 packages (`net11.0`, EF Core 11.0.1, SQLite), with the standard `UseEntities<…>(o => o.UseDefaults())` wiring. The library has not been changed.

**Status: accepted on 2026-12-22 as a patch (see *Decision*). Built on 2026-12-23, with one difference: the return comes after `GuardNestedWrites`, so a missing row with an undeclared nested object is still refused, as `Modify_Of_A_Missing_Row_Is_Checked_Too` requires.**

## Request

When `Modify` finds no stored row, let it return `null` without running the preppers, so that it leaves nothing for the next `SaveChanges()`.

## The problem

A job or an import updates rows one by one and saves once at the end. One of those rows has been deleted in the meantime. `Modify` answers `null` for it, as documented, but its child rows stay tracked as new rows without a parent. `SaveChanges()` then fails for every row in the batch.

Reproduced with an `Order` that has `e.Related(x => x.Lines)`. Orders 1 and 2 exist, 999 does not:

<!-- no-compile -->
```csharp
foreach (var id in new[] { 1, 999, 2 })
    await orders.Modify(new Order { Id = id, Title = "new", Lines = [new Line { Product = "a" }] });
await orders.SaveChanges();
```

```text
tracked: Line(order 1) Added, Line(order 0) Added, Line(order 2) Added, Order 1 Modified, Order 2 Modified
SaveChanges threw EntityConstraintException: A database constraint rejected the change.
  (inner: SQLite Error 19: 'FOREIGN KEY constraint failed')
stored: both orders unchanged, no lines
```

- The error names neither order 999 nor the cause.
- Checking the result of `Modify` does not help: by the time it is `null`, the line is tracked.
- `Save` returns a plain `Task`, so its caller does not see the `null` at all.
- Without a foreign key in the database, the orphan line would presumably be stored. This was not tested.

**Who is affected:** code that calls `Modify` or `Save` itself, on an entity with a synced collection or a prepper that marks rows. Without a payload collection, the same batch saved both orders. The web endpoints check that the row exists first and answer 404, so they only meet this if the row disappears between that check and `Modify`.

## Cause

`EntityWriteService.Modify` (`src/Entities.EFcore/Services/EntityWriteService.cs:80`) runs the preppers whether or not it found the row (`:118`–`:121`). With `original: null`, a `Related()` sync sees every child as new and marks it `Added`. The log that takes such marks back is not created on this path (`:118`), and is only used when something throws.

This is known behaviour. `entities.instructions.md:718` says:

> A `Modify` whose stored row is not found runs its preppers and no validator, answers `null`, and takes nothing back

So the change below alters a documented answer. The same section says that a batch can catch one item's refusal "and go on with the next in the same scope". A missing row is the case where that does not work.

## Proposed change

Return as soon as the row is not found:

<!-- no-compile -->
```csharp
var original = await readService.Details(item.Id, ArchivedFilter.Included, token);
if (original == null)
{
    Logger?.LogDebug("{EntityType} #{Id} not found, nothing modified", typeof(TEntity).FullName, item.Id);
    return null;
}
```

The later `original != null` checks in `Modify` can then go.

I tried this from the outside, with a write service that returns `null` before calling `base.Modify`. The batch above then saved both orders with their lines, and nothing was tracked for 999.

**What a caller notices:**

- `Modify` still returns `null`, and validators still do not run.
- A prepper no longer runs for a missing row. One that throws there, or does something outside the database, stops doing so.
- `GuardNestedWrites`, which now runs whether or not the row was found, no longer runs for a missing one either. Whether that check has to refuse such a call is for the owner to confirm.
- An app that used this path to insert rows through its own prepper would break. I know of none.

### Alternative: run the preppers, then take back their marks

Create the log on this path as well, and undo it before returning `null`. Preppers still run, which stays closer to the guide, but their queries and side effects are spent on a row that does not exist. I recommend the early return because it is simpler and leaves nothing to undo.

## Decision

**It ships as a patch, not in v7.** `AGENTS.md` keeps a change to a documented answer for the next major. This one is treated as a defect: the returned value stays the same, the guide sentence describes a side effect that no caller can use, and the failure hits rows that have nothing to do with the missing one. The changelog bullet says that preppers no longer run for a missing row.

## Acceptance

- The batch above saves orders 1 and 2 with their lines, through `Modify` and through `Save`.
- After a `null` from `Modify`, the change tracker holds what it held before the call, including an item the caller was already tracking.
- No prepper runs for a missing row.
- An archived row is still found and updated. A row hidden by a global filter is treated as missing.
- The sentence at `entities.instructions.md:718` is rewritten, and `Regira.Entities.EFcore` and `Regira.Entities` each get a version and a changelog bullet as `AGENTS.md` prescribes.

## Until then

Look the row up first, with archived rows included as `Modify` does:

<!-- no-compile -->
```csharp
if (await orders.Details(order.Id, ArchivedFilter.Included) != null)
    await orders.Modify(order);
```

This saved the batch above correctly on 6.7.1. It costs a second full read per row, and a row deleted between the two calls still causes the failure.

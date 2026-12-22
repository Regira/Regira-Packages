# Bulk writes through the entity services

As of 2026-12-22. Sources: tag `v6.7.1` (`aa1fa88`), read; a report from a consuming app, checked claim by claim against that tag; and scratch consoles on the published 6.7.1 packages (`net11.0`, EF Core 11.0.1, split queries), on SQLite and on SQL Server LocalDB; and that app's response to the first version of this page. Nothing was measured over a network. Nothing on this page has been built in the library.

**Status: direction decided on 2026-12-22 (see *Decisions*), not scheduled and not built.**

## Recommendation

1. **Load the stored rows of a batch in one go.** A new opt-in call before the loop. Updating 1000 rows went from 3000 reads to 6 in a prototype, with the same stored data.
2. **Let one missing row leave the batch alone.** Accepted as a patch, in [modify-missing-row.md](modify-missing-row.md). It ships before `LoadOriginals` or with it.
3. **Correct the guide on pausing reactors.** The singleton flag it shows would silence other requests in a live API.

## What a bulk update costs today

The guide's pattern is a loop of `Modify` and one `SaveChanges()`. The writes are batched, the reads are not: each `Modify` looks up its own stored row through `Details` (`EntityWriteService.cs:89`), with every include, and with split queries that is one query per collection on top.

Measured on an order with a customer, five lines with their product, and two tags: three reads per row.

| 1000 orders | Reads | Time, local SQLite | Time, 1 ms added per read |
|---|---|---|---|
| Loop, one `SaveChanges()` | 3000 | 0.7–1.2 s | 3.5–3.6 s |
| Stored rows loaded first (prototype) | 6 | 0.4–0.7 s | 0.3 s |

On LocalDB, with four collections, the reads went from 5000 to 10, and the whole update from 1.1–1.5 s to 0.5 s.

The local times vary between runs. The last column simulates a database across a network, where the reads dominate. The number of writes is the same in both.

## 1. Load the stored rows first

<!-- no-compile -->
```csharp
foreach (var chunk in changes.Chunk(500))
{
    await orders.LoadOriginals(chunk.Select(x => x.Id));   // new
    foreach (var order in chunk)
        await orders.Modify(order);                        // unchanged
    await orders.SaveChanges();
}
```

`LoadOriginals` reads the rows by `Ids`, archived rows included, through the same filtered query as `Details`, and without processors ([write-path-reads.md](write-path-reads.md), finding 5). The next `Modify` of each row takes its original from there instead of reading it.

**Why not `ModifyMany(items)`?** Apps override `Modify`, and wrap it. A second write method would either skip those overrides without a sign, or loop over `Modify` and gain nothing. With `LoadOriginals`, the loop, the overrides, the preppers and the validators run as they do now.

**Shape:**

- A default interface member on `IEntityWriteService<TEntity, TKey>` that does nothing. A service that does not implement it still works, one read per row. `EntityRepository` and `EntityWrappingServiceBase` forward it.
- It needs a read by several ids with the includes of `Details`. `List(object)` cannot ask for includes, so this is a new member on `IEntityReadService`, with a default that calls `Details` per id.
- The loaded rows belong to the DI scope, not to the write service. The instance a repository uses is not the one the scope hands out: a first prototype that kept them on the service had no effect at all.
- A row is used once, then dropped. `SaveChanges()` drops what is left. A row that was not loaded is read by `Modify` itself, so a forgotten or missing id costs a read and nothing else.
- Ids go to the database in chunks of 500, **as one parameter** (`EF.Parameter(ids)`). EF Core's default of one parameter per id made loading 1000 rows take 390–460 ms on LocalDB, against 100–120 ms. The global id filter (`FilterIds`) uses that default, so this read cannot simply go through `Ids`. `StoredRowReader` reads by 500 ids in the default way too, and is worth measuring. The checks per provider are in [paged-reads.md](paged-reads.md).

**Checked with the prototype**, which used only public seams (`UseWriteService` and a read service of its own):

- 1000 orders with lines added, removed, changed, emptied and left out, a changed foreign key, and archived rows: identical stored data.
- One refused row, one hidden by a filter and one that does not exist, in a batch of five: the same answer per row as today (an exception, `null`, `null`), and the other two rows saved.

**What the caller takes on:** the original is as old as the load. A `[ServerOwned]` value changed by someone else in between is written back with its older value. That gap exists today between `Modify` and `SaveChanges()`; loading first makes it longer. The guide should therefore show the load inside the chunk, right before its loop, and point to concurrency tokens.

The includes setting in [write-path-reads.md](write-path-reads.md) combines with this: it makes each loaded row smaller, where this makes the number of reads smaller. For a bulk write, this one matters more.

## 2. A missing row

With today's `Modify`, a deleted row in the batch leaves its child rows tracked, and `SaveChanges()` fails for all of them. Confirmed again on 6.7.1. See [modify-missing-row.md](modify-missing-row.md).

## 3. Pausing reactors: a guide fix

The guide says there is no built-in switch, and suggests a singleton flag that `CanReact` checks (`entities.instructions.md:1137`). That suits a seeder that runs before the app starts. In a running API the flag is shared by all requests, so an import would also silence the reactions to everyone else's saves.

An `AsyncLocal<bool>` covers one call only. In a test with three concurrent saves, two of them paused, only the third was reacted to:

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
// in the reactor: CanReact(change) => !Reactions.Paused && …

using (Reactions.Pause())
    await orders.SaveChanges();
```

There is no setter on purpose. A flag set inside an awaited helper is lost when the helper returns, as `AsyncLocal` changes do not flow back to the caller (checked). For the same reason `Pause()` is not async, and is called in the method that saves.

It has to stay set until the commit, because that is where reactors run. The guide should add this form, name the difference, and mention that a primer of the app's own can check the same flag in `CanPrepare`. When the goal is one message instead of a thousand, a batch reactor is the better answer, and exists.

**No switch in the library:** which reactions an import may skip is the app's decision, and the hooks are there. Reading the stored rows for reactors is already batched: 2 queries for 1000 rows.

The app the report came from confirms this form: it pauses its reactors and a primer of its own the same way.

## The report's claims

| Claim | Verdict at 6.7.1 |
|---|---|
| An update reads the stored row twice before it saves | **Right for `PATCH`**, with a count or a third row read in between. A `PUT` reads it once, plus a count. For an archivable entity whose input lacks `IsArchived`, the count is a row read |
| Both reads run the includes and the processors | **Right**, though only `Details` asks for every include |
| "Nothing closes it here" | **Not quite:** a write service with a narrower read service does, through `UseWriteService`. Regira-Blog does this |
| Regira has no bulk path that runs preppers and validators | **Partly:** the loop runs both. What is missing is the batched read (1) |
| Preppers and validators cannot see rows queued in the same save | **Partly:** a query cannot, `ChangeTracker.Entries<T>()` can, and the guide says so |
| No switch for primers or reactors | **Right**, and left that way (3) |
| `FilterList` returns the raw query for an empty array | **Fixed in 6.6.3**, as a security fix. The app can remove its workaround |
| `ZipManager` works in memory only | **Right**; skipped for now (*Decisions*) |
| A paged read repeats the filter in every split query | **Right**, and costly. Measured since, and proposed in [paged-reads.md](paged-reads.md) |

## Considered and left out

- **A batch form of preppers and validators.** Lookups per item are the other cause of many reads. The guide already says to load them once before the loop, and the library cannot know which lookups an app needs.
- **Skipping unchanged child rows.** A sync writes every child row it receives: an order sent back unchanged wrote all 8 of its rows. The guide documents it. Changing it would affect timestamps, tokens and reactors, so it needs a proposal of its own.
- **A bulk endpoint.** Which rows, which rights and which answer for a partly refused batch are the app's to decide.

## Decisions

1. **`LoadOriginals`, not `ModifyMany`.** The loop over `Modify` stays the one way to update rows, so an app's overrides keep running.
2. **No zip change for now.** `ZipManager` keeps building and unpacking archives in memory. An app with archives too large for that uses SharpZipLib's streams directly, as the reporting app does.

## Acceptance for 1

- Without the call, every query and answer stays as it is.
- With it: identical stored data for the cases above, and also for `[ServerOwned]` values, concurrency tokens, nested `Related()` collections and attachments, which the prototype did not cover.
- An overridden `Modify`, on a repository and on a wrapping service, still runs for every row.
- A row outside a global filter stays missing. Rows loaded in one scope are never seen in another.
- The same id modified twice in one scope reads the row again the second time.
- Measured on SQL Server over a network before the guide names a gain.

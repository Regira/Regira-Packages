# What a save reads

As of 2026-12-22. Sources: tag `v6.7.1` (`aa1fa88`), read; and two runs (`net11.0`, EF Core 11.0.1, SQLite): the API of a blog app built on Regira, on a seeded database, with its SQL logged, on the 6.7.0 packages; and scratch consoles for findings 2 and 5, on 6.7.1, the latter on SQL Server LocalDB. The statement counts under finding 5 come from a consuming app on 6.7.1 and SQL Server.

**Status: decided on 2026-12-22 (see *Decisions*), not scheduled. Finding 2 is built in 6.7.2 and finding 5 in 6.8, the others are not built.**

## Recommendation

1. **Let an entity choose what `Modify` loads for the stored original.** Opt-in, minor release. The largest gain where a detail view includes other large entities.
2. **Stop `Modify` on a missing row before its preppers run.** Built in 6.7.2: it left child rows tracked, and the next `SaveChanges()` failed on them.
3. **Let `PATCH` leave alone the collections its body does not name.** It changes a documented answer, so v7. The merge base can then be read without includes.
4. **Drop the existence check before an update.** It needs 2 and a `Save` that returns its result, so v7.
5. **Run no processors on the rows a write reads.** Built in 6.8: they cost queries, and a processor could change what an update stores.

## What a save reads today

Except for a `COUNT`, each of these reads also runs the entity's processors.

| Step | Where | Reads |
|---|---|---|
| `PATCH` only: the merge base | `PatchHandler.cs:53` | the row through `List`, with whatever `Includes()` loads when no flag is asked for |
| Existence check | `EntitySaveHelper.cs:45`, `:57` | a `COUNT`; for an `IArchivable` whose input DTO has no `IsArchived`, the row through `List` instead |
| The stored original | `EntityWriteService.cs:89` | `Details`: every include flag |
| The response | `EntitySaveHelper.cs:95` | `Details` again, unless `RefetchAfterSave` says otherwise |

## Findings

### 1. The original is loaded with every include flag

`Details` loads what a detail page renders. A save needs less: the entity's own row, and the rows of the collections it syncs. The far end of each of those rows is read and never used.

In that blog app, a post's relations each include the other post, and a series' memberships each include their post, bodies and all. Per save, the original alone read this much text of *other* posts (UTF-8; `nvarchar` on SQL Server is about double):

| Saved entity | Median | Largest |
|---|---|---|
| Post (47) | 23 KB | 84 KB |
| Series (7) | 73 KB | 156 KB |

Dragging a series to another place in the overview changes one number, and pays this once per renumbered series.

An app can avoid it now, but only by going around the library. The blog app does: a read service that answers `Details` through `List` with chosen flags, and a subclass of `EntityWriteService` per entity to pass it in. That is three classes for one setting. With them, a post save runs two `SELECT`s fewer (17 to 15), and the queries reading other posts' bodies halve (4 to 2 for a post, 2 to 1 for a series). The other half is the re-read for the response. The responses and stored data were the same in all 31 compared states, and a full reseed gave the same content.

Median save time did not change measurably on local SQLite (12.5–13.9 ms for a post, before and after). The case for this is data volume and round trips to a remote database, which still has to be measured.

**Proposal:** a setting on the builders with a `TIncludes`, name open:

<!-- no-compile -->
```csharp
e.SetOriginalIncludes(BlogPostIncludes.Categories | BlogPostIncludes.Labels | BlogPostIncludes.RelationRows);
```

- Without it, nothing changes. Preppers and validators receive the original, and the guide promises it is loaded like `Details`, so narrowing it has to be the app's choice.
- A `Related()` collection left out stays correct: `RelatedCollectionPrepper` loads the stored rows itself when the original does not carry them (`RelatedCollectionPrepper.cs:48`), as does the attachments sync. It costs a query. What is lost is the graph-wide foreign-key check of `DropStaleReferencesInGraph` for that collection, so the guide should advise naming every synced collection.
- The read stays the filtered, archived-inclusive query, so row security holds.
- The seam underneath is `EntityRowLookup.FetchRow(id, includes)`, a `List` by id with chosen flags. The re-read for the response uses it when `SetReadBehavior` names includes (built in 6.7.2).

### 2. `Modify` on a missing row leaves child rows tracked

Up to 6.7.1, when no stored row was found, `Modify` still ran the preppers with `original: null`. `Related()` took that for an insert and marked the children `Added`. `Modify` then returned `null`, and nothing took the marks back. Run on 6.7.1, for an order with one line and an id that does not exist:

```text
Modify on a missing row returned: null
tracked: Line Added
SaveChanges threw EntityConstraintException: A database constraint rejected the change.
```

The endpoints check first and answer 404. A job or an import that calls `Modify` in a loop was not protected: one row deleted meanwhile failed the whole batch, with an error that did not name it. The guide documented that this path ran the preppers and took nothing back, so the fix changed a documented answer.

**Proposal:** return `null` as soon as the original is not found, before any prepper. Built in 6.7.2, after the check on nested writes.

### 3. A one-field `PATCH` saves every collection that `Includes()` loads by default

The merge base is read without an include flag. When an app loads collections for such a read, as the blog app does so that a list gets what a card shows, they join the merged input and are synced again. Patching only `summary` on one post:

| Request | Commands | `SELECT` | Writes |
|---|---|---|---|
| `PUT` without collections | 18 | 17 | 1 |
| `PATCH` of `summary` | 32 | 22 | 10 |

The nine extra writes update attachment links, categories, labels and the series row, none of which changed. The guide documents this (Step 13, *PATCH vs PUT*), and that a child column the input DTO lacks is cleared by it. From reading the code there is also a race, not reproduced: a child row added between the merge read and the original's read is missing from the merged input, so the sync deletes it.

**Proposal, v7:** leave a collection navigation out of the merged input unless the body names it. `null` already means "untouched". Nothing then needs the includes, so the merge base becomes the row's own columns, and the two should ship together. One case to check: an entity property computed from an include, which the input DTO also declares. Until then the guide's advice stands: gate the include behind a flag.

### 4. The existence check repeats what `Modify` finds out

Every `PUT` counts the row, and then `Modify` looks it up through the same filters and returns `null` when it is missing. The handler cannot use that answer, because `IEntityWriteService.Save` returns a plain `Task`. Calling `Modify` from the handler instead would skip repositories that override `Save`, which the guide says the controllers call.

The `COUNT` is a cheap keyed query, so this is last. For an `IArchivable` without `IsArchived` on its input DTO it is a whole row, and the flag could be taken from the original instead.

**Proposal, v7:** `Task<TEntity?> Save(…)`, with the handler answering 404 on `null` for an update. It depends on finding 2; without that fix, a missing row would run preppers.

### 5. Processors run on the rows a write reads

A processor fills in what an answer shows. `Details` and `List` run it, so it also runs on the stored original and on the merge base of a `PATCH`.

**It can change stored data.** `[ServerOwned]` restores a value from the original, and the original has been through the processors. With a processor that masks a server-owned column for display, an update of another field stored the mask:

```text
stored after an update that does not touch it: *** (was real1)
```

From reading the code, a `PATCH` does the same to any masked column the input DTO declares, because the masked value is merged and saved. That was not run.

**It costs queries.** A consuming app's most frequent write, a `PATCH` of one flag, runs 30 statements, 20 of them these reads. Seven of the 20 are processor queries, and nothing uses their result.

**Built in 6.8.** Beyond the proposal below, the read of the stored `IsArchived`, the row a delete rule judges, and an attachment link or file about to be replaced skip them too. Two reads keep them: the row a `DELETE` answers with, because skipping them would show what a processor hides, and the library's own attachment processors, because the write needs the file key they fill in.

**Proposal:** the reads of a write skip the processors: the original, the merge base and `LoadOriginals` ([bulk-writes.md](bulk-writes.md)). The re-read for the response keeps them. No setting; the rule is that a processor is for answers.

A prepper or validator that reads a processor-filled value from the original would find it empty. The guide promises an original "loaded like `Details` (every include flag)" and says nothing about processors, so it has to state the rule. Until the change ships, it should warn against a processor that overwrites a mapped column.

### What this adds up to

For that app's 30 statements:

| Change | Statements saved |
|---|---|
| Original's includes (1) | 4 |
| No processors on a write's reads (5) | 7 |
| Merge base without includes (3) | 3 |
| No existence check (4) | 1 |

All but the last bring it to 16. Finding 1 alone would leave 26.

## Decisions

Taken on 2026-12-22:

1. **Finding 1 becomes a setting**, in a minor release. Any entity whose detail view includes other large entities pays for them on every save, and nobody notices until they read the SQL.
2. **Finding 2 ships as a patch.** Built in 6.7.2.
3. **Finding 3 waits for v7**, together with its smaller merge base. It is on the list in [v7.md](v7.md).
4. **Finding 4 is done only if `Save` changes for another reason as well.** It is on that list with this condition.
5. **Finding 5 ships before v7**, in a minor release with an upgrade note, because it stops wrong data from being stored. The note names the risk: a prepper or validator that relies on processed values.

The consuming app asked for 5 and for the smaller merge base in 3, and agrees with the rest.

## Before building

- Tests for 1: the default stays `Details`; a narrowed original syncs a named and an unnamed collection alike; an archived row and a row outside a global filter answer as before.
- Tests for 5: a masked `[ServerOwned]` column keeps its stored value on `PUT` and `PATCH`; no processor runs on a write's own reads, and each runs once on the response; attachment links still update, since `Regira.Entities` has a processor of its own for them.
- Measure 1 on SQL Server over a network, with the bytes received, before claiming a speed gain in the guide.

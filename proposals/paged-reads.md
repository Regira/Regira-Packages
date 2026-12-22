# Reading a page by its ids first

As of 2026-12-22. Sources: tag `v6.7.1` (`aa1fa88`), read; measurements by a consuming app on its own data; and a scratch console on the published 6.7.1 packages (`net11.0`, EF Core 11.0.1, SQL Server LocalDB). Neither was measured over a network. Nothing on this page has been built in the library.

**Status: accepted on 2026-12-22 (see *Decision*), not scheduled and not built.**

## Recommendation

Add an opt-in read for lists: find the page's ids in one statement, then read the rows and their includes by those ids. Pass the ids as **one** parameter; without that, a large page gets slower instead of faster.

## The problem

`EntityReadService.List` builds one query with filter, order, page and includes. With split queries, EF Core runs one statement per included collection and repeats the filter, the order and the page in each. A costly filter is paid for that many times.

The consuming app, on a list of 600 rows with 8 queries a page:

| Page | As today | Ids first |
|---|---|---|
| With a keyword | 141 ms | 47 ms |
| With a recursive filter | 157 ms | 45 ms |
| With a filter through a join | 117 ms | 24 ms |
| No filter | 24 ms | 12 ms |
| 500 rows, no filter | 83 ms | 59 ms |

My own test, on an order with four collections and a keyword that also searches the lines. Every page held the same rows in the same order:

| Rows | Page | As today | Ids first, EF Core's default | Ids first, one parameter |
|---|---|---|---|---|
| 600 | keyword, 50 rows | 32 ms | 22 ms | 16 ms |
| 600 | no filter, 50 rows | 16 ms | 14 ms | 7 ms |
| 600 | no filter, 500 rows | 53 ms | **123 ms** | 37 ms |
| 5000 | keyword, 50 rows | 84 ms | 30 ms | 19 ms |
| 5000 | no filter, 50 rows | 65 ms | 26 ms | 16 ms |
| 5000 | no filter, 500 rows | 105 ms | **146 ms** | 50 ms |

The bold column is the trap that app reported: by default EF Core sends one parameter per id, in every split query.

## Why in the library

An app can do this today with a read service of its own (`UseReadService`), and the consuming app does. It then has to copy the rest of `List`, running the processors included, and that copy drifts when the library changes. This is the "copied class" for which `AGENTS.md` asks for a seam.

## Shape

- A per-entity setting next to `SetReadBehavior`, off by default. The name is open.
- It applies to a paged list. A read without a page, or an entity without included collections, gains nothing and keeps today's query.
- Filter, order and page come from the query builder, as now. The second step calls `AddIncludes` on the rows with those ids, puts them back in the order of the ids, and runs the processors once.
- `EF.Parameter(ids)` sends the ids as one JSON array. To check per target and provider before building: whether `net8.0` (EF Core 8) needs or has it, and what MySQL and PostgreSQL make of it.
- A query builder that overrides `Query` as a whole would be bypassed. Startup validation should refuse the setting there.
- A row deleted between the two steps is missing from the page. Split queries already allow this kind of gap.

## Decision

**The setting is added, in a minor release.** It is opt-in, and two sets of measurements agree.

## Acceptance

- Without the setting, every query stays as it is.
- With it: the same rows, order, count and processor results, for a union of search objects, typed sorting, a filter that joins, and archived rows.
- A row outside a global filter never appears.
- A page of 500 is faster than today, not slower.

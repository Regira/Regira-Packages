# Regira Source Repository — Agent Guide

For AI agents working **on** the Regira source (modules, guides, bugs, tests). Consumer projects use
`ai/AGENTS.md` instead — never add consumer-scaffolding content here.

---

## Keep things in sync (first priority)

Edits here reach further than this repo. Change one of these and update its counterparts in the same
turn; if a counterpart edit is out of scope, say so explicitly rather than leaving things inconsistent.

| You change… | Also update… |
|---|---|
| a public signature or behaviour | the module's `ai/*.md` and `README.md`. The MCP knowledge base is built from `ai/`, so a stale guide ships to every agent that asks |
| a package version | `CHANGELOG.md`; Regira-Website's `packages.json` is regenerated from this repo's `src/` by `npm run packages` over there |
| the path or filename of a doc page under `src/*/` | the links into it — regira.com's views and Regira-Blog post bodies point at this repo's Pages site with absolute URLs |

**Write docs in final state, not as a diff.** No change history, "previously…/now…", "fixed", "updated"
or migration notes — every document reads as if it had just been authored cleanly.

---

## Repository layout

.NET NuGet packages published to nuget.org, in two tiers: `Common.{Hub}/` projects hold a family's
abstractions (`Common.Entities`, `Common.Office`, `Common.Media`, `Common.Security`, ...), and ~60
`{Family}.{Provider}/` projects implement backends (`Entities.EFcore`, `PDF.Spire`, `Mail.SendGrid`, ...).
A hub ships its AI guides in `ai/` plus a `build/` `.props`/`.targets` pair that extracts them into
consumer projects on `dotnet build`.

```
src/
  Common.Setup/
    ai/                  # project.setup.md, shared.setup.md (consumer-facing)
      commands/          # slash commands
    build/               # Regira.Setup.props, Regira.Setup.targets
  Common.Entities/       # hub — ai/ (entities.instructions.md, entities.signatures.md, ...) + build/
  Common.Office/         # hub for PDF, Excel, Word, Mail, ... — ai/ + build/
  PDF.Spire/             # provider — usually no ai/ (see Adding a module)
ai/
  AGENTS.md              # consumer bootstrap guide, served verbatim by the MCP server
  learnings.md           # contributor memory log
tools/GuideVerifier/     # compiles the csharp snippets in guides and docs
```

---

## Working on a module

Read the hub's `*.instructions.md` before touching a module's source; `*.signatures.md` and
`*.examples.md` carry exact API detail. Read `ai/learnings.md` before substantial work, and add a row
when a task reveals a durable lesson or a pitfall too small for a guide section. After a source change,
`/update-guide` proposes the guide patch.

### Adding a module, and developer docs

Before adding a provider or a hub, read [CONTRIBUTING.md § Adding a module](CONTRIBUTING.md#adding-a-module):
a provider is documented in its hub's guide, and several lists change together. Before writing or moving a
`README.md` or a `docs/` page, read [§ Developer docs](CONTRIBUTING.md#developer-docs).

Three rules hold for every `.md` edit here:

- **Two layers that never refer to each other:** `ai/` for AI agents, `README.md` + `docs/` for developers.
- **Snippets in both layers are compiled** by `tools/GuideVerifier`. Register a new guide file in
  `projects.json`, and mark a genuine fragment with a `<!-- no-compile -->` line directly above its fence,
  never in the info string.
- **Liquid runs over every `.md` file**, even inside backticks or a fence, because the Pages site is a Jekyll
  build. Never write two opening curly braces, or an opening curly brace followed by `%`, outside the `raw`
  block that § Developer docs describes.

### Ship the shape, not the case that reported it

Work arrives concrete — a consumer report, one app's schema, a failing endpoint. What ships is the
general shape behind it.

- **Name the mechanism, never the reporting domain.** An XML doc, validator message, exception or public
  API name that says *"featured attachment"* is wrong for every other shape it covers; *"an entity
  referencing one of its own children"* is right for all of them.
- **Prose generic and short; examples concrete.** One worked example, not three — one that drags in no
  unrelated subsystem.
- **One home per explanation.** Everything else links to it; a second copy drifts. The general rule goes
  in the general guide, with a short pointer where readers arrive from.
- **Test fixtures are examples too** — reuse the guide's example names so the two read as one thing.

### Deprecated backends

`Excel.EPPlus` and `PDF.DocNET` take fixes for crashes, data loss and security holes only. Any other gap becomes an ignored test
that says why, and a line in the backend's docs.

---

## Scope of a fix or an improvement

For working out a fix or improvement from a report, and for reviewing a change. A report usually comes from
an app built on Regira: the app is the evidence, not the yardstick.

**Regira owns the plumbing; the app owns its decisions:** policy (lockout, retention, who may see what),
workflows, and anything tied to one database or provider beyond what a backend wraps. An app that replaces a
default through an option, an override or a registration of its own is the design working. Only an app that
has to patch around the library is a finding.

Ask in order and stop at the first yes:

1. **A defect in what ships** (code, a guide or example, a `build/` target)? Fix it.
2. **Does the app go around the library for lack of a seam** (a filter that rewrites a result, reflection, a
   copied class)? Add the smallest seam: opt-in, additive, every default unchanged.
3. **A policy, a workflow or a new capability?** It stays in the app. A guide recipe if apps keep rebuilding
   it; a new extension point is a proposal under `proposals/`, for the owner.
4. **Would it change a default or a documented answer?** Not before the next major (`proposals/v7.md`). A
   security fix may change behaviour in a patch; its changelog bullet says what a caller sees change.

What a .NET developer would know or look up is not a finding, unless a guide or a default points the wrong
way. A review asks the same of the diff (which of the four, and does it stay that size?) before the sync
table, the version and the changelog.

---

## Versioning & releases

Every package owns its `<Version>` in its `.csproj` (SemVer). Published versions are **immutable on
nuget.org** — never overwritten or reused.

- **Any change that ships** — source, packed `ai/` guides, `build/` props/targets — leaves the changed
  package's `<Version>` **above its last published version**: patch for fixes and guide-only changes,
  minor for backward-compatible features, major for breaking changes. Edits since the last publish may
  share one bump.
- **Members added to an existing public type are a patch** — a model property, an overload beside an
  existing one. Minor is for something a consumer has to go and adopt: a new type, registration or
  extension point. A member that completes an existing shape (`QKeyword`'s `Trimmed*` family beside
  `Trimmed`) doesn't move the family's version line; the family publishes on one aligned number.
- **Bump only packages you changed.** The number you write is provisional — the release tooling
  re-versions dependents at publish (run from outside this repo) — but follow the rules above so a
  changed package is publishable at any moment.
- **The release tooling stamps the release date** into every assembly it packs, as
  `AssemblyMetadata("RegiraReleaseDate")` (`Directory.Build.targets` adds it when the `RegiraReleaseDate`
  property is set). That date decides which license keys cover the release
  ([licensing.md](licensing.md#which-releases-a-key-covers)). A Release build or pack of your own carries no
  date, and every key covers it, so a package for nuget.org comes from the release tooling only.
- **Record every shipped change in [CHANGELOG.md](CHANGELOG.md)** in the same change: one bullet under
  `## Unreleased` — `` `PackageId` x.y.z — one-line summary``. Don't date the heading; the release does.
- **The release consolidates the Unreleased block as it dates it**, because the block becomes the release
  page's notes. It opens with one line on the aligned version: the new packages, and the packages that ship
  only dependency moves. Then come these sections, in this order, each left out when empty:
  - `### ⚠️ Upgrade notes`: every change that can break an existing app or that the app has to act on, one
    bullet each, saying what the app sees and what to do. Such a change appears here only.
  - `### New` and `### Fixes`: one bullet per change, `` `PackageId` — summary``, without the version the
    heading already carries. A change's guide and doc edits fold into its bullet.
  - `### Dependencies and security`: advisories, majors and per-target lines, with the minor moves on one line.
  - `### Guides`: one bullet per package for the guide-only changes, listing the topics.

  A bullet says what changes for the consumer, not how it is built or tested. An internal change with no
  visible effect gets no bullet.
- **The tag and GitHub release come last, from this repo.** `.github/workflows/release.yml` tags a `main`
  commit and publishes the release page with notes from that version's `CHANGELOG.md` block. It publishes
  nothing to nuget.org, so it refuses a version the registry lacks, an undated changelog heading, and a
  commit not on `main`.

---

## Git

Commit or push only when the user explicitly asks. Leave finished work in the working tree and report
what is ready — a review verdict ("ready to commit") or a checklist step is not that ask.

- **Work collects on `release/<version>`**, the branch of the planned release (`release/6.8.0`). It is cut from `main`
  when the previous release is out, and deleted once its own release is in `main`. While two are open, a change goes
  into the oldest one it has to ship in, and that branch is merged into the newer one. The name never is `v<version>`:
  the release tag has that name.
- **One branch and one pull request per self-contained change, into the release branch.** Cut the branch from the latest
  `origin/release/<version>` (`fix/…`, `feat/…`, `docs/…`) and put the tests, guide text and changelog bullet in the same PR.
- **A direct commit to the release branch is possible but discouraged.** Keep it for a small edit that needs no review, such as
  a line in this file or a typo in a guide. A change to package code gets a PR. Never push to `main` directly.
- **The owner approves and merges.** Open the PR and stop there; merge only when the user names that PR. A PR into
  the release branch is squashed, so each change is one commit that can be reverted.
- **The release branch goes into `main` only for its release**, as one squashed PR, so `main` holds one commit per
  release. The commit of each change stays on the release PR's page. A branch still open after that is rebased onto
  the next release branch.
- **Work in a worktree of your own** when another session may be using the checkout.
- **Two PRs that both add a bullet under *Unreleased* conflict in `CHANGELOG.md`.** Merge `origin/release/<version>`
  into the branch and keep both bullets.

---

## Slash commands

Source in `src/Common.Setup/ai/commands/`. All but `/update-guide` are packed in `Regira.Setup` and
extracted to a consumer's `.claude/commands/` on build; `/update-guide` is source-repo only (consumer
guide copies are overwritten on each extraction).

| Command | Purpose |
|---|---|
| `/new-entity` | Scaffold a full Regira entity in a consumer project |
| `/new-project` | Bootstrap a new consumer project |
| `/sync-guides` | Refresh stale extracted guides in a consumer project |
| `/update-guide` | Propose a guide patch after a source code change |
| `/evaluate` | Run a structured quality evaluation on a module |

---

## Code conventions

- Keep `Program.cs` thin and use `IServiceCollection` extension methods
- Prefer abstractions over concrete types in cross-module dependencies

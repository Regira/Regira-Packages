# Regira Consumer Bootstrap

Use this file as the authoritative downstream bootstrap for choosing the project template, selecting Regira packages, and generating code inside a consumer repository.

In a consumer repository, use this file plus any local `.regira/instructions/*.md` guides as the available sources of truth.

> **Building a browser front-end (Vue 3 SPA)?** That is a separate **npm / TypeScript** family
> published from `Regira-Modules`. Load the **front-end consumer bootstrap** —
> `get_bootstrap_guide(platform: "frontend")` — **before** choosing a UI framework, package manager or
> project structure. Do not route SPA work to the .NET packages below.

## Golden path — .NET API + Vue SPA

The shortest route to a running full-stack app. Each phase has a checkpoint; don't start the next one
until it passes. Everything below this table is reference — follow a link only when a phase needs more
than its one-liner.

| # | Phase | Do | Checkpoint |
|---|-------|----|------------|
| 0 | Classify | List top-level entities, their owned collections, and the auth mode. Owned rows are configured through the parent's `Related(...)` — they are not entities, get no `.For<>()` and no controller. | Every entity marked simple or complex, every owned collection named |
| 1 | Probe | `dotnet --version`, `node -v`, `npm -v`, `git --version` | All four resolve |
| 2 | API host | `project.setup` (a section of `Regira.Setup` — `get_package(id: "Regira.Setup", section: "project.setup")`) → host, `DbContext`, `UseEntities<TContext>(e => e.UseDefaults())`, `ConfigureDefaultJsonOptions()`. **Settle the route prefix now** — for controllers `opts.UseCentralRoutePrefix(new RouteAttribute("api"))` from `Regira.Web.Routing`, for mapped entity endpoints `app.MapEntityEndpoints(o => o.Prefix = "api")`, or none: the SPA's config, its axios base and the dev proxy all have to agree with it, and changing it after phase 4 re-verifies every URL | `dotnet build` clean; `/openapi/v1.json` served |
| 3 | Register | One `.For<>()` per top-level entity; one `e.Related(...)` per owned collection | Every startup **warning** answered — an ignored `?q=` or an out-of-scope global filter is a defect, not noise (informational lines are expected; on an entity without `IHasNormalizedContent`, a custom `Filter(...)` that never reads `so.Q` gets a `?q=` warning of its own (with the interface, the global filter answers `?q=`: leave `Q` to it): read it there with `FilterQ` or `EF.Functions.Like` (a `string.Contains` is case-sensitive on SQLite), or the keyword box does nothing). Four may stand by design, since the validators read the model's shape and registrations, not your DTOs, queries or custom services: a dual write path whose parent input DTO leaves the collection out, an archivable parent whose dependents' reads never join it, and the `?q=` warning for an entity whose own repository or service reads `Q` (the Identity-users and Virtual-entity blueprints), and the `?q=` warning for an entity with no text to search (a per-user cart) — note the reason beside the registration. On `net10.0`, EF's `PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning` is expected for an aggregate parent — see `entities.instructions` Step 11 |
| 4 | Prove the API | create → update → **update again** → re-read | The second save is idempotent and owned rows survive it |
| 5 | SPA shell | `get_bootstrap_guide(platform: "frontend")`, then the shell generator (`--no-auth` when there is no auth). React: no generator; `createRegira` and a hand-written shell per `react.examples` | `npm run dev` serves the shell. Vue: `index.html` has the `#modals` host, and a no-auth app reaches `AppStatus.Ready`. React (no `#modals` host or `AppStatus`): `useAuth().ready` turns true after `regira.start()` |
| 6 | Slices | One generator run per entity (`--rel`, `--owns` as needed); the generator registers each in `src/entities/index.ts`, or prints the step when it cannot. React: no generator; hand-written pages per entity over the hooks, per `react.examples`, same checkpoint | Every list, details view and selector renders against the live API |
| 7 | Prove it end to end | List, details, create, two consecutive updates, reopen, marked deletion, narrow viewport | Each passes in the browser, not just in tests |

**Generate before you write.** On Vue, the shell and every entity slice come from the generators (React has none:
follow `react.examples`); hand-authoring them is the exception, and reviewing a generated file is far cheaper than
reconstructing one.

## MCP server

A Regira MCP server is available at `https://mcp.regira.com/mcp`. It provides full knowledge of all Regira packages — including packages that are not yet installed locally.

**Use it for:**
- Discovering which packages to install before writing any code (`recommend_packages`, `search_packages`, `list_packages`)
- Reading full setup guides and code examples without running `dotnet build` first
- Any AI tool that supports MCP (Claude Desktop, VS Code, Cursor, Copilot)

**Configure once** in your AI tool, then use these tools roughly in this order:

Package arguments are forgiving: wherever a package is taken, `id`, `pkg` and `package` all resolve. The
search term is **not** — it is `query` on `search_packages` and `search_docs`, `pattern` on `get_example`,
`feature` on `recommend_packages`, and `task` (or `query`) on `how_to`. A wrong guess is dropped silently
rather than rejected: `get_example(query: "…")` searches for the empty string and reports no matches. Copy
the call form from this table.

| Tool | Call | Purpose |
|---|---|---|
| `get_bootstrap_guide` | `get_bootstrap_guide(heading: "toc")`, then `heading: "<one heading>"`; `platform: "frontend"` for the Vue guide | Start here. `heading` also takes a comma-separated list. |
| `recommend_packages` | `recommend_packages(feature: "shopping list API with QR codes")` | First-pass package suggestions from a feature description. `platform` is optional. |
| `search_packages` | `search_packages(query: "PDF generation")` | Refine package discovery when you already have keywords or a concrete use case. |
| `list_packages` | `list_packages(category: "entities")` | Browse the full package catalog when the fit is still broad or category-driven. |
| `get_package_card` | `get_package_card(id: "Regira.Entities")` | **Orient here before loading sections** — the 10-bullet must-know card per package; it often suffices for a task and tells you which section to drill into. |
| `get_package_toc` | `get_package_toc(id: "Regira.Entities")` | After picking a package, list the available documentation sections such as `instructions`, `examples`, `setup`, or `signatures`. |
| `get_section_toc` | `get_section_toc(id: "Regira.Entities", section: "entities.examples")` | After picking a section, list its headings before loading content. |
| `get_package` | `get_package(id: "Regira.Entities", section: "entities.examples", heading: "Order + OrderLine entities")` | Read the actual package guidance, optionally narrowed to one section or heading. `heading` takes a comma-separated list; supports `maxChars` and `page`. |
| `search_docs` | `search_docs(query: "soft delete", package: "Regira.Entities")` | **When you don't know where a topic lives** — searches every package's documentation at once and returns the matching headings with a snippet and the exact `get_package(...)` call to read each. Reach for this before guessing a section, and to confirm that something genuinely isn't documented. An unscoped search keeps at most 2 hits per package; raise `hitsPerPackage` (or pass `package`) when the answer is a third mention inside one guide. |
| `get_example` | `get_example(id: "Regira.Entities", pattern: "many-to-many join")` | Pull only the examples that match a topic once you know what you want to see. Use `section` to scope to `examples` or `instructions`. |
| `how_to` | `how_to(task: "seed data")`, or no argument to list recipes | Answer "how do I do X in code?" for common Regira Entities tasks — the registered service, a minimal snippet, and a doc pointer. |
| `list_types` | `list_types(id: "Regira.Entities", nameFilter: "EntityService")` | Optional branch: inspect the public API surface from the source map without loading docs. |
| `get_type` | `get_type(id: "Regira.Entities", typeName: "IEntityService")` | Optional branch: inspect one type and its member signatures in detail. |
| `get_license_status` | `get_license_status()` | When calls come back rate-limited unexpectedly, or to check when a key must be renewed: reports what the server made of your `X-License-Key` (customer, products, expiry, validity, applied limit). Works without a key and with an expired one. |

**Configuration snippets:**

Claude Code, GitHub Copilot in VS Code and Copilot CLI — one `.mcp.json` at your repo root serves all three:
```json
{ "mcpServers": { "regira": { "type": "http", "url": "https://mcp.regira.com/mcp" } } }
```
The `"type": "http"` line is required — Claude Code skips a `url` entry without it and does not know a `transport` key. Claude Code asks you to approve the project server the first time, or add it with `claude mcp add --transport http regira https://mcp.regira.com/mcp`. In VS Code, start the server when prompted (or through **MCP: List Servers**) and switch Copilot Chat to Agent mode. VS Code 1.140 deprecated `.vscode/mcp.json` (top key `servers`): it still reads that file, but only older versions need it.

Claude Desktop / claude.ai: Customize → Connectors → **+** → **Add custom connector** → name `regira`, URL `https://mcp.regira.com/mcp` (no config file). Every plan can add one, including Free, which is capped at a single custom connector.

Cursor: Settings → MCP Servers → add `https://mcp.regira.com/mcp`.

The local file-extraction system (`dotnet build` → `.regira/instructions/`) remains available as an offline fallback and for IDE-local use. Prefer MCP-based discovery for the initial "what should I install?" phase.

## Pre-flight checklist

Run this checklist before any code generation:

- [ ] **The app's `AGENTS.md`:** in an existing app, it was read first. A new app gets one, with `.mcp.json` and `CLAUDE.md`, once its template and packages are chosen (*The app's own AGENTS.md*)
- [ ] **If using Regira Entities or `Regira.Office.Clients`:** a license key is optional. Regira Entities limits nothing without one: in Production it logs a warning, elsewhere an information line. The hosted Office API rate-limits calls without a key. With keys, store them under `Regira:LicenseKeys` (user secrets or the environment, never a committed file) and call `services.UseRegira(configuration)` **before** any module setup calls (e.g. `UseEntities()`). A single key can cover multiple products; add more keys to the array to combine them.
- [ ] **If MCP is configured:** used `get_package_toc` to discover section keys, `get_section_toc` to list headings, and `get_package` (with `section=` and optional `heading=`) to read the relevant guides for each installed Regira module — no build step required
- [ ] **If MCP is not configured:** `dotnet restore` and `dotnet build` succeeded so installed Regira packages could extract their embedded `ai/*.md` files into `.regira/instructions/`, and that folder was checked for `*.instructions.md` files and relevant setup references at the solution root (a build of a single project extracts nothing — see *Default workflow* below)
- [ ] Primary guides relevant to the selected modules (`project.setup.md`, `shared.setup.md`, matching `*.instructions.md`) had their core sections read before writing application code in that area, and deep references were consulted on demand — following the **minimum viable read** in *Guide loading rules* below

Only proceed to project scaffolding, infrastructure changes, or domain code once all applicable checks are satisfied.

## Default workflow

Ask the user what they're building if it isn't already clear, then follow the **Code generation workflow** below. For an existing project, inspect current `*.csproj` files before choosing packages or scaffolding. Prefer project-local instructions over shared Regira guidance when both exist, and ask for feedback rather than guessing missing APIs or conventions.

Read module guides before writing code: if MCP is configured, call `get_package` for each installed Regira module; otherwise check `.regira/instructions/` for extracted guides. Regira packages that carry AI files embed them inside the NuGet package under `ai/`. Their bundled `.props` and `.targets` files copy those files into `.regira/instructions/` at the solution root (`$(SolutionDir)`) during a solution build; a build of a single project extracts nothing. Use `Regira.Setup` when the consumer needs local copies of `project.setup.md` and `shared.setup.md` through the package-extraction workflow.

## Guide loading rules

Use the narrowest relevant guidance instead of loading broad instruction sets up front.

Primary guides (`project.setup.md`, `shared.setup.md`, matching `*.instructions.md`) follow a **minimum viable read**: the package card first (often sufficient to orient), then the guide's core sections — decision material, workflow steps, and patterns — before generating code in that area. Troubleshooting tables and quick-reference sections exist for lookup: fetch a row when you have the symptom, not as pre-reading. Deep references (`*.setup.md`, `*.examples.md`, `*.signatures.md`, `*.namespaces.md`) should be consulted surgically by section/heading when the current task needs them; prefer `get_type` / installed `.d.ts` files over doc sections for exact signatures.

1. Never load the whole `ai/` folder when a narrower guide exists.
2. For project scaffolding or app-shape changes, load the project setup guide — `get_package(id: "Regira.Setup", section: "project.setup")` (or `.regira/instructions/project.setup.md` locally).
3. For shared setup concerns reused across modules, load `shared.setup.md`.
4. For module-specific work, load the matching `*.instructions.md` guide before writing code.
5. Load deep references such as `*.setup.md`, `*.examples.md`, `*.signatures.md`, and `*.namespaces.md` only when the current task needs them.
6. When details are missing, do not guess syntax or signatures. Stop, describe the gap, and ask the user for confirmation.

## Project template selection

Pick a `projectTemplate` as the starting point before selecting modules when the user is creating a new project or requesting major scaffolding changes. The table maps common shapes to their nearest template; mix elements from several templates, or deviate, when the app's requirements call for it.

| Requirement | `projectTemplate` |
|-------------|-------------------|
| Script, batch job, or CLI utility | `ConsoleWithLogging` |
| Standard hosted API, Minimal API and Controllers, no auth | `BasicApi` |
| Standard hosted API (IIS / Azure / Docker) **with** auth — incl. an authenticated Entities API | `BasicApi` + the auth registrations from `SelfHostingApiWithAuth` |
| Lightweight self-hosted internal API, no auth | `SelfHostingApi` |
| Must be deployable as a Windows Service | `SelfHostingApi` |
| Self-hosted API protected by API key and/or JWT Bearer | `SelfHostingApiWithAuth` |
| Self-hosted, controller-based routing with enforced authorization | `SelfHostingApiWithAuth` |
| Minimal API endpoints with authentication | `BasicApi` (self-hosted: `SelfHostingApi`) + the auth registrations from `SelfHostingApiWithAuth`, `AddAuthorization()` and `.RequireAuthorization()` on the mapped endpoints (project.setup → Template 2) |
| Users sign in with a work Microsoft account (Entra ID), or any OpenID Connect provider | `SelfHostingApiWithAuth` + `AddEntraIdSignIn` / `AddOidcAuthentication` |
| API called with tokens Entra ID (or Auth0 / Keycloak / Okta) issued | `SelfHostingApiWithAuth` + `AddEntraIdBearer` / `AddBearerAuthentication` |
| Browser session rather than a bearer token (server-rendered, Blazor Server, same-site SPA) | `SelfHostingApiWithAuth` + `AddCookieAuthentication` |

`SelfHostingApiWithAuth` is the usual starting point for an authenticated app — the scheme is a registration choice
on top of it, so every scheme fits the same scaffold. Read `Regira.Security` → `security.instructions` →
*Choosing a scheme* before wiring one.
Role-gated features (admin screens, approval workflows) follow *Roles end-to-end: Identity → JWT → SPA* in the same
guide (`how_to` key `roles-end-to-end`) — the default Identity wiring emits **no** role claims.

For a new project, start from the nearest template before creating files. For an existing project, infer the nearest
matching template from the current app structure and stay consistent with it. Note a deliberate deviation briefly so
a reviewer can follow the choice.

## You are the .NET expert

These guides cover **Regira-specific** behavior only. General .NET / EF Core / C# correctness is assumed
knowledge and is not re-explained here — own it before the first build, including:

- **C# name resolution** (e.g. a type name colliding with a namespace segment).
- **NuGet version selection** — confirm a version exists; never guess a patch number. Pin from a module's known-good list (e.g. `Regira.Entities` → `entities.setup`) rather than inventing one.
- **Package vulnerability hygiene** — `dotnet list package --vulnerable --include-transitive`.
- **EF Core provider major ↔ TFM alignment** — a mismatch builds clean but fails on the first query.

## Setup baseline

Keep setup aligned with the selected `projectTemplate`. This file must remain enough for the normal one-file consumer flow even when no extracted local guides exist yet.

- Target **.NET 10**, the LTS, and the latest C# features unless the consumer project already targets something else. Regira also ships `net11.0` builds: an app on .NET 11 adds every `Microsoft.AspNetCore.*` and `Microsoft.EntityFrameworkCore.*` package, and its EF Core provider, with major 11.
- When adding a NuGet package, install the latest stable version rather than pinning an older one — outdated versions may carry known vulnerabilities (e.g. avoid `Microsoft.EntityFrameworkCore.Sqlite` 10.0.0; use the latest patched release). After restoring, run `dotnet list package --vulnerable --include-transitive` and upgrade any flagged package to a patched version. The one exception is a dependency whose newer majors need a commercial licence the app has no key for: MediatR 13 and later do, so such an app pins MediatR 12.5.0, the last Apache-2.0 release.
- Keep `Program.cs` thin and move service registration or middleware setup into extension methods.
- Prefer `Microsoft.Extensions.DependencyInjection` and depend on abstractions instead of concrete implementations.
- Use file-scoped namespaces.
- By default, put one top-level type in each file, named after it, and split a guide example that shows several types in one code block. Be pragmatic about small types that always change together, but weigh review, merge conflicts between developers or agents, and growth (`entities.setup` → *Project Structure*).
- Prefer meaningful generic type names such as `TEntity`, `TKey`, and `TDto`, matching the Regira API's own generic parameters.
- For standard Web APIs, OpenAPI plus Scalar is the default API surface: use `app.MapOpenApi()` plus `app.MapScalarApiReference()`, and do not add `Swashbuckle.AspNetCore` or call `UseSwaggerUI()` on the standard Regira API path. Add Swagger only when the user explicitly requests it.
- Ask for feedback instead of guessing missing APIs, namespaces, signatures, or project-specific conventions.

Template consequences:

- `ConsoleWithLogging`: use a host-based console or CLI setup with configuration and structured logging.
- `BasicApi`: use an ASP.NET Core Web API baseline without authentication unless the user explicitly asks for auth.
- `SelfHostingApi`: use a self-hosted internal API baseline and keep it compatible with Windows Service deployment when requested.
- `SelfHostingApiWithAuth`: use self-hosted API scaffolding with API key and/or JWT Bearer authentication, and keep application endpoints protected by default.

## Code generation workflow

1. Choose or confirm the `projectTemplate`.
2. Choose the smallest Regira module set that covers the user's request.
3. Add the matching packages.
4. Inspect existing `PackageReference` items when the installed Regira package set is part of the decision.
5. Read the guidance for each installed Regira module — cheapest first: if MCP is configured, orient with `get_package_card` (often enough on its own), then `get_package_toc` to list section keys, `get_section_toc` to inspect headings, and `get_package` with `section=` / `heading=` to fetch targeted content without loading unnecessary context. Use `list_types` / `get_type` (or local sources/`.d.ts` when installed) to check API surface instead of loading doc-heavy sections. Otherwise run `dotnet restore` and `dotnet build` to extract embedded `ai/*.md` files into `.regira/instructions/`.
6. Before generating entity models, services, controllers, DI registrations, or infrastructure code, read the applicable primary guides (`*.instructions.md`, `project.setup.md`, `shared.setup.md`) following the **minimum viable read** in *Guide loading rules* — either via MCP or from `.regira/instructions/`. Skipping the relevant primary guides is a workflow violation.
7. If guides are unavailable both via MCP and locally, verify the restore/build succeeded, then continue with the setup baseline and package routing table in this file.
8. Generate code that stays consistent with the selected `projectTemplate`, installed Regira packages, any extracted local guides, and local project conventions.
9. Write the app's `AGENTS.md`, `.mcp.json` and `CLAUDE.md` (*The app's own AGENTS.md* below), and update `AGENTS.md` whenever a decision it records changes.

## The app's own AGENTS.md

An app keeps its own decisions in `AGENTS.md` at its repository root. A later session, another agent or a developer
then starts from what this app chose instead of rediscovering it. Write it when you create the app, once its template
and packages are chosen, with two small files beside it:

- `.mcp.json`, holding the Regira server from *MCP server* above (and any other server the app uses).
- `CLAUDE.md`, holding the single line `@AGENTS.md`, so Claude Code reads the same file. Codex, Copilot and Cursor read
  `AGENTS.md` itself.

Write it by these rules:

- **Facts and pointers, not copies.** Record what the app decided and the guide that explains it. Guide text copied
  into it goes stale with the next package upgrade, and then contradicts the MCP.
- **Short:** under about 100 lines, since every session loads it.
- **No secrets:** name the user-secrets keys, never their values.
- **Current:** update it in the same change as anything its last section lists.
- **True when written:** write it after the README, then check each fact against the code before you finish: the ports
  against `launchSettings.json` and `vite.config.ts`, the counts against the start-up registrations line, the layout against
  the folders that hold code (the front end's `src/` included), the secrets against every configuration key the code
  reads for a password, key or connection string, *no exceptions* against the files that declare more than one
  top-level type, and the deviations against the README's: every one the README declares, and every option changed
  from a guide default.
- **Read first in an existing app.** Its decisions are the app's declared conventions and take precedence over this
  guide's defaults. Where one contradicts a package's actual API, correct the file.
- **This guide is not that file.** Where this guide was copied in as the repository's `AGENTS.md` (no MCP), move it to
  `.regira/bootstrap.md` and write the app's own in its place.

The template; leave out the lines that do not apply:

```markdown
# <App name>

<What the app does and for whom, in one or two sentences.>

## Run

- API: `dotnet run --project <path>`, http://localhost:<port>. Front-end: `npm run dev` in `<folder>`, http://localhost:<port>.
- Services: <each Docker container, with its name and port> | none.
- Data: <the database, how seeding runs and how to reset it>.

## Regira

- Guides: the Regira MCP in `.mcp.json` (without it, `.regira/bootstrap.md` and `.regira/instructions/`). Start with
  `get_bootstrap_guide(heading: "toc")` (`platform: "frontend"` for the SPA), and look a type up with `get_type`
  instead of guessing it.
- Packages, all on Regira <version>:
  - `<package>`: <what the app uses it for>
- Entities: <n> simple and <n> complex registrations; license key <none | the user secret `Regira:LicenseKeys:0`>.
- Front-end: `@regira/modules` <version>; <Vue: slices from `scaffold.mjs` under `src/entities/`; ejected components:
  <list> | none | React on `@regira/modules/react`: where the pages and services live>.

## Layout

- <Single project | Layered solution> (`entities.setup` → *Project Structure*).
- One type per file, named after it, in the API; <the grouping this app allows | no exceptions>. Front-end: <its file
  grouping, such as a service file that holds its API shapes>.
- <Each folder beyond `Entities/`, and what it holds.>

## Conventions

- The bootstrap's setup baseline applies. Deviations from it and from the guides' recommended patterns (a pattern
  replaced, a pipeline bypassed, a stand-in production must replace, such as a logging mail sender), each with its
  reason: <list> | none.

## Secrets

- User secrets of `<project>`: <key names>. Never a value in a file in the repository.

## Before a change is done

- `dotnet build <solution>`, `dotnet list package --vulnerable --include-transitive`, <tests>, and `npm run build`
  (`vue-tsc`, or `tsc -b` for React) in `<folder>`.
- This file still matches the code: the ports, the registration counts, the files that hold more than one type, and
  every deviation the README declares or default the code changes.

## Keep this file current

Update this file in the same change when the app moves to the layered solution, adds a host or a second `DbContext`,
adds, removes or upgrades a Regira package, or adds a service, a port, a secret or a deviation.
```

## Regira package routing

When the consumer project already contains Regira packages, inspect the project's `PackageReference` items and map them back to the nearest module family before generating code. Use the `Guidance` column to decide whether to load a dedicated guide first or rely on this file plus general project conventions. When a dedicated guide names a default or recommendation, that package is labeled directly in the table.

| Installed package pattern | Module or family | Guidance | Use when | Main packages and defaults |
|---------------------------|------------------|----------|----------|----------------------------|
| `Regira.Entities*` | `Entities` | Dedicated module guides | CRUD APIs, entity services, DTO mapping, EF Core repositories, and generated endpoints | `Regira.Entities`, `Regira.Entities.DependencyInjection`, `Regira.Entities.Mapping.Mapster` (default mapping), `Regira.Entities.Mapping.AutoMapper`, `Regira.Entities.Validation.FluentValidation` (FluentValidation rules as entity validators), `Regira.Entities.Mediator` (entity requests sent from a host without `Regira.Entities.Web`, such as a worker), `Regira.Entities.EFcore`, `Regira.Entities.Web` |
| `Regira.IO.Storage*` | `IO.Storage` | Dedicated module guides | File storage, uploads, Azure Blob, SFTP, ZIP, or SimpleTCP file transfer | `Regira.IO.Storage`, `Regira.IO.Storage.Azure`, `Regira.IO.Storage.SSH`, `Regira.IO.Storage.GitHub`, `Regira.IO.Storage.SimpleTCP` |
| `Regira.IO.Compression.SharpZipLib` | `IO.Compression` | The `IO.Storage` guide, § `ZipManager` (`io.storage.instructions`, shipped with `Regira.IO.Storage` — read it over MCP when only this package is installed) | ZIP archive creation and extraction, especially password-protected ZIP files, and unzipping an archive from an untrusted source (`MaxUnzippedSize`) | `Regira.IO.Compression.SharpZipLib` |
| `Regira.Office` | `Office` | Dedicated family overview | Office family overview or when the user still needs to choose between PDF, Excel, Word, Mail, OCR, and related submodules | `Regira.Office` |
| `Regira.Office.Clients` | `Office.Clients` | No dedicated family guide | HTTP client extensions for consuming Regira Office services remotely | `Regira.Office.Clients` |
| `Regira.Office.PDF*` | `Office.PDF` | Dedicated module guides | HTML or Office documents to PDF, PDF operations, printing | `Regira.Office.PDF.MsPlaywright` (preferred for HTML to PDF; headless Chromium on any OS, installed on first use), `Regira.Office.PDF.Gotenberg` (HTML to PDF in container setups; Chromium in a Gotenberg server, none in the application), `Regira.Office.PDF.PdfPig` (preferred for PDF operations; cross-platform, no licence), `Regira.Office.PDF.Spire` (preferred when print and PDF ops are both needed), `Regira.Office.PDF.MiniPdf` (Word, Excel and PowerPoint to PDF in-process, no licence or server); also `Regira.Office.PDF.Puppeteer`, `Regira.Office.PDF.SelectPdf` (Windows, five pages on the free edition), `Regira.Office.PDF.PDFtoPrinter`, `Regira.Office.PDF.PockyBum522`, `Regira.Office.PDF.DocNET` (deprecated; unmaintained Docnet.Core with a 2022 PDFium) |
| `Regira.Office.Excel*` | `Office.Excel` | Dedicated module guides | Excel read and write | `Regira.Office.Excel.MiniExcel` (preferred), `Regira.Office.Excel.ClosedXML`, `Regira.Office.Excel.EPPlus` (deprecated; legacy EPPlus 4, Windows), `Regira.Office.Excel.NpoiMapper` (NPOI pinned to 2.7.2) |
| `Regira.Office.Word*` | `Office.Word` | Dedicated module guides | Word document generation | `Regira.Office.Word.Spire` (preferred; no size cap on a Spire.Doc licence), `Regira.Office.Word.Syncfusion` (licence key, no size cap), `Regira.Office.Word.Aspose` (licence, loads ODT and writes EPUB), `Regira.Office.Word.Mini`, `Regira.Office.Word.Gotenberg` (PDF and page images through a Gotenberg server) |
| `Regira.Office.Mail.*` | `Office.Mail` | Dedicated module guides | Email sending, mail DTOs for HTTP endpoints, or reading `.msg` and `.eml` files | `Regira.Office.Mail.SendGrid`, `Regira.Office.Mail.MailGun`, `Regira.Office.Mail.MailKit` (any SMTP server — a relay, Microsoft 365, a local Mailpit — with no mail-API account), `Regira.Office.Mail.Web`, `Regira.Office.Mail.MSGReader` |
| `Regira.Office.Csv*` | `Office.CSV` | Dedicated module guides | CSV read and write | `Regira.Office.Csv.CsvHelper` |
| `Regira.Office.Barcodes*` | `Office.Barcodes` | Dedicated module guides | Barcode or QR code generation | `Regira.Office.Barcodes.ZXing` (preferred), `Regira.Office.Barcodes.Spire`, `Regira.Office.Barcodes.QRCoder`, `Regira.Office.Barcodes.UziGranot` |
| `Regira.Office.OCR*` | `Office.OCR` | Dedicated module guides | OCR text extraction | `Regira.Office.OCR.Tesseract`, `Regira.Office.OCR.PaddleOCR` |
| `Regira.Office.VCards*` | `Office.VCards` | Dedicated module guides | vCard contact files | `Regira.Office.VCards.FolkerKinzel` |
| `Regira.Media*`, `Regira.Drawing.*` | `Media` | Dedicated module guides | Image processing, resize, crop, rotate, FFmpeg workflows | `Regira.Media`, `Regira.Drawing.SkiaSharp` (preferred image backend), `Regira.Drawing.GDI`, `Regira.Media.FFMpeg` |
| `Regira.Printing.GDI` | `Printing` | No dedicated family guide | GDI-based document printing utilities on Windows | `Regira.Printing.GDI` |
| `Regira.Security*` | `Security` | Dedicated module guides | Hashing, cryptography, and every authentication scheme — self-issued JWT (+ refresh tokens), API keys, cookie sessions, Microsoft Entra ID, OpenID Connect sign-in, multi-scheme selection | `Regira.Security`, `Regira.Security.Hashing.BCryptNet` (preferred for passwords), `Regira.Security.Authentication`, `Regira.Security.Authentication.Web` |
| `Regira.Web*` | `Web` | Dedicated module guides | Razor rendering, middleware, visit/page-view analytics, and optional Swagger/OpenAPI auth helpers | `Regira.Web`, `Regira.Web.Analytics`, `Regira.Web.Analytics.GeoIP2`, `Regira.Web.HTML.RazorEngineCore`, `Regira.Web.HTML.RazorLight` (Razor template text rendered at runtime, e.g. templates stored in a database), `Regira.Web.HTML.RazorComponents` (`.razor` templates that ship with the app: checked at build time, no runtime compiler), `Regira.Web.Swagger` |
| `Regira.System*` | `System` | Dedicated module guides | Windows Service hosting, background tasks, scheduled and deferred jobs (run now, once at a time, or on a cron schedule), and `.csproj` project tooling | `Regira.System`, `Regira.System.Hosting` (includes the in-memory job scheduler: development, tests, a single node), `Regira.System.Projects`, `Regira.System.Scheduling.Quartz` (jobs that survive a restart or run on several nodes, on Quartz.NET 4; `net10.0` and later), `Regira.System.Scheduling.Hangfire` (the same on Hangfire, also on `net8.0`; its Hangfire.Core dependency is LGPL-3.0) |
| `Regira.Invoicing*` | `Invoicing` | Dedicated module guides | Invoice models, UBL, Peppol, accounting integration, and AP gateway transmission | `Regira.Invoicing`, `Regira.Invoicing.Billit`, `Regira.Invoicing.UblSharp`, `Regira.Invoicing.ViaAdValvas` |
| `Regira.Payments*` | `Payments` | Dedicated module guides | Payment providers, payment links, webhooks | `Regira.Payments`, `Regira.Payments.Mollie`, `Regira.Payments.Pom` |
| `Regira.TreeList` | `TreeList` | Dedicated module guides | Hierarchical tree structures | `Regira.TreeList` |
| `Regira.Common` | `Common` | No dedicated family guide | Shared abstractions, utilities, normalizing helpers, base contracts | `Regira.Common` |
| `Regira.Caching.Runtime` | `Caching` | No dedicated family guide | Runtime caching on top of the common abstractions | `Regira.Caching.Runtime` |
| `Regira.DAL.EFcore` | `DAL.EFcore` | No dedicated family guide | EF Core extensions and repository utilities | `Regira.DAL.EFcore` |
| `Regira.DAL.MongoDB` | `DAL.MongoDB` | No dedicated family guide | MongoDB connectivity and backup or restore workflows. A filter or sort names a field as the serializer stores it: camelCase with `Regira.Serializing.Newtonsoft` | `Regira.DAL.MongoDB` |
| `Regira.DAL.MySQL*` | `DAL.MySQL` | No dedicated family guide | MySQL or MariaDB connectivity and backup workflows | `Regira.DAL.MySQL`, `Regira.DAL.MySQL.MySqlBackup` |
| `Regira.DAL.PostgreSQL` | `DAL.PostgreSQL` | No dedicated family guide | PostgreSQL backup and restore (`pg_dump` / `pg_restore`). Not needed for EF Core: use `Npgsql.EntityFrameworkCore.PostgreSQL` | `Regira.DAL.PostgreSQL` |
| `Regira.DAL.SqlServer` | `DAL.SqlServer` | No dedicated family guide | SQL Server backup and restore (native `.bak`) | `Regira.DAL.SqlServer` |
| `Regira.Globalization.LibPhoneNumber` | `Globalization` | No dedicated family guide | Phone number parsing and formatting | `Regira.Globalization.LibPhoneNumber` |
| `Regira.Licensing` | `Licensing` | No dedicated family guide | License key registration and offline validation — `UseRegira(configuration)` or `UseRegira(licenseKey)` before any module setup calls (see the pre-flight checklist) | `Regira.Licensing` |
| `Regira.Setup` | `Setup` | Shared setup guides | Shared project-template and setup-guide extraction for local AI guidance | `Regira.Setup` |
| `Regira.Serializing.Newtonsoft` | `Serializing` | No dedicated family guide | Newtonsoft.Json-based serialization | `Regira.Serializing.Newtonsoft` |

For Web APIs, the default API surface is OpenAPI plus Scalar — see the setup baseline above.

Use `Office` for the family overview or shared Office conventions. Add one or more concrete `Office.*` modules when the requested capability is already clear.

Modules with multiple provider packages, such as `Office.PDF` or `Office.Excel`, require a deliberate provider choice. Do not guess when the requested behavior is still ambiguous.

## Front-end (Vue 3 SPA) routing

Regira's browser front-end is a separate **npm / TypeScript** family published from the `Regira-Modules`
repo (ids like `regira_modules.vue.entities`) — not the .NET packages above. For a **Vue 3 SPA / admin
UI / CRUD client**, load the **front-end consumer bootstrap** and follow its reading order:
`get_bootstrap_guide(platform: "frontend")` — the same guide as `get_package id="regira_modules" section="frontend.bootstrap"`
(or `list_packages category="vue"`). A React 19 SPA skips that guide: read
`get_package(id: "regira_modules.react", section: "react.instructions")`, then its `react.examples` and the
`regira_modules.core` `core.examples` (no scaffold, no UI kit; `theme.css` styles the class contract).

The front-end **default is a full, scalable SPA** using the complete `regira` package (full plugin
stack + per-entity slice + app shell); only build a headless/lean/demo variant when the user explicitly asks
— see the front-end bootstrap for details.

## Optional local cache

When the MCP is configured, guides are fetched on-demand via `get_package` and no local extraction is needed. The `.regira/instructions/` folder is then a convenience cache — useful for offline work or IDE-local reading — not a prerequisite for the AI workflow.

If the MCP is not configured or unavailable:
- `.regira/instructions/*.md` provides shared setup and module-specific guidance. Installed Regira packages that ship AI files extract them there from their packaged `ai/` content on build via their package props and targets.
- `Regira.Setup` can be installed when the consumer needs `project.setup.md` and `shared.setup.md` extracted locally through the package-based guide flow.

## Following conventions

Follow the prescribed conventions by default; deviate deliberately, not by defaulting to a remembered pattern, and declare any **intended deviations** and why. This applies especially to the **Serilog template** (`project.setup` → *Logging*) and the **project layout** — per-entity folders in a single project, or the layered solution once its triggers apply — described in one place only: `entities.setup` → *Project Structure*.

Where no module guide covers the topic, fall back to the setup baseline above for framework, namespace, and web-API defaults, and to the project's own conventions for everything else.

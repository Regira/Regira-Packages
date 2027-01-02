# Regira Packages

[![NuGet](https://img.shields.io/nuget/v/Regira.Entities?logo=nuget&label=nuget)](https://www.nuget.org/packages?q=Regira.)
[![Downloads](https://img.shields.io/nuget/dt/Regira.Entities?label=downloads)](https://www.nuget.org/packages/Regira.Entities)
[![License](https://img.shields.io/badge/license-Apache--2.0%20%2B%20commercial-green)](licensing.md)
[![Docs](https://img.shields.io/badge/docs-regira.github.io-blue)](https://regira.github.io/Regira-Packages/)
[![MCP server](https://img.shields.io/badge/MCP-mcp.regira.com-8A2BE2)](https://mcp.regira.com/mcp)

This is the **public, source-available** repository for the Regira NuGet packages, published on [nuget.org](https://www.nuget.org/profiles/regira-bbv). Most packages are [Apache-2.0](LICENSE); the seven Regira Entities packages ship the [Regira Commercial License](legal/REGIRA-COMMERCIAL-LICENSE.md), free under the Community terms — see [Licensing](#licensing). Homepage: [regira.com](https://regira.com) · Documentation: [regira.github.io/Regira-Packages](https://regira.github.io/Regira-Packages/).

Regira is a collection of .NET libraries providing unified abstractions for common application concerns. All packages follow the same pattern: a shared interface in a `Common.*` project, with one or more backend implementations as separate packages. This repository supersedes the former private Regira-Codebase: public history starts at the 6.0.0 release (2026-08-05), but the libraries were extracted from a longer-running private codebase that powers production systems such as the [live demos](#samples--demos) below.

---

## Core

| Module | Description |
|--------|-------------|
| [Common](src/Common) | Shared foundation — IO abstractions, utilities, normalizing, caching, serializing, DAL contracts |
| [Entities](src/Common.Entities) | Generic entity library for CRUD, filtering, sorting, and EF Core integration |
| [IO.Storage](src/Common.IO.Storage) | Unified file storage — local, Azure Blob, SFTP, GitHub, ZIP |

---

## DAL

| Module | Description |
|--------|-------------|
| [EF Core](src/DAL.EFcore) | Entity Framework Core extensions and utilities |
| [MongoDB](src/DAL.MongoDB) | MongoDB connectivity and backup/restore |
| [MySQL](src/DAL.MySQL) | MySQL/MariaDB connectivity and backup/restore |
| [PostgreSQL](src/DAL.PostgreSQL) | PostgreSQL backup/restore (pg_dump / pg_restore) |
| [SQL Server](src/DAL.SqlServer) | SQL Server backup/restore |

---

## Media

| Module | Description |
|--------|-------------|
| [Media](src/Common.Media) | Image processing, format conversion, and layer composition |
| [Video](src/Common.Media/docs/video.md) | Video compression and snapshot extraction via FFMpeg |

---

## Office

| Module | Description |
|--------|-------------|
| [Office (overview)](src/Common.Office) | All Office submodule index |
| [Barcodes](src/Common.Office/docs/barcodes) | Barcode and QR code generation and scanning |
| [CSV](src/Common.Office/docs/csv) | CSV reading and writing |
| [Excel](src/Common.Office/docs/excel) | Excel workbook reading and writing |
| [Mail](src/Common.Office/docs/mail) | Email sending via SendGrid, Mailgun and any SMTP server (MailKit), `.msg`/`.eml` reading, and mail DTOs for HTTP endpoints |
| [OCR](src/Common.Office/docs/ocr) | Optical character recognition |
| [PDF](src/Common.Office/docs/pdf) | HTML→PDF, Word/Excel/PowerPoint→PDF, PDF operations, and printing |
| [VCards](src/Common.Office/docs/vcards) | vCard contact file reading and writing |
| [Word](src/Common.Office/docs/word) | Word document creation, conversion, merge, and extraction |

---

## Infrastructure

| Module | Description |
|--------|-------------|
| [Security](src/Common.Security) | Encryption, hashing, and authentication — JWT with refresh tokens, API keys, cookies, Entra ID, and OpenID Connect |
| [Serializing](src/Serializing.Newtonsoft) | JSON serialization via Newtonsoft.Json |
| [System](src/Common.System) | Process management, scheduling, and system utilities |

---

## Web

| Module | Description |
|--------|-------------|
| [Web / HTML](src/Common.Web) | Razor template rendering, middleware, and Swagger |
| [Web / Analytics](src/Web.Analytics) | Abstract visitor analytics — pluggable capture, enrichment, and storage hooks |
| [Web / Analytics.GeoIP2](src/Web.Analytics.GeoIP2) | Country/city enrichment for the analytics from a local MaxMind GeoIP2/GeoLite2 database |

---

## Utilities

| Module | Description |
|--------|-------------|
| [Globalization](src/Globalization.LibPhoneNumber) | Phone number parsing and formatting via libphonenumber |
| [Invoicing](src/Common.Invoicing) | Invoice models and structured number parsing |
| [Payments](src/Common.Payments) | Payment abstractions and structured reference numbers |
| [TreeList](src/TreeList) | Generic hierarchical tree structures with navigation extension methods |

---

## Install

It's just NuGet — every package installs straight from nuget.org, no custom feed:

```sh
dotnet add package Regira.Entities.Web      # entity CRUD/REST over EF Core
dotnet add package Regira.IO.Storage        # unified file storage
dotnet add package Regira.Office            # PDF/Excel/Word/mail contracts
```

All packages target `net8.0`, `net10.0` and `net11.0`, except `Regira.System.Scheduling.Quartz`, which targets `net10.0` and `net11.0` as Quartz 4 does. On `net8.0`, the Microsoft packages a build depends on (ASP.NET Core 8, EF Core 9) are past their end of support, and 7.0 no longer targets it: move such an app to `net10.0` first. See [docs/quickstart.md](docs/quickstart.md) for an end-to-end first project.

---

## Using Regira in your project

AI assistance for Regira centers on a hosted MCP server. **Connecting it is usually all you need** — the agent can both discover packages and fetch the bootstrap guidance, without installing anything first.

It's also lighter on tokens: the agent pulls only the guidance relevant to the task on demand, instead of loading full instruction files into its context window up front.

The agent writes one file of its own: an `AGENTS.md` at the app's root that records what it decided for this app (its packages, layout, conventions and deviations), with a `.mcp.json` for the Regira server and a one-line `CLAUDE.md` beside it. Later sessions, other agents and developers start from that file and keep it current.

Two optional layers add repo-local context when you want it:

- **Bootstrap file** — a copy of the bootstrap guide gives the agent the setup workflow even when the MCP server isn't connected.
- **Per-package guides** — guide files extracted locally on `dotnet build` give the agent detailed implementation instructions for the packages you've installed.

### Connect the MCP server (recommended)

The hosted server lives at `https://mcp.regira.com/mcp`. No key or sign-up is needed. Pick your client:

| Client | How to connect | Notes |
|--------|----------------|-------|
| Claude Code (CLI / VS Code extension) | `claude mcp add --transport http regira https://mcp.regira.com/mcp` — or commit the `.mcp.json` below at the repo root | The first time, Claude Code asks you to approve the project server (or run `/mcp`). `claude mcp list` shows whether it is connected. |
| Claude Desktop / claude.ai | Customize → Connectors → **+** → **Add custom connector** → name `regira`, URL `https://mcp.regira.com/mcp` | No config file (`claude_desktop_config.json` only takes local servers). Every plan can add one; Free is capped at a single custom connector. |
| GitHub Copilot (VS Code, Copilot CLI) | The same `.mcp.json` below at the repo root | Start the server when VS Code prompts (or through **MCP: List Servers**), then switch Copilot Chat to **Agent mode**. VS Code 1.140 deprecated `.vscode/mcp.json` (top key `servers`): it still reads that file, but only older versions need it. |
| Cursor | Settings → MCP Servers → Add server → paste `https://mcp.regira.com/mcp` | — |

```json
{
  "mcpServers": {
    "regira": {
      "type": "http",
      "url": "https://mcp.regira.com/mcp"
    }
  }
}
```

> The `"type": "http"` line is required — Claude Code and VS Code skip a `url` entry without it, and neither knows a `transport` key.

**First prompt.** Describe the app and let the agent follow the bootstrap guide: *"Scaffold a Regira Entities API for a shopping list with categories and articles — start from the Regira MCP server's bootstrap guide."* The agent calls `get_bootstrap_guide` first and works through the golden path's checkpoints.

**What to expect.** A back-end API takes roughly 15–45 minutes and 20–25 MCP calls; adding the Vue SPA about doubles that. Most of the budget goes to documentation reads rather than code — that is by design, so the agent doesn't guess signatures.

#### Available tools

| Tool | What it does |
|------|-------------|
| `get_bootstrap_guide` | Consumer project setup guide (project template, DI, workflow) |
| `list_packages` | Browse all packages, optionally filtered by category |
| `search_packages` | Keyword/use-case search, returns ranked results |
| `search_docs` | Full-text search over every package's documentation content — returns ranked `(package, section, heading)` hits with a snippet and the `get_package(...)` call to read each. Optional `package` scope and `limit` |
| `recommend_packages` | Describe a feature, get package suggestions (optional `platform`: `backend`/`frontend`) |
| `get_package_card` | Compact "must-know in 10 bullets" index card for one package — the fastest orientation before drilling in |
| `get_package` | Full docs and setup instructions for one package. Optional `section` key and `heading` narrow the response; `maxChars`/`page` paginate |
| `get_package_toc` | List the documentation section keys available for a package |
| `get_section_toc` | List the headings within a specific section file, before fetching one with `get_package heading=<text>` |
| `get_example` | Search for code examples by topic keyword within a specific package — returns only matching sections, saving context. Accepts an optional `section` parameter (e.g. `examples`, `instructions`) to narrow the search. |
| `list_types` | List public types from a package source map, with optional namespace / kind / name filters |
| `get_type` | Source-map details for a type (namespace, kind, inheritance, members); searches sibling packages automatically |
| `how_to` | Task-oriented "how do I do X in code?" recipes for common Regira Entities tasks (attachments, seeding, back-dating, service resolution) |

### Optional — Commit a bootstrap file

If you're not connecting the MCP server, copy [ai/AGENTS.md](ai/AGENTS.md) into your application repository as `.regira/bootstrap.md`. This gives the agent the full Regira project setup workflow: NuGet configuration, project templates, and which packages to install for common scenarios. In a new, empty folder you can copy it to the root as `AGENTS.md` instead, so the agent loads it on its own: it moves the copy to `.regira/bootstrap.md` when it writes the app's own `AGENTS.md`.

This works for both a new empty folder and an existing application that needs extra Regira features. With the MCP server connected, the agent retrieves this same guide via `get_bootstrap_guide`, so copying the file is unnecessary.

### Optional — Per-package guides (post-install)

AI guides are first-class artifacts embedded inside NuGet packages under `ai/`. Most guide-carrying packages also ship a `build/*.targets` file; when such a package is installed and you run `dotnet build`, that `.targets` file copies its guide files into `.regira/instructions/` at the solution root. (A few packages pack guides without a local-extraction `.targets` file — those guides are served via the MCP server only — and `Regira.Entities` extracts seven of its nine packed guides.) The agent therefore sees only the guides relevant to the packages actually installed — detailed implementation instructions, code examples, and API signatures — not the full Regira source tree.

Install `Regira.Setup` to also extract the shared setup guides `project.setup.md` and `shared.setup.md`. Individual module packages extract their own guides the same way.

---

## Samples & demos

- **[Regira-Samples](https://github.com/Regira/Regira-Samples)** — three self-contained ASP.NET Core sample APIs built on Regira Entities, generated end-to-end with the MCP server.
- **Runnable in this repo** — [`tests/Entities.TestApi`](tests/Entities.TestApi) is a complete Entities Web API (Sqlite, attachments, OpenAPI): `dotnet run --project tests/Entities.TestApi`, then browse `/scalar` for the Scalar UI.
- **Live demos** — [Fleet Manager](https://fleet-demo.regira.com/) and [PIM Manager](https://pim.regira.com/manager/) run on these packages, demo logins included. Sources: [Regira/RegiraFleet-Backend](https://github.com/Regira/RegiraFleet-Backend), [Regira/Regira-PIM-Backend](https://github.com/Regira/Regira-PIM-Backend).

---

## Licensing

At a glance:

| Packages | License | Key needed? |
|----------|---------|-------------|
| Everything except the seven below, `Regira.Licensing` and `Regira.Office.Clients` included | [Apache-2.0](LICENSE) | Never |
| `Regira.Entities.EFcore`, `Regira.Entities.DependencyInjection`, `Regira.Entities.Web`, `Regira.Entities.Mediator`, `Regira.Entities.Mapping.Mapster`, `Regira.Entities.Mapping.AutoMapper`, `Regira.Entities.Validation.FluentValidation` | [Regira Commercial](legal/REGIRA-COMMERCIAL-LICENSE.md) — free under the Community terms | Optional; it tells Production that its use is licensed |

Who qualifies for Community, what each key state logs, the health check and which releases a key covers: [licensing.md](licensing.md).

Nothing is limited at runtime: a license never stops an application. Regira Entities reads an optional key at startup, fully offline from an RSA-signed token, and logs the license state; in Production, a missing key or one that does not cover the release is a warning. Keys and plans: [regira.com/licensing](https://regira.com/licensing).

Register each license **once**, before the corresponding module setup. A single key can cover multiple products.

### From configuration

Reads keys from `Regira:LicenseKeys`, ignoring blanks:

```csharp
services.UseRegira(configuration);
```

```json
{
  "Regira": {
    "LicenseKeys": [
      "<your-license-key>"
    ]
  }
}
```

### Explicit keys

Pass one or more keys directly:

```csharp
services.UseRegira(licenseKey);
```

When several keys are registered, Regira Entities uses one that covers the running release, preferring a Commercial key, then a Community key, then the latest expiry date.


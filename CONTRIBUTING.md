# Contributing

Thanks for your interest in the Regira packages. This repository is **source-available**: the code is public and issues are very welcome; external pull requests are accepted in a limited scope.

## Issues

Bug reports and feature requests go through [GitHub issues](https://github.com/Regira/Regira-Packages/issues). For a bug, include the package ID and version, a minimal repro, and the observed vs expected behavior.

## Pull requests

- **Welcome**: documentation fixes, small bug fixes with a test, broken-link/typo corrections.
- **By arrangement**: new features or API changes — open an issue first so we can align before you invest time.
- **Into `main`**: cut your branch from `main` and open the pull request against it. `main` can be ahead of the released packages; each release is a `v<version>` tag.

By submitting a pull request you agree that your contribution is licensed under the repository's [Apache-2.0 license](LICENSE); contributions touching the commercially licensed packages (see [licensing.md](licensing.md)) are licensed to Regira bv for distribution under the [Regira Commercial License](legal/REGIRA-COMMERCIAL-LICENSE.md).

## Building

Building needs the .NET 11 SDK (`global.json` asks for 11.0.100 or a later feature band). The C# 15 `closed` class in
`Regira.Office` does not compile on an older compiler, whichever target is built.

```sh
dotnet build Regira-Packages.slnx
dotnet test Regira-Packages.slnx --no-build
```

That is the full run, and it is what gates a release. `Regira.runsettings` points it at Docker and LocalDB,
so it covers the container-backed and SQL Server suites; leaving `--no-build` off just re-evaluates every
project before running.

### Faster inner loop

To skip the suites that need Docker, LocalDB, a local MongoDB or the network:

```sh
dotnet test Regira-Packages.slnx --no-build --filter "TestCategory!=Containers&TestCategory!=LocalDb&TestCategory!=MongoDb&TestCategory!=Network"
```

These categories are on the gated fixtures only. Nothing about the default run changes — run the full
one before you push. `Browser` marks the HTML-to-PDF fixtures that drive Chromium, which they download on their
first run and start once per PDF; add `&TestCategory!=Browser` to leave them out too.

### On GitHub

The *Test* workflow builds the solution and runs the tests on Windows for every pull request and every push to `main`.
It leaves out `Containers`, `MongoDb` and `Network`, so a green check does not replace the full run before a release.
`Office.PDF.Testing`, the slowest suite, has a job of its own beside the rest. The NuGet packages are cached between runs.

### Test parallelism

`dotnet test` already runs the test assemblies concurrently (the CLI hands MSBuild `-maxcpucount`), so the
total is roughly the slowest single assembly rather than the sum. Within an assembly, parallelism is declared
in one place per project: `tests/{Project}/Properties/AssemblyInfo.cs`. A project that runs serially on
purpose has the file too, carrying the reason instead of the attribute. That convention covers the NUnit
projects; the two xUnit ones (`Entities.Web.Testing`, `Web.Security.Testing`) take xUnit's own default of
running test classes in parallel. A fixture that touches process-wide
state or a shared external resource is marked `[NonParallelizable]` where it is declared, with a note saying
what it shares — NUnit never overlaps the non-parallel shift with the parallel one, which is what keeps such
a fixture away from the rest.

Fixtures that drive a rate-limited remote API (GitHub, Azure) keep their own tests serial. Do not widen one
to `ParallelScope.All`.

Container-backed suites start a fresh container per run. To keep containers alive between runs while
iterating, set `REGIRA_CONTAINER_REUSE=1` and add `testcontainers.reuse.enable=true` to
`~/.testcontainers.properties`. It is off by default because a reused container carries its previous state
into the next run.

## Adding a module

**Guides live on the hub, not on every package.** A hub's guide documents every provider behind it —
`office.pdf.instructions.md` covers all seven PDF backends — so most providers have no `ai/` folder.

**A new provider in an existing family** (`PDF.NewBackend`, `Mail.NewSender`):

1. Create `src/{Family}.{Provider}/` with a `.csproj` and source files
2. Document it **in the hub's guide** — the provider table in `{family}.instructions.md`, its
   registration call, and anything that behaves unlike its siblings. Do not start a second guide
3. Add it to the `Main packages and defaults` column of the routing table in `ai/AGENTS.md`, saying when to
   pick it
4. Give it its own `ai/` only for what the hub guide cannot carry — the `using` set of a provider-only
   namespace (`Entities.EFcore`, `Entities.Web` ship just a `namespaces.md`) or a package card
   (`Security.Authentication*`). A provider `build/` folder is for unrelated MSBuild work, such as
   carrying a native companion file into the output (`PDF.SelectPdf`, `OCR.Tesseract`)

**A new hub** (a new family, or a standalone package like `TreeList`):

1. Create `src/{ModuleName}/` with a `.csproj`, source files, `ai/` and `build/`
2. Write at least `{module}.instructions.md` and `{module}.examples.md` in `ai/`
3. Add `build/Regira.{ModuleName}.props` and `.targets`, copying an existing pair (the props sets
   `DefaultItemExcludes` so `.regira\**` and `.claude\**` don't appear as project items)
4. Pack the props/targets under `buildTransitive\` and the AI files under `ai\` in the `.csproj`
5. Add the module to both routing tables
6. Add a snippet group to `tools/GuideVerifier/projects.json` listing the guide files and the src
   projects they compile against

## Developer docs

Two layers that never refer to each other: `ai/` for AI agents, `README.md` + `docs/` for developers.

- **The README is an index, not the manual** — projects table, installation, a short "which one do I
  want", the `## Overview` link list and the licence; each subject gets its own `docs/` page
  (`Common.Entities` and `Common.Security` are the shape to copy). The README is also the nuget.org
  package page (`PackageReadmeFile`), so length there costs every listing.
- **Every project folder has a `README.md`** — Pages serves a folder only when it holds one, so a link to
  a README-less folder 404s.
- **Links:** the README's `## Overview` uses absolute `https://regira.github.io/Regira-Packages/…` URLs;
  a `docs/` page repeats the list with relative links (`../README.md`, `jwt.md`) and bolds itself. A
  cross-module link from any README is absolute — nuget.org resolves relative paths to nothing.
- **Snippets in both layers are compiled** by `tools/GuideVerifier`; register new guide files in
  `projects.json`. Mark a genuine fragment with a `<!-- no-compile -->` line directly above its fence,
  never in the info string: Kramdown (the Pages parser) only accepts a single-token info string, so
  ```` ```csharp no-compile ```` stops being a fence and swallows the prose after it.
- **Liquid:** the Pages site is a Jekyll build that runs Liquid over every `.md` file
  before Kramdown, even inside backticks or a fence. A Liquid opener — two opening curly braces, or an
  opening curly brace followed by `%` — makes a template placeholder vanish, and an unknown tag fails the
  whole site build. A page that shows either wraps everything below its H1 in a `raw` block hidden in
  HTML comments — copy the second and the last line of `src/Common.Web/README.md`; this file cannot spell
  them out for the same reason. The H1 stays the file's first line (no BOM): Pages takes the title from it.
- **Deployment:** `.github/workflows/deploy-docs.yml` deploys the site from the tag of the newest release, so a page
  can describe a change before it ships. A push to `main` that touches a page only builds the site. A docs fix that
  cannot wait is deployed by running that workflow with a commit cut from the release tag.
- **Diagrams** are ```` ```mermaid ```` fences in a `docs/` page: github.com renders them natively and
  `_includes/head-custom.html` renders them on the Pages site. Keep them out of a README, whose fence nuget.org shows
  as source. In a label, type arguments in angle brackets read as HTML and vanish, so write `IEntityService`, not
  its generic form.

## Versioning

Every shipped change bumps the affected project's `<Version>` and adds a bullet under `## Unreleased` in [CHANGELOG.md](CHANGELOG.md) (format: `` `PackageId` x.y.z — summary ``); the release consolidates that block into sections, as [AGENTS.md](AGENTS.md) § Versioning describes. Do not bump packages you did not change — dependents are re-versioned by the release tooling. See [AGENTS.md](AGENTS.md) for the full contributor guide.

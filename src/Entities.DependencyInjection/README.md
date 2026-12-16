# Regira.Entities.DependencyInjection

The registration API of [Regira Entities](https://regira.github.io/Regira-Packages/src/Common.Entities/). `services.UseEntities<TContext>(o => o.UseDefaults())` sets the global options and wires the `DbContext` plumbing, and each `For<TEntity>(...)` registers an entity's `IEntityService` together with its query builders, preppers, validators, primers and reactors. At host start it logs the registered entities and the license state and, in the Development environment by default, validates the registrations. It has no ASP.NET Core dependency, so it also serves console and worker hosts; Regira.Entities.Web adds the controllers on top.

## Installation

```xml
<PackageReference Include="Regira.Entities.DependencyInjection" Version="6.*" />
```

- This package reports the Regira Entities license state when the host starts, and limits nothing. In Production, a missing key or one that does not cover the release logs a warning; every other environment logs information. Register a key beforehand with `UseRegira(...)` from [Regira.Licensing](https://regira.github.io/Regira-Packages/src/Common.Licensing/), a dependency of this package; `services.AddHealthChecks().AddRegiraLicense()` reports the same state as a health check named `regira-license`: Degraded in Production while no key covers the release, and Healthy in every other environment, with the state in the check's data.
- It depends on Regira.Entities.EFcore and so brings EF Core, but no database provider: add one (for example `Microsoft.EntityFrameworkCore.Sqlite`) to the application.

## Documentation

- [Dependency Injection](https://regira.github.io/Regira-Packages/src/Common.Entities/#dependency-injection) — a basic setup: `UseRegira`, `UseEntities` and inline or class-based `For<>()` configuration
- [Services → Dependency Injection](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/services.html#dependency-injection) — the full configuration, with every helper service registered globally and per entity
- [Licensing](https://regira.github.io/Regira-Packages/licensing.html#what-a-release-does-with-its-key) — what each key state logs in Production and elsewhere, the health check, and which releases a key covers
- [Startup validation](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/built-in-features.html#startup-validation) — the registration checks `UseEntities()` runs at host start, and how to configure them

## License

Regira Commercial License: free under the Community terms for individuals, open-source projects, education, non-profits and small organizations; other organizations need a plan. Nothing is limited at runtime: the license state shows in the logs and an optional health check. See the [license text](https://github.com/Regira/Regira-Packages/blob/main/legal/REGIRA-COMMERCIAL-LICENSE.md) and the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html); keys and plans are at [regira.com/licensing](https://regira.com/licensing).

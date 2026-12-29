# Regira.Entities.Mapping.AutoMapper

[AutoMapper](https://www.nuget.org/packages/AutoMapper) as the entity ↔ DTO mapper for [Regira Entities](https://regira.github.io/Regira-Packages/src/Common.Entities/). `options.UseAutoMapper()` in the `UseEntities()` callback makes AutoMapper the `IEntityMapper`. Unlike the [Mapster adapter](https://regira.github.io/Regira-Packages/src/Entities.Mapping.Mapster/) it does not map by convention: every entity ↔ DTO pair is registered with the per-entity `UseMapping<>()` / `AddMapping<>()` statements, each of which creates the AutoMapper map. No profile assemblies are scanned; an optional callback receives the `IServiceProvider` and the `IMapperConfigurationExpression`.

It suits an application that already maps with AutoMapper. [Regira.Entities.Mapping.Mapster](https://regira.github.io/Regira-Packages/src/Entities.Mapping.Mapster/) is the default for one that does not.

## Installation

```xml
<PackageReference Include="Regira.Entities.Mapping.AutoMapper" Version="6.*" />
```

- The AutoMapper dependency range is `[14.0.0,17.0.0)`, so NuGet resolves 14.0.0, the last MIT-licensed release. AutoMapper 15.0.0 and later are licensed by their vendor under RPL-1.5 or a paid licence; 14.0.0 restores with three high-severity advisories (NU1903), GHSA-rvv3-g6hj-g44x, GHSA-6vhm-j9h7-f9gh and GHSA-gpwp-5797-mjff, which AutoMapper 16.3.0 fixes; to take the fixes, your application references AutoMapper 16.3.0 itself, under those terms. 7.0 is planned to require AutoMapper 17, so every application on this adapter then needs one of those two licences; the Mapster adapter does not.
- The package depends on Regira.Entities.Web, and with it ASP.NET Core; the Mapster adapter depends only on Regira.Entities.DependencyInjection.

## Documentation

- [Mapping](https://regira.github.io/Regira-Packages/src/Common.Entities/docs/mapping.html) — registering maps for AutoMapper, configuring the engine, and after-mappers
- [Regira Entities](https://regira.github.io/Regira-Packages/src/Common.Entities/) — the entity framework this package plugs into

## License

Regira Commercial License: free under the Community terms for individuals, open-source projects, education, non-profits and small organizations; other organizations need a plan. Nothing is limited at runtime: the license state shows in the logs and an optional health check. See the [license text](https://github.com/Regira/Regira-Packages/blob/main/legal/REGIRA-COMMERCIAL-LICENSE.md) and the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html); keys and plans are at [regira.com/licensing](https://regira.com/licensing).

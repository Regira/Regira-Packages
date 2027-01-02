# Project Setup for Regira AI Instructions

> **Role:** Load this file only when the task creates a new project or changes project shape, hosting, logging, authentication, OpenAPI, or baseline DI structure.
>
> **Boundaries:** Do not use this file for module discovery or package-family routing; use the consumer bootstrap for that — `get_bootstrap_guide(heading: "toc")`, or `./AGENTS.md` at the repo root. For cross-module setup rules reused by multiple guides, use [`shared.setup.md`](./shared.setup.md).
>
> **NuGet package versions:** Never guess a specific version number — omit it and let NuGet resolve the **latest stable**, then pin what restored (the numbers in this document are illustrative, not authoritative). The exception is a package whose major follows the TFM — `Microsoft.AspNetCore.*`, `Microsoft.EntityFrameworkCore.*` and any EF Core provider (Npgsql, MySql): name the major (`--version "10.*"` on `net10.0`). Unversioned, it takes the newest major once that ships: .NET 11's OpenApi installs into `net10.0` without an error, and EF Core fails restore with NU1202. Where a package guide ships a known-good list (e.g. `Regira.Entities` → `entities.setup`), start from it so you don't float from `*`.

This file owns the reusable starter templates. Choose the matching template first, then apply the setup baseline below.

---

## Template Selection Guide

The nearest default per app shape; mix elements from several templates, or deviate, when the app's requirements call for it.

| Requirement | Template |
|---|---|
| Script, batch job, or CLI utility | `ConsoleWithLogging` |
| Standard hosted API, Minimal API and Controllers, no auth | `BasicApi` |
| Standard hosted API (IIS / Azure / Docker) **with** auth — incl. an authenticated Entities API | `BasicApi` + the auth registrations from `SelfHostingApiWithAuth` |
| Lightweight self-hosted internal API, no auth | `SelfHostingApi` |
| Self-hosted API protected by API key and/or JWT Bearer | `SelfHostingApiWithAuth` |
| Must be deployable as a Windows Service | `SelfHostingApi`; with API key or JWT, `SelfHostingApiWithAuth` |
| Self-hosted, controller-based routing with enforced authorization | `SelfHostingApiWithAuth` |
| Minimal API endpoints with authentication | `BasicApi` (self-hosted: `SelfHostingApi`) plus the auth registrations from `SelfHostingApiWithAuth`, with `AddAuthorization()` and `.RequireAuthorization()` on the mapped endpoints instead of `AddControllers()` and `MapControllers()` (note under Template 2) |
| Users sign in with a work Microsoft account (Entra ID), or any OpenID Connect provider | `SelfHostingApiWithAuth` + `AddEntraIdSignIn` / `AddOidcAuthentication` |
| API called with tokens Entra ID (or Auth0 / Keycloak / Okta) issued | `SelfHostingApiWithAuth` + `AddEntraIdBearer` / `AddBearerAuthentication` |
| Browser session rather than a bearer token (server-rendered, Blazor Server, same-site SPA) | `SelfHostingApiWithAuth` + `AddCookieAuthentication` |

`SelfHostingApiWithAuth` is the usual starting point for an authenticated app — the scheme is a registration choice
on top of it, so every scheme fits the same scaffold. See *Authentication conventions* → *Picking a scheme* below.

**Authenticated app that is not self-hosted?** Auth and hosting are independent choices, and the two templates
differ in both — so take `BasicApi` as the host and layer Template 4's auth on top rather than stripping
Template 4 down. From `SelfHostingApiWithAuth` you want the scheme registrations closed by
`.AddSchemeSelector()` (⚠️ last — see *Authentication conventions*), `UseAuthentication()`/`UseAuthorization()`
in that order, `.RequireAuthorization()` on `MapControllers()`, and the OpenAPI/Scalar endpoints mapped in
Development only, with `.AllowAnonymous()`. You do **not** want its Kestrel-from-configuration block or the
Windows-Service hosting, which is what makes it the wrong base for an IIS/Azure/Docker app. This combination — a hosted, authenticated,
controller-based API — is the ordinary shape for an Entities app, not a deviation worth declaring.

---

## Shared Conventions

These rules apply to all templates.

### Framework & language

- **TFM:** `net10.0` — do not change unless explicitly asked. Regira also builds for `net11.0`. An app on it takes major 11 for every `Microsoft.AspNetCore.*` and `Microsoft.EntityFrameworkCore.*` package and its EF Core provider, which rules out MySQL until a stable EF Core 11 provider ships. Its x64 hosts need an x86-64-v2 CPU. `dotnet new` writes its own SDK's TFM (SDK 11: `net11.0`): set `<TargetFramework>net10.0</TargetFramework>` right after creating the project, then re-add the template's `Microsoft.AspNetCore.OpenApi` with `--version "10.*"`: SDK 11 writes 11.0.0, which installs into `net10.0` without an error. A machine with only the .NET 11 runtime builds that project but cannot start it ("You must install or update .NET to run this application"): install the .NET 10 runtime, or on a development machine set the environment variable `DOTNET_ROLL_FORWARD=Major`.
- **Solution file:** on .NET 10, `dotnet new sln` emits the XML **`.slnx`** format — target `MyProject.slnx` in `dotnet build` / `dotnet sln` commands; do not assume a `.sln` exists.
- **C# 14** — use modern features (primary constructors, collection expressions `[..]`, raw string literals `"""`, file-scoped namespaces) where appropriate.
- `<ImplicitUsings>enable</ImplicitUsings>` and `<Nullable>enable</Nullable>` are always on.
- Replace `MyProject` with the actual project name throughout all files.

### Basic Project file

**Console App**
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
</Project>
```

**API**
```xml
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
</Project>
```

### Default File structure

```
MyProject/
├── Properties/
│   └── launchSettings.json // API only
├── Infrastructure/
│   └── HostingExtensions.cs   # See Shared Conventions
├── Program.cs
├── appsettings.json
```

One host, one project. A `Regira.Entities` domain that outgrows it — several hosts, a second `DbContext`, many entities — is split into layer projects under `src/` with the hosts under `app/`; the layout and its triggers are described once, in `get_package(id: "Regira.Entities", section: "entities.setup", heading: "Layered solution")`.

### Logging (serilog)

All templates use Serilog with console + rolling file sinks configured from `appsettings.json`.

**Packages**

Add each package with `dotnet add package`, which writes the version it resolves; never commit `Version="*"`
(`entities.setup` → *Packages*, the *Known-good package versions* table). A package versioned with .NET — the
`Microsoft.Extensions.*` ones, and `Serilog.AspNetCore`, `Serilog.Extensions.Hosting` and
`Serilog.Settings.Configuration`, whose majors follow it — takes the TFM's major (`--version "10.*"` on `net10.0`,
`"11.*"` on `net11.0`): unversioned, it resolves the newest major and lifts a `net10.0` app onto .NET 11's packages.

```bash
dotnet add package Microsoft.Extensions.Configuration.UserSecrets --version "10.*"
dotnet add package Microsoft.Extensions.Hosting --version "10.*"
dotnet add package Serilog.Extensions.Hosting --version "10.*"
dotnet add package Serilog.Settings.Configuration --version "10.*"
dotnet add package Serilog.Sinks.Console
dotnet add package Serilog.Sinks.File
```

**Packages — Web APIs**

```bash
dotnet add package Serilog.AspNetCore --version "10.*"
```

**Bootstrap pattern (web APIs)**

Wrap the entire `Program.cs` body in a bootstrap logger + try/catch/finally:

<!-- no-compile -->
```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Host
        .UseSerilog((ctx, cfg) => cfg.ReadFrom.Configuration(ctx.Configuration));

    // ... rest of setup ...

    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException) // dotnet ef stops the host on purpose
{
    Log.Fatal(ex, "Application start-up failed");
}
finally
{
    Log.CloseAndFlush();
}
```

**`appsettings.json` Serilog block**

Used by all templates.

```json
"Serilog": {
  "Using": [ "Serilog.Sinks.Console", "Serilog.Sinks.File" ],
  "MinimumLevel": {
    "Default": "Information",
    "Override": {
      "Microsoft.AspNetCore": "Warning",
      "Microsoft.EntityFrameworkCore": "Warning",
      "System": "Warning"
    }
  },
  "WriteTo": [
    { "Name": "Console" },
    {
      "Name": "File",
      "Args": {
        "path": "logs/MyProject-.log",
        "restrictedToMinimumLevel": "Information",
        "rollingInterval": "Month",
        "rollOnFileSizeLimit": true,
        "retainedFileCountLimit": 12
      }
    }
  ],
  "Enrich": [ "FromLogContext" ]
}
```

### OpenAPI & Scalar UI

All API templates expose, in Development only:
- **OpenAPI JSON** `/openapi/v1.json` — `app.MapOpenApi()`
- **Scalar UI** `/scalar` — `app.MapScalarApiReference()`

Use this as the default API documentation surface for Regira projects. Do not add `Swashbuckle.AspNetCore` and do not call `app.UseSwaggerUI()` unless the user explicitly asks to deviate from the standard template. When the user asks for Swagger UI, use `Regira.Web.Swagger` instead of the Scalar pair (`web.instructions` → *Web.Swagger*): `AddSwaggerGen(o => JwtAuthenticationExtensions.AddJwtAuthentication(o))` (`using Regira.Web.Swagger.Security;`), then `app.UseSwagger(); app.UseSwaggerUI();` inside the Development block.

Map both inside `if (app.Environment.IsDevelopment())`. The document lists every endpoint and its schemas, the guarded ones included. `.AllowAnonymous()` only exempts the two endpoints from a fallback policy: it does not guard them, and `MapControllers().RequireAuthorization()` never covers them.

⚠️ **Adding authentication to any template? The plain `AddOpenApi()` / `MapScalarApiReference()` pair above is then incomplete** — Scalar renders every endpoint but offers no way to authenticate, so `/scalar` cannot exercise a guarded API. This applies to Templates 2–4 alike; it is not specific to `SelfHostingApiWithAuth`. Declare the schemes, and mark the operations that require one — a declared scheme only produces the auth prompt; without the operation transformer the document says nothing about which endpoints are guarded, and a generated client cannot tell:

<!-- no-compile -->
```csharp
using Microsoft.AspNetCore.Authentication.JwtBearer;            // JwtBearerDefaults
using Regira.Security.Authentication.ApiKey.Models;             // ApiKeyDefaults
using Regira.Security.Authentication.Web.OpenApi.Transformers;
using Scalar.AspNetCore;                                        // ScalarAuthenticationOptions

builder.Services.AddOpenApi(options =>
{
    // declares every registered scheme — API key, JWT, cookie, OpenID Connect — from the descriptor
    // each Add…Authentication contributes, so adding a scheme needs no change here
    options.AddDocumentTransformer<AuthenticationSchemeDocumentTransformer>();
    // declares WHICH operations need one — without it every endpoint reads as anonymous
    options.AddOperationTransformer<SecurityRequirementOperationTransformer>();
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.MapScalarApiReference(options =>
    {
        options.Authentication = new ScalarAuthenticationOptions
        {
            PreferredSecuritySchemes = [ApiKeyDefaults.AuthenticationScheme, JwtBearerDefaults.AuthenticationScheme]
        };
    }).AllowAnonymous();
}
```

**Nuget packages — Web API**
```bash
dotnet add package Microsoft.AspNetCore.OpenApi --version "10.*"   # the TFM's major
dotnet add package Scalar.AspNetCore --version "2.*"   # the known-good major; unversioned it takes 3.x
```

> **⚠️ On the native `Microsoft.AspNetCore.OpenApi`/Scalar path, `Microsoft.OpenApi` must stay on 2.x** _(while on .NET 10 — remove once the OpenAPI source generator supports 3.x)_. (A `Regira.Web.Swagger` setup stays on 2.x too: on `net10.0` it and `Regira.Security.Authentication.Web` reference `Microsoft.OpenApi` 2.13.1.) On `net11.0`, `Microsoft.AspNetCore.OpenApi` 11.x brings 3.x, and so do the `net11.0` builds of both Regira packages.
> Leave it **transitive**: from **10.0.11** on, `Microsoft.AspNetCore.OpenApi` declares the 2.x range its generator
> is compatible with, already past the 2.x security advisory (10.0.12 → `[2.12.0, 3.0.0)`), so no direct reference
> is needed; 10.0.10 and earlier pull the vulnerable 2.0.0 — raise that pin instead. Never
> `dotnet add package Microsoft.OpenApi` — that resolves the latest 3.x with at most an NU1608 warning. Overriding it
> anyway? Add the reference **by hand** at the version restore already resolves
> (`dotnet list package --include-transitive`): a lower pin fails restore with NU1605 as soon as
> `Microsoft.AspNetCore.OpenApi` floors above it.

### Launch API

All API templates include this launch profile, opening the Scalar UI on start.

**Properties/launchSettings.json**
```json
{
  "profiles": {
    "https": {
      "commandName": "Project",
      "dotnetRunMessages": true,
      "launchBrowser": true,
      "launchUrl": "scalar",
      "applicationUrl": "<URLS>",
      "environmentVariables": {
        "ASPNETCORE_ENVIRONMENT": "Development"
      }
    }
  }
}
```

### Extension methods

- Services and middleware registration are placed in extension methods, never inline in `Program.cs`.
  - Console/Worker: `IHostBuilder` extensions in `Infrastructure/HostExtensions.cs`
  - Web APIs: per-concern static extension classes (e.g. `Infrastructure/HostExtensions.cs` or `Infrastructure/EndpointExtensions.cs`)
- `Program.cs` stays as a thin orchestrator: build → configure → run.

### Console configuration

Enrich console apps with appsettings, user secrets and environment variables.
(Not applicable to APIs since they implement user secrets by default.)

**.csproj file — Console App** — add the package with `dotnet add package Microsoft.Extensions.Configuration.UserSecrets --version "10.*"` (the TFM's major), then:
```xml
  <!-- include appsettings.json in output for console apps -->
  <ItemGroup>
    <Content Include="appsettings.json">
      <CopyToOutputDirectory>Always</CopyToOutputDirectory>
    </Content>
  </ItemGroup>
```

**HostExtensions**
<!-- no-compile -->
```csharp
public static IHostBuilder AddConfiguration(this IHostBuilder builder)
{
    return builder.ConfigureAppConfiguration((_, config) =>
    {
        config.Sources.Clear();
        // add configuration
        config
            .AddEnvironmentVariables()
            .AddJsonFile("appsettings.json", true, true)
#if DEBUG
            .AddUserSecrets(typeof(Program).Assembly, true)
#endif
            ;
    });
}
```

### Windows Service support

- `WindowsServiceHelpers.IsWindowsService()` guards `UseWindowsService()` so the app runs normally outside the service host.
- `AddWindowsServiceInstaller` writes `install.bat` / `uninstall.bat` next to the entry assembly (the build or publish
  folder) when the app starts other than as a service: start a published build once, from a prompt that may write the
  folder, before you run `install.bat` from an elevated Command Prompt. It writes nothing while `install.bat` exists,
  unless that is the unchanged script an earlier version wrote, and writes both files when it does not, over an
  existing `uninstall.bat`. A start as a service writes nothing, and a script it cannot write is logged as a warning,
  never stopping the app. The service runs as `ServiceAccount`, LocalSystem when that is not set: name a lesser account
  (`NT AUTHORITY\LocalService`) unless the app needs the machine. LocalService is anonymous on the network, so an app
  whose database takes a Windows sign-in runs as another account (`Regira.System` → `system.instructions` → *Windows
  Service Installer*). Not with `PublishSingleFile`: the entry assembly has
  no file path there, so no script is written (a warning is logged).
- `AddWindowsServiceInstaller` is provided by `Regira.System.Hosting` (`WindowsServiceHostExtensions`).

### Authentication conventions

- API keys are passed in the `X-Api-Key` request header.
- JWT tokens use the `Authorization: Bearer <token>` header.
- **`.AddSchemeSelector()` forwards each request to the scheme matching its credential** — bearer header → JWT,
  API-key header → API key, auth cookie → cookie. ⚠️ **Call it last**: every `Add…Authentication` sets its own
  default scheme, so without it the registration order silently decides which handler an unattributed
  `[Authorize]` uses, and the symptom is a 401 for a caller holding a perfectly good credential of the other kind.
  It also removes the need for an `AddAuthorization` default policy naming the schemes.
- Authorization is **enforced globally** via `.RequireAuthorization()` on `MapControllers()`.
- OpenAPI / Scalar endpoints are mapped in Development only and marked `.AllowAnonymous()` (*OpenAPI & Scalar UI*).
- Controllers that must be public use `[AllowAnonymous]` per action.

**Picking a scheme**

| The app needs | Use |
|---|---|
| A SPA or mobile client against your own user table | `AddJwtAuthentication` (+ `AddRefreshTokens` for a client that renews with a refresh token; `@regira/modules` does not) |
| Machine-to-machine callers | `AddApiKeyAuthentication` |
| A server-rendered app, Blazor Server, or same-site SPA | `AddCookieAuthentication` |
| Staff signing in with their work Microsoft account | `AddEntraIdSignIn` (browser) |
| An API called with tokens Entra issued | `AddEntraIdBearer` |
| Any other OpenID Connect provider (Auth0, Keycloak, Okta) | `AddBearerAuthentication` with its `Authority` |
| More than one of the above | all of them, then `AddSchemeSelector()` **last** |

Cookie and OIDC gotchas that bite in deployment rather than development: the auth cookie is `Secure` by default so
it is never sent over plain HTTP (sign-in appears to work and every later request 401s); a multi-instance host needs
a shared, persisted Data Protection key ring plus `SetApplicationName` or restarts log everyone out; and behind a
reverse proxy the OIDC callback fails with "Correlation failed" unless `UseForwardedHeaders` runs before the
authentication middleware.

**Nuget packages**
```bash
dotnet add package Regira.Security.Authentication
dotnet add package Regira.Security.Authentication.Web
```

> `Regira.Security.Authentication.Web` references `Microsoft.AspNetCore.OpenApi` and thereby **floors** it
> (and, through it, `Microsoft.OpenApi`) — it floors them at `10.0.15` and `2.13.1` on `net10.0`, and at `11.0.0` and `3.11.0` on `net11.0`. Pinning either
> lower than the resolved version fails restore with **NU1605 (package downgrade)** — resolve
> `Microsoft.AspNetCore.OpenApi` to the latest stable patch and leave `Microsoft.OpenApi` transitive.
>
> ⚠️ `dotnet new webapi` pins the patch its SDK shipped with, which can sit below that floor (SDK 10.0.400
> writes `10.0.11`), so **raise `Microsoft.AspNetCore.OpenApi` before adding the auth packages**. Hit it anyway and nothing restores or
> builds until it is cleared — but `dotnet add package` edits still land, so
> `dotnet add package Microsoft.AspNetCore.OpenApi --version "10.*"` fixes it in place; no hand-editing needed.

**appsettings.json — Authentication block**
```json
{
  "Authentication": {
    "ApiKeys": [
      { "OwnerId": "MyUser", "Roles": ["read"] }
    ],
    "Jwt": {
      "Audience": "my-spa",
      "LifeSpan": 7200
    }
  }
}
```

The JWT secret and the API keys never go in `appsettings.json`: a placeholder left there is a signing key or an API
key anyone can read, and a long one even passes the length check. Leave them out of the file, so startup fails until
they are set — a missing `Secret` throws from `AddJwtAuthentication`, a missing `Key` from `ToApiKeyOwners()` — and
set them per environment. Configuration merges arrays by index, so `ApiKeys:0:Key` completes the first entry:

```bash
dotnet user-secrets init
dotnet user-secrets set "Authentication:Jwt:Secret" "<64 or more random characters>"
dotnet user-secrets set "Authentication:ApiKeys:0:Key" "<a new GUID>"
```

In production, set them from a key vault or the environment (`Authentication__Jwt__Secret`,
`Authentication__ApiKeys__0__Key`). A seeded account's password is a secret too.

Section names are constants on `AuthenticationSections` (`using Regira.Security.Authentication.Core.Models;`)
holding the full configuration path — `AuthenticationSections.Jwt` is `"Authentication:Jwt"`:
`Jwt`, `Bearer`, `ApiKeys`, `Cookie`, `Oidc`, `EntraId`.
Only add the blocks the app registers a scheme for:

```json
{
  "Authentication": {
    "Cookie": {
      "IsApi": true,
      "CookieName": ".Regira.Auth",
      "ExpireTimeSpan": "08:00:00"
    },
    "EntraId": {
      "TenantId": "REPLACE-WITH-DIRECTORY-TENANT-ID",
      "ClientId": "REPLACE-WITH-APPLICATION-CLIENT-ID",
      "ClientSecret": "REPLACE-WITH-CLIENT-SECRET-ONLY-FOR-INTERACTIVE-SIGN-IN"
    },
    "Bearer": {
      "Authority": "https://your-tenant.eu.auth0.com/",
      "Audience": "https://api.example.com"
    }
  }
}
```

`ClientSecret` is required for interactive sign-in (`AddEntraIdSignIn`) and unused for API protection
(`AddEntraIdBearer`). Keep it out of `appsettings.json` like the JWT secret: user-secrets or a key vault.

> **⚠️ JWT secret length must match the signing algorithm.** The default algorithm is **HS512**, which
> requires a key of **≥ 64 bytes (512 bits)**; a shorter secret throws from `AddJwtAuthentication` at
> startup, naming the byte count it got and the one it needs. Generate ≥ 64 random characters (HS384 would
> need ≥ 48, HS256 ≥ 32). Preflight the other runtime-only setting with it:
> `Jwt:Audience` must equal the SPA's `clientApp`. `LifeSpan` is an **`int` in seconds** (default 7200) —
> a `TimeSpan` string fails config binding at startup, and `60` means one minute, not one hour.

**Key auth model types**

⚠️ `Regira.Security.Authentication` is the **package**, not a namespace — `using` it fails with CS0234.
Never guess one; these are the namespaces, and `security.instructions` → *Namespace Quick Reference* has
the rest (extension methods sit in the matching `.Extensions` namespace).

```csharp
using Regira.Security.Authentication.Core.Models;          // AuthenticationSections, RegiraClaimTypes, SchemeSelectorOptions, SchemeForwardRules
using Regira.Security.Authentication.Jwt.Models;           // JwtTokenOptions, BearerValidationOptions, EntraIdOptions/Defaults, RefreshTokenOptions, TokenPair, RefreshTokenRecord
using Regira.Security.Authentication.ApiKey.Models;        // ApiKeyOwner, ApiKeyDefaults
using Regira.Security.Authentication.Cookie.Models;        // CookieAuthOptions, CookieAuthDefaults
using Regira.Security.Authentication.OpenIdConnect.Models; // OidcAuthOptions, EntraIdSignInOptions
```

- **`ApiKeyOwner`** — `{ OwnerId, Key, Roles, Claims }` — registered caller identity; `Claims` holds the nested
  `ApiKeyOwner.Claim(Type, Value)`, not `System.Security.Claims.Claim`
- **`ApiKeyDefaults`** — `AuthenticationScheme` (`"ApiKey"`) + `HeaderName` (`"X-Api-Key"`): settable static
  properties, not `const`, so an attribute such as `[Authorize(AuthenticationSchemes = "ApiKey")]` names the literal
- **`JwtTokenOptions`** — `{ Secret, Algorithm, Authority, Audience, LifeSpan, ValidateSecretLength, ... }`
- **`AuthenticationSections`** — the `Authentication:*` configuration paths
- **`SchemeSelectorOptions`** / **`SchemeForwardRules`** — multi-scheme forwarding
- **`CookieAuthOptions`** / **`CookieAuthDefaults`** — cookie sessions (note: **not** `CookieAuthenticationDefaults`,
  which is the framework's own type)
- **`BearerValidationOptions`** — validating an external authority's tokens
- **`EntraIdOptions`** (API) / **`EntraIdSignInOptions`** (browser) / **`EntraIdDefaults`**
- **`OidcAuthOptions`** — interactive OpenID Connect sign-in
- **`RefreshTokenOptions`** / **`TokenPair`** / **`RefreshTokenRecord`** — refresh tokens
- **`RegiraClaimTypes`** / **`ClaimNormalizationOptions`** — the canonical claim spellings every scheme emits

### Self hosting APIs

- Kestrel is always configured from `appsettings.json` via `options.Configure(context.Configuration.GetSection("Kestrel"))`.

**Nuget packages**
```bash
dotnet add package Regira.System.Hosting
```

**appsettings.json — Kestrel block**
```json
{
  "Kestrel": {
    "Endpoints": {
      "Http": {
        "Url": "http://localhost:9001"
      },
      "Https": {
        "Url": "https://localhost:9002",
        "Certificate": {
          "Path": "xxx.pfx", // Better include in secrets or safer sources
          "Password": "XXX", // Better include in secrets or safer sources
        }
      }
    }
  }
}
```

- User secrets are only added in `#if DEBUG` blocks.

### Self-signed certificate (`your-certificate.pfx`)

Templates 3 and 4 require a certificate for local HTTPS. Generate one with OpenSSL:

```sh
openssl req -x509 -newkey rsa:4096 -keyout key.pem -out cert.pem -days 365
openssl pkcs12 -export -out your-certificate.pfx -inkey key.pem -in cert.pem
```

---

## Template 1 — `ConsoleWithLogging`

### Use when
Standalone console application for a task, script, or batch job — with structured logging, dependency injection, and configuration support.

### Project file

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <Content Include="appsettings.json">
      <CopyToOutputDirectory>Always</CopyToOutputDirectory>
    </Content>
  </ItemGroup>
</Project>
```

### `Program.cs`

<!-- no-compile -->
```csharp
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MyProject.Infrastructure;
using Serilog;

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateLogger();

try
{
    var builder = Host.CreateDefaultBuilder(args);
    var host = builder
        .AddSerilog()
        .AddConfiguration()
        .AddServices()
        .Build();

    using var scope = host.Services.CreateScope();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    logger.LogInformation("Start");
    Console.WriteLine();

    // Execute code here

    Console.WriteLine();
    logger.LogInformation("Finished");
}
catch (Exception ex) when (ex is not HostAbortedException) // dotnet ef stops the host on purpose
{
    Log.Error(ex, "Host failed");
}
finally
{
    Console.WriteLine("Press enter to exit");
    Console.ReadLine();
    Log.CloseAndFlush();
}
```

### `Infrastructure/HostingExtensions.cs`

<!-- no-compile -->
```csharp
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace MyProject.Infrastructure;

public static class HostingExtensions
{
    public static IHostBuilder AddConfiguration(this IHostBuilder builder)
        => builder.ConfigureAppConfiguration((_, config) =>
        {
            config.Sources.Clear();
            config
                .AddEnvironmentVariables()
                .AddJsonFile("appsettings.json", true, true)
#if DEBUG
                .AddUserSecrets(typeof(Program).Assembly, true)
#endif
                ;
        });

    public static IHostBuilder AddServices(this IHostBuilder builder)
        => builder.ConfigureServices((context, services) =>
        {
            var config = context.Configuration;
            // register services here
        });

    public static IHostBuilder AddSerilog(this IHostBuilder builder)
    {
        builder.UseSerilog((context, configuration) =>
            configuration.ReadFrom.Configuration(context.Configuration));
        return builder;
    }
}
```

---

## Template 2 — `BasicApi`

### Use when
Standard ASP.NET Core API hosted on IIS, Azure, or Docker. No authentication. Supports both controller-based routing and Minimal API endpoints.

### `Program.cs`

<!-- no-compile -->
```csharp
using System.Text.Json.Serialization;
using Scalar.AspNetCore;
using Serilog;

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Host.UseSerilog((ctx, cfg) => cfg.ReadFrom.Configuration(ctx.Configuration));

    builder.Services.AddControllers()
        .AddJsonOptions(options =>
        {
            options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles; // recommended
            options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull; // recommended
            options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()); // recommended — enums as names, a stable SPA contract
        });
    builder.Services.AddOpenApi();
    builder.Services.AddProblemDetails(); // an error the app raises answers application/problem+json with a traceId

    var app = builder.Build();

    app.UseExceptionHandler(); // an unhandled exception answers a 500 problem; its detail stays in the log

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
        app.MapScalarApiReference();
    }

    app.UseHttpsRedirection();

    // app.UseAuthentication();
    app.UseAuthorization();

    app.MapControllers();
    // app.AddEndpoints(); // your own extension in Infrastructure/EndpointExtensions.cs — enable at wish

    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException) // dotnet ef stops the host on purpose
{
    Log.Fatal(ex, "Application start-up failed");
}
finally
{
    Log.CloseAndFlush();
}
```

> **Entities + OpenAPI:** the JSON options above configure controllers only. `AddOpenApi()` instead reads
> `Http.Json.JsonOptions`, so on a `Regira.Entities` API swap this block for `ConfigureDefaultJsonOptions()`
> (`Regira.Entities.Web.DependencyInjection`) — it applies cycles/nulls/enum-names (and a UTC read of request-body `DateTime`s) to **both** sets so the
> generated schema matches the wire format (`get_package(id: "Regira.Entities", section: "entities.setup")` → P3).
> An Entities API on mapped entity endpoints alone (`MapEntityEndpoints()`, no controllers) drops `AddControllers()`
> and `MapControllers()` too, and calls `builder.Services.AddAuthorization()` instead: `AddControllers()` registered
> the authorization services, and `app.UseAuthorization()` throws at start-up without them.

> A browser SPA on `http://` is 307-redirected by `UseHttpsRedirection()`; see *Calling the API in dev*
> (front-end `regira_modules.vue.entities` → `entities.setup`) to wire the dev SPA to this API; an http-only dev
> profile skips the redirect in Development (`Regira.Entities` → `entities.setup` → *Local development vs production*).

---

## Template 3 — `SelfHostingApi`

### Use when
Lightweight self-hosted HTTP API, optionally deployable as a Windows Service. No authentication.

### `Program.cs`

<!-- no-compile -->
```csharp
using Microsoft.Extensions.Hosting.WindowsServices;
using Regira.System.Hosting.WindowsService;
using Scalar.AspNetCore;
using Serilog;

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Host.UseSerilog((ctx, cfg) => cfg.ReadFrom.Configuration(ctx.Configuration));

    if (WindowsServiceHelpers.IsWindowsService())
    {
        // a service starts in System32: without this line, a relative path such as logs/ points into System32
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        builder.Host.UseWindowsService();
    }

    builder.WebHost.ConfigureKestrel((context, options) =>
        options.Configure(context.Configuration.GetSection("Kestrel")));

    builder.Services.AddControllers();

    builder.Services.AddOpenApi();
    builder.Services.AddProblemDetails(); // an error the app raises answers application/problem+json with a traceId

    var app = builder.Build();

    app.UseExceptionHandler(); // an unhandled exception answers a 500 problem; its detail stays in the log

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
        app.MapScalarApiReference();
    }

    app
        .UseRouting()
        //.UseAuthentication()
        .UseAuthorization()
        .UseEndpoints(endpoints =>
        {
            endpoints.MapControllers();
        });

    app.AddWindowsServiceInstaller(new WindowsServiceOptions { ServiceName = "MyProject", ServiceAccount = @"NT AUTHORITY\LocalService" }); // Replace with actual service name; give the account write access to the logs folder and whatever else the app writes

    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException) // dotnet ef stops the host on purpose
{
    Log.Fatal(ex, "Application start-up failed");
}
finally
{
    Log.CloseAndFlush();
}
```
---

## Template 4 — `SelfHostingApiWithAuth`

### Use when
Self-hosted HTTP API with controller-based routing and enforced authorization. The `Program.cs` below wires API key
+ JWT Bearer, which is the common case; cookie sessions, Entra ID and OpenID Connect are registration changes on the
same scaffold — see *Authentication conventions* → *Picking a scheme*. Deployable as a Windows Service.

### `Program.cs`

<!-- no-compile -->
```csharp
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Hosting.WindowsServices;
using Regira.Security.Authentication.ApiKey.Extensions;
using Regira.Security.Authentication.ApiKey.Models;
using Regira.Security.Authentication.Core.Extensions;
using Regira.Security.Authentication.Core.Models;
using Regira.Security.Authentication.Jwt.Extensions;
using Regira.Security.Authentication.Web.OpenApi.Transformers;
using Regira.System.Hosting.WindowsService;
using Scalar.AspNetCore;
using Serilog;

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    builder.Host.UseSerilog((ctx, cfg) => cfg.ReadFrom.Configuration(ctx.Configuration));

    if (WindowsServiceHelpers.IsWindowsService())
    {
        // a service starts in System32: without this line, a relative path such as logs/ points into System32
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        builder.Host.UseWindowsService();
    }

    builder.WebHost.ConfigureKestrel((context, options) =>
        options.Configure(context.Configuration.GetSection("Kestrel")));

    builder.Services.AddControllers();

    // Authentication — API Key
    builder.Services
        .AddApiKeyAuthentication()
        .AddInMemoryApiKeyAuthentication(
            builder.Configuration.GetSection("Authentication:ApiKeys").ToApiKeyOwners()
        );

    // Authentication — JWT Bearer, then the scheme selector LAST. It forwards each request to the
    // scheme matching the credential it carries (Authorization: Bearer → JWT, X-Api-Key → API key)
    // and becomes the default authenticate and challenge scheme, so the order the schemes were
    // registered in stops deciding what an unattributed [Authorize] authenticates against.
    builder.Services
        .AddJwtAuthentication(o => builder.Configuration.GetSection(AuthenticationSections.Jwt).Bind(o))
        .AddSchemeSelector();

    // OpenAPI — two transformers cover every registered scheme: the first declares them from the
    // descriptors each Add…Authentication contributes, the second marks which operations need one
    // (and resolves the selector's policy scheme to the real schemes behind it).
    builder.Services.AddOpenApi(options =>
    {
        options.AddDocumentTransformer<AuthenticationSchemeDocumentTransformer>();
        options.AddOperationTransformer<SecurityRequirementOperationTransformer>();
    });
    builder.Services.AddProblemDetails(); // an error the app raises answers application/problem+json with a traceId

    var app = builder.Build();

    app.UseExceptionHandler(); // an unhandled exception answers a 500 problem; its detail stays in the log

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi()
            .AllowAnonymous();
        app.MapScalarApiReference(options =>
        {
            options.Authentication = new ScalarAuthenticationOptions
            {
                PreferredSecuritySchemes = [
                    ApiKeyDefaults.AuthenticationScheme,
                    JwtBearerDefaults.AuthenticationScheme
                ]
            };
        }).AllowAnonymous();
    }

    app
        .UseRouting()
        .UseAuthentication()
        .UseAuthorization()
        .UseEndpoints(endpoints =>
        {
            endpoints.MapControllers()
              .RequireAuthorization();
        });

    app.AddWindowsServiceInstaller(new WindowsServiceOptions { ServiceName = "MyProject", ServiceAccount = @"NT AUTHORITY\LocalService" }); // Replace with actual service name; give the account write access to the logs folder and whatever else the app writes

    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException) // dotnet ef stops the host on purpose
{
    Log.Fatal(ex, "Application start-up failed");
}
finally
{
    Log.CloseAndFlush();
}
```


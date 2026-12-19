# Licensing

Most Regira packages are Apache-2.0. **Regira Entities**, the seven `Regira.Entities.*` packages, carries the Regira
Commercial License: free under the Community terms, and a paid plan for organizations above them. **No package limits
anything at runtime**: a license never stops an application, disables a feature or throttles it. The license state
shows in the logs and in an optional health check.

## At a glance

| Packages | License | Key |
|----------|---------|-----|
| Everything except the seven below, `Regira.Licensing` and `Regira.Office.Clients` included | [Apache License 2.0](LICENSE) | Never |
| `Regira.Entities.EFcore`, `Regira.Entities.DependencyInjection`, `Regira.Entities.Web`, `Regira.Entities.Mediator`, `Regira.Entities.Mapping.Mapster`, `Regira.Entities.Mapping.AutoMapper`, `Regira.Entities.Validation.FluentValidation` | [Regira Commercial License](legal/REGIRA-COMMERCIAL-LICENSE.md) | Optional; it tells Production that its use is licensed |

The front-end library [`@regira/modules`](https://github.com/Regira/Regira-Modules) (npm) is also Apache-2.0. The
hosted services ([services.regira.com](https://services.regira.com/)) and the [MCP server](https://mcp.regira.com/mcp)
run on Regira's servers and have rate limits of their own: see [Hosted services and the MCP server](#hosted-services-and-the-mcp-server).

## Community and Commercial

Who pays is set by the [license terms](legal/REGIRA-COMMERCIAL-LICENSE.md), not counted in code. Evaluation,
development and tests are free for everyone; a license covers an application in production. Both licenses give every
feature.

| License | Who | Key |
|---------|-----|-----|
| **Community** | Individuals, open-source projects, education, non-profits, and organizations below the revenue and outside-capital limits in the terms | Optional. A free Community key from [regira.com/licensing](https://regira.com/licensing) turns the Production warning into an information line. It covers Regira Entities and has no expiry date. |
| **Commercial** | Every other organization | A plan per team, bought at [regira.com/licensing](https://regira.com/licensing); the key is emailed immediately |

The license is held by whoever the application is built for. A product your organization distributes or sells is
licensed by your organization, and its users need no license of their own. An application you build for a client is
licensed by the client, and you count as one of its developers.

Plans and prices are on [regira.com/licensing](https://regira.com/licensing). Each release keeps the terms it shipped
with.

## What a release does with its key

Regira Entities reads the key once, when the application starts, and logs what it finds under the category
`Regira.Licensing`. Only Production warns: `IHostEnvironment.IsProduction()`, which is also what an application without
`ASPNETCORE_ENVIRONMENT` or `DOTNET_ENVIRONMENT` gets, or a host without an `IHostEnvironment`.

| Key state | Production | Any other environment | Health check in Production |
|-----------|------------|-----------------------|--------------|
| A Commercial or Community key that covers this release | Information: the license line | Information | Healthy |
| The key expires within 14 days | Information: renew by that date to keep receiving new releases | Information | Healthy |
| The key expired after this release was built | Information: this release stays covered; renew for newer releases | Information | Healthy |
| No key | Warning: the Community and Commercial terms in one line | Information | Degraded |
| The key expired before this release was built | Warning: renew to use this release | Information | Degraded |
| A lifetime key for another major version | Warning: the key covers its own major | Information | Degraded |
| A trial key | Warning: a trial key grants no license | Information | Degraded |
| A key that cannot be read (format or signature) | Error when the host starts, then as *No key* | The same | Degraded |

- A Production warning is logged when the host starts and again every 24 hours while it runs.
- Outside Production the health check is Healthy whatever the key state; its data still carries the state.
- A key that does not cover `regira.entities`, such as a Services-only key, counts as *No key* here.
- A trial key grants no license for Regira Entities, whatever its expiry date: evaluation needs no key.
- When several keys are registered, Regira Entities uses one that covers this release, preferring a Commercial key, then
  a Community key, then the latest expiry date.
- The startup also logs the registrations under the category `Regira.Entities`, as information:
  `Regira.Entities: 12 simple / 4 complex registered (simple: …; complex: …)`. They are not limited.

## Which releases a key covers

A key with an expiry date covers **every release built on or before that date**, for as long as you run it. Renewing
buys the releases built after it. Expiry never stops a release you already run, and the wall clock plays no part: the
same release reports the same state on every start.

- **The release date** is in the assembly metadata of `Regira.Entities.DependencyInjection`:
  `[assembly: AssemblyMetadata("RegiraReleaseDate", "2026-12-12")]`. A build without it, such as a source build or a
  project reference, counts as covered.
- **Major versions:** a key with an expiry date covers a release of any major version built before that date. A
  lifetime key (no expiry date) covers the major version it was issued for.

Example: a key that expires on 2027-12-31 covers every release up to and including 2027-12-31. A release from 2028-02-01
logs the Production warning until the key is renewed; an application that stays on a 2027 release sees no change.

## Registering a key

Register once, before module setup:

```csharp
services.UseRegira(configuration);   // reads Regira:LicenseKeys from configuration
// or
services.UseRegira(licenseKey);      // pass keys explicitly
```

```json
{
  "Regira": {
    "LicenseKeys": [ "<your-license-key>" ]
  }
}
```

`UseRegira` reports each registered key in one line, on the console when it runs and through `ILogger` (category
`Regira.Licensing`) when the host starts:

```text
[Regira] License — Customer: … | Products: … | Version: 6 | Issued: … | Expires: … | Limits: …
```

`Version` is the major version in the key, which binds only a lifetime key: `any` for a key without a version, `unreadable` for a version that
cannot be read. From two weeks before a key's expiry date, `UseRegira` adds a reminder on the console, except for a
trial key that names only Regira Entities. A key it cannot read is left out, as if it were not registered: `UseRegira`
writes why on the console's error stream and logs it as an error when the host starts. The key itself is never written.

## The health check

The license check is opt-in for health checks, in `Regira.Entities.DependencyInjection`
(namespace `Regira.Entities.DependencyInjection.Extensions`):

```csharp
builder.Services.AddHealthChecks().AddRegiraLicense();
// ...
app.MapHealthChecks("/health");
```

In Production it reports **Healthy** when a registered key covers the running release and **Degraded** otherwise; every
other environment reports **Healthy**, as only Production warns (a host without an `IHostEnvironment` counts as
Production). It is never Unhealthy, so an orchestrator or a load balancer never restarts or removes an instance over its
license. The check is named `regira-license`. Its description is the license line from the log, and its data carries
`state` (`Missing`, `Expired`, `NotAccepted` for a trial key, `Valid`, …), plus `tier` and `expiresAt` when the key has
them. ASP.NET Core's default writer prints only the overall status: give `MapHealthChecks` a `ResponseWriter` to show
them, on an endpoint kept off public access (`.RequireAuthorization()`, or a second endpoint beside an anonymous one
that shows the status alone). A name and tags are optional: `AddRegiraLicense("license", tags: ["ready"])`.

## Hosted services and the MCP server

The hosted services and the MCP server keep keys and rate limits, because every request runs on Regira's servers.

| Service | Without a valid key | With a plan |
|---------|---------------------|-------------|
| services.regira.com | 5 requests per 60 seconds | The quota of the plan |
| mcp.regira.com/mcp | 30 requests per 60 seconds | A higher limit |

A Community key covers Regira Entities only, not these services. An expired key keeps its quota for a grace period,
then falls back to the rate limit without a key; the length of the grace period is not part of the terms and may
change. `Regira.Office.Clients`, the client for the hosted Office API, is Apache-2.0: the API enforces its own limits.

## FAQ

- **Can a license stop my application?** No. No key state throws, disables a feature or throttles anything in the
  packages. A missing or lapsed key in Production is a log warning and a Degraded health check.
- **Do I need a key for development, tests or CI?** No, nor a license: evaluation, development and tests are free for
  everyone. Outside Production a missing key is an information line.
- **I have a trial key.** It grants no license for Regira Entities and nothing needs it: evaluation, development and
  tests are free without a key. In Production it logs the warning and the health check is Degraded, as without a key;
  register a Community or a Commercial key there. On 6.6.3 and earlier a trial key lifts the registration limit until
  it expires, and 6.7.0 reads a trial key that was still running when it was built as a key that covers it.
- **What happens when a key expires?** The releases built before the expiry date stay covered. Renew at
  [regira.com/licensing](https://regira.com/licensing) to use the releases built after it.
- **I run 6.6.3 or earlier.** Those releases enforce the terms they shipped with: up to 5 simple and 2 complex entity
  registrations without a key, and a startup exception for a key past its expiry date and grace period. Any Regira
  Entities key, a Community key included, lifts the registration limit there. 6.7.0 and later have no
  runtime limits.
- **How do I check what a service makes of my key?** Ask it: `get_license_status` on the MCP server, or
  `GET /license/status` on the hosted Office API (`ILicenseStatusClient` in `Regira.Office.Clients`). Both answer for
  any key — missing, expired or valid — with the customer, expiry date, whether the key is accepted and a one-line
  reason.
- **Can I ship Regira DLLs inside my commercial product?** Yes — the commercial license grants redistribution in
  compiled form as part of your application ([section 7](legal/REGIRA-COMMERCIAL-LICENSE.md)), and the users of your
  application need no license of their own. The Apache-2.0 packages carry the standard Apache grant.
- **Will license scanners flag Regira?** The Apache-2.0 packages carry a standard SPDX expression that every scanner
  recognizes. Only the seven Regira Entities packages show a custom license file.

Questions: [b2b@regira.com](mailto:b2b@regira.com) or the [contact form](https://regira.com/contact).

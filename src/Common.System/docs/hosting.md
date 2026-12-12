# Regira System — Hosting

Host configuration, background work and Windows Service deployment from `Regira.System.Hosting`. These apply to any host, including an ASP.NET Core application. Jobs that run later or on a cron schedule have a page of their own: [Scheduling](scheduling.md).

---

### WebHostOptions

Bind from `appsettings.json` under `"Hosting"`:

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `ServiceName` | `string?` | `null` | App / Windows Service display name |
| `Mode` | `string` | `"Production"` | Hosting mode (inherited from `HostOptions`; see `HostingModes`) |
| `LocalPort` | `int?` | `null` | Override listening port |
| `SelfHosting` | `bool` | `false` | Flags the app as self-hosted (e.g. Kestrel / Windows Service) |
| `EnableSwagger` | `bool` | `true` | Toggle Swagger UI |
| `EnableCors` | `bool` | `false` | Toggle CORS |
| `EnableHttps` | `bool` | `false` | Toggle HTTPS redirect |
| `RoutePrefix` | `string?` | `null` | API route prefix |

```json
{
  "Hosting": {
    "ServiceName": "MyApi",
    "LocalPort": 5000,
    "EnableSwagger": true,
    "EnableCors": false,
    "RoutePrefix": "api/v1"
  }
}
```

```csharp
var builder = WebApplication.CreateBuilder();
builder.Host.UseWebHostOptions();
```

### Background task queue

Queue and execute long-running work without blocking requests.

<!-- no-compile -->
```csharp
services.UseBackgroundQueue();

// In a controller
public IActionResult StartExport([FromServices] IBackgroundTaskQueue queue)
{
    queue.QueueBackgroundWorkItem(async token =>
    {
        await GenerateReport(token);
    });
    return Accepted();
}
```

Typed tasks carry progress and a status you can poll:

<!-- no-compile -->
```csharp
services.UseBackgroundQueue<ReportTask>();

// inject IBackgroundQueueManager<ReportTask>
var task = queueManager.Execute<string>(async (sp, t) =>
{
    t.SetProgress(0.5);
    return await GenerateReport(sp, t.Id);
});
```

Work items run one at a time. One that throws is logged and the next one runs; a typed task records the exception and ends with status `Error`. The queue is unbounded and the task manager keeps every typed task until it is removed, so an app that queues per request removes finished tasks (`Remove(id)` after the result is read, or `Clear()`).

A worked end-to-end example — enqueue from a controller, then poll the task's status — is in the
[Web examples](https://regira.github.io/Regira-Packages/src/Common.Web/docs/examples.html).

The queue runs a closure in this process, with progress the caller polls. For a named job that may run later, on a
schedule, after a restart or on another node, use [Scheduling](scheduling.md). Both can be registered side by side.

### Windows Service installer

```csharp
using Microsoft.Extensions.Hosting.WindowsServices;   // WindowsServiceHelpers

var builder = WebApplication.CreateBuilder(args);
if (WindowsServiceHelpers.IsWindowsService()) builder.Host.UseWindowsService();

var app = builder.Build();
app.AddWindowsServiceInstaller(new WindowsServiceOptions
{
    ServiceName        = "MyApi",
    InstallFilename    = "install.bat",
    UninstallFilename  = "uninstall.bat"
});
```

Generates `install.bat` / `uninstall.bat` scripts using `sc.exe`. The installer only writes the scripts: the host must
also call `UseWindowsService()` to run as a service. `Microsoft.Extensions.Hosting.WindowsServices` comes with
`Regira.System.Hosting`.

---

## Overview

1. [Index](../README.md) — Overview, projects, and installation
1. [Process Execution](processes.md) — Running commands and executables, capturing their output
1. **[Hosting](hosting.md)** — `WebHostOptions`, background task queues, Windows Service installer
1. [Scheduling](scheduling.md) — Jobs that run now, later or on a cron schedule, on the built-in backend, Quartz or Hangfire
1. [Project Files](projects.md) — Parsing and managing `.csproj` files

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).

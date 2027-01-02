# Regira System — Hosting

Host configuration, background work and Windows Service deployment from `Regira.System.Hosting`. These apply to any host, including an ASP.NET Core application. Jobs that run later or on a cron schedule have a page of their own: [Scheduling](scheduling.md).

---

### WebHostOptions

Bind from `appsettings.json` under `"Hosting"`:

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `ServiceName` | `string?` | `null` | App / Windows Service display name |
| `Mode` | `string` | `"Production"` | Hosting mode (inherited from `HostOptions`; see `HostingModes`) |
| `LocalPort` | `int?` | `null` | Listening port. When set, `UseWebHostOptions()` replaces the app's URLs with `http://*:{port}`: plain HTTP on every network interface. Behind a reverse proxy on the same machine, leave it unset and set `urls` to `http://localhost:{port}`; for HTTPS, set `urls` (or Kestrel endpoints) instead |
| `SelfHosting` | `bool` | `false` | Flags the app as self-hosted (e.g. Kestrel / Windows Service) |
| `EnableSwagger` | `bool` | `true` | A flag for the app's own startup code; no Regira code reads it. An app that maps Swagger (or OpenAPI) when it is `true` publishes its API description in every environment: set it to `false` in production settings, or test `app.Environment.IsDevelopment()` too |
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
    ServiceAccount     = @"NT AUTHORITY\LocalService",   // not set: LocalSystem
    InstallFilename    = "install.bat",
    UninstallFilename  = "uninstall.bat"
});
```

Writes `install.bat` / `uninstall.bat` next to the entry assembly, which register the app with `sc.exe` and remove it
again. The installer only writes the scripts: the host must also call `UseWindowsService()` to run as a service.
`Microsoft.Extensions.Hosting.WindowsServices` comes with `Regira.System.Hosting`.

- `install.bat` stores the service's path in quotes (`binPath= "\"…\MyApi.exe\""`), so a folder name with a space is
  never read as a shorter path, sets the service to start automatically and to restart after a failure, and starts it.
  When `sc.exe create` fails (the service exists, or the prompt is not elevated) it stops there, with `sc.exe`'s exit
  code. Both scripts call `sc.exe` from `%SystemRoot%\System32`, never from the current folder, and run nothing when
  `SystemRoot` is not set. Run them from an elevated Command Prompt.
- The service runs as `ServiceAccount`; not set, as LocalSystem, which has full control of the machine. A service that
  needs no more than its own folder, a port and the network runs as `NT AUTHORITY\LocalService` (anonymous on the
  network), `NT AUTHORITY\NetworkService` (the computer's account on the network), or its own virtual account
  `NT SERVICE\MyApi`; give that account read access to the app's folder and write access to what the app writes. The
  script carries no password: an account that needs one is set after the install, with `sc.exe config`.
- A service starts in `System32`, so a relative path such as `logs/` points there, where LocalService may not write: a
  file log can be lost without an error. Call `Directory.SetCurrentDirectory(AppContext.BaseDirectory)` beside
  `UseWindowsService()`, inside the same `if`, or use absolute paths.
- The service name, the account and the executable's name are written only as printable ASCII. A service name or
  account holding `"`, `%`, `!`, `^` or any other character, a service name holding `/` or `\`, an account with more
  than one `\`, or an executable name holding `"` or a non-ASCII character writes no script. The install folder itself
  may hold any character.
- Install the app in a folder only administrators can change, such as one under `Program Files`: whoever can change
  the folder can change what the service runs.
- The scripts are written when the app starts other than as a service, and left alone while `install.bat` exists, unless
  it is the script an earlier version wrote, unchanged: that one is replaced, with its `uninstall.bat`. A start as a
  Windows service writes nothing. Writing never stops the app: a value the scripts cannot carry, a folder the process
  may not write, or another instance writing at the same moment is logged as a warning, and the app starts. Each
  script is written beside its path and moved into place, so a file or link already at the path is replaced, never
  written through.

A service installed by a script from version 6.7.0 or earlier keeps an unquoted path, and starts on demand only, until it
is reinstalled (`uninstall.bat`, then the new `install.bat`) or set right from an elevated prompt; `sc.exe qc` then
shows the path in quotes. In a Command Prompt (`cmd.exe`):

```bat
sc.exe config "MyApi" binPath= "\"C:\Program Files\MyApi\MyApi.exe\"" start= auto
sc.exe qc "MyApi"
```

In PowerShell (Windows PowerShell 5.1 and PowerShell 7) the same line goes through `cmd.exe`, in single quotes:
PowerShell passes the `\"` pairs to `sc.exe` differently, and the path ends up unquoted or split.

```powershell
cmd.exe /d /c 'sc.exe config "MyApi" binPath= "\"C:\Program Files\MyApi\MyApi.exe\"" start= auto'
sc.exe qc "MyApi"
```

---

## Overview

1. [Index](../README.md) — Overview, projects, and installation
1. [Process Execution](processes.md) — Running commands and executables, capturing their output
1. **[Hosting](hosting.md)** — `WebHostOptions`, background task queues, Windows Service installer
1. [Scheduling](scheduling.md) — Jobs that run now, later or on a cron schedule, on the built-in backend, Quartz or Hangfire
1. [Project Files](projects.md) — Parsing and managing `.csproj` files

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).

# Regira DAL — MySQL

Regira DAL.MySQL provides MySQL/MariaDB connectivity via Dapper, plus backup/restore via MySqlBackup.NET.

## Projects

| Project | Package | Backend | CRUD | Backup / Restore |
|---------|---------|---------|------|-----------------|
| `DAL.MySQL` | `Regira.DAL.MySQL` | MySQL / MariaDB | via Dapper | — |
| `DAL.MySQL.MySqlBackup` | `Regira.DAL.MySQL.MySqlBackup` | MySQL / MariaDB | — | ✓ (MySqlBackup.NET) |

## Installation

```xml
<PackageReference Include="Regira.DAL.MySQL"             Version="6.*" />
<PackageReference Include="Regira.DAL.MySQL.MySqlBackup" Version="6.*" />
```

---

## MySqlSettings

| Property | Type | Description |
|----------|------|-------------|
| `Host` | `string` | Hostname |
| `DatabaseName` | `string` | Target database |
| `Port` | `string` | Default `"3306"` |
| `Username` | `string?` | Auth username. Left out, it stays out (`MySqlDefaults.Username`, `null` by default, fills one in) |
| `Password` | `string?` | Auth password. Left out, it stays out (`MySqlDefaults.Password`, `null` by default, fills one in) |
| `ConnectionOptions` | `IDictionary<string, string>` | Every other connection-string key — TLS (`SslMode`, `SslCa`, `SslCert`, `SslKey`, `TlsVersion`), timeouts, load balancing — written into the connection string as given. The properties above hold the server, port, database, user and password: one of them set here with another value makes `BuildConnectionString` throw `ArgumentException` |

```csharp
var settings = new MySqlSettings("localhost", "mydb", username: "root", password: "pass");
string cs    = settings.BuildConnectionString();
```

`MySqlSettings.FromConnectionString` keeps every key of the connection string: the five above as properties, the
rest in `ConnectionOptions`, each with the value MySqlConnector reads (a key written twice, or under two spellings,
keeps the last). A connection built from the settings — by `SQLDumpManager`, `MySqlBackupService` and
`MySqlRestoreService` too — has every key of the connection string, its TLS settings included. Without a TLS key,
MySqlConnector's own default applies (`SslMode=Preferred`: encrypted when the server offers it, its certificate not
verified). The connections a dump's or backup's statements run on — `SQLDumpManager`'s and `MySqlRestoreService`'s —
always have `AllowLoadLocalInfile=false`, so those statements never read a file of this machine, whatever the
connection string allows. Everything runs in this process: no client tool starts, and neither `MYSQL_*` variables nor
option files (`my.cnf`) are read.

`ConnectionOptions` is written into the connection string as it is, so it is configuration of the same trust as a
connection string: fill it from configuration, never from a request. It survives configuration binding and a
System.Text.Json round trip.

```csharp
var settings = MySqlSettings.FromConnectionString(
    "Server=db.example.com;Database=shop;User ID=app;Password=pass;SslMode=VerifyFull;SslCa=/etc/ssl/db-ca.pem");

// or by hand
var byHand = new MySqlSettings("db.example.com", "shop", username: "app", password: "pass")
{
    ConnectionOptions = { ["SslMode"] = "VerifyFull", ["SslCa"] = "/etc/ssl/db-ca.pem" }
};
```

## MySqlCommunicator

Extends `DbCommunicator<MySqlConnection>` (Dapper). Execute raw queries via the underlying `DbConnection`.

<!-- no-compile -->
```csharp
var comm = new MySqlCommunicator(settings.BuildConnectionString());
var rows = await comm.OpenDbConnection.QueryAsync<Product>("SELECT * FROM products");
```

## SQLDumpManager

Corrects query ordering in a SQL dump file to ensure foreign key constraints are satisfied during restoration. It
runs the dump's queries against a temporary database on the server the settings name, connecting with the settings'
TLS options.

```csharp
var settings = new MySqlSettings("localhost", "mydb", username: "root", password: "pass");
string sqlDumpContent = await File.ReadAllTextAsync("dump.sql");

var mgr = new SQLDumpManager(settings, null); // null splitter → SQLDumpManager.DefaultSplitter
mgr.OnAction += (msg, data) => Console.WriteLine(msg);

var result = await mgr.CorrectQuerySequence(sqlDumpContent);
// result.Output  — corrected SQL
// result.Failed  — queries that could not be ordered
```

## MySqlBackupService / MySqlRestoreService

Stream-based — no temp files. `ConnectionString` wins when both it and `DbSettings` are set; either way the
connection keeps every TLS key it holds. A backup is MySqlBackup.NET's default export as SQL text: per table `DROP TABLE IF EXISTS`, `CREATE TABLE` and its `INSERT`s, so a restore replaces every table the dump holds and leaves other tables alone. The returned file has no `ContentType`: store it as `application/sql`.

```csharp
var settings = new MySqlSettings("localhost", "mydb", username: "root", password: "pass");
var options  = new MySqlBackupOptions { DbSettings = settings };

IMemoryFile backup = await new MySqlBackupService(options).Backup();
await new MySqlRestoreService(options).Restore(backup);
```

## Backup/Restore contracts

Both services implement the shared contracts from [Common](https://regira.github.io/Regira-Packages/src/Common#dal-abstractions):

```csharp
public interface IDbBackupService  { Task<IMemoryFile> Backup(); }
public interface IDbRestoreService { Task Restore(IMemoryFile file); }
```

## Overview

1. **[Index](https://regira.github.io/Regira-Packages/src/DAL.MySQL/)** — Settings, communicator, backup/restore
1. [Examples](https://regira.github.io/Regira-Packages/src/DAL.MySQL/docs/examples.html) — Connect, query, backup, and restore, backup over TLS

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).

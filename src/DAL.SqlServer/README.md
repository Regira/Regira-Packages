# Regira DAL — SQL Server

Regira DAL.SqlServer provides SQL Server backup/restore through the server's own `BACKUP DATABASE` / `RESTORE DATABASE` (settings, options, and backup/restore services — no CRUD or communicator surface). No client tools are needed: both statements run over an ordinary connection.

## Projects

| Project | Package | Backend | CRUD | Backup / Restore |
|---------|---------|---------|------|-----------------|
| `DAL.SqlServer` | `Regira.DAL.SqlServer` | SQL Server | — | ✓ (native `.bak`) |

## Installation

```xml
<PackageReference Include="Regira.DAL.SqlServer" Version="6.*" />
```

---

## SqlServerSettings

| Property | Type | Description |
|----------|------|-------------|
| `Host` | `string` | Server name, `host\instance` or `(localdb)\MSSQLLocalDB`; default `"localhost"` |
| `DatabaseName` | `string?` | Target database |
| `Username` | `string?` | SQL login; `null` connects with Windows authentication |
| `Password` | `string?` | SQL login password |
| `Port` | `string` | Default `"1433"`; any other port is appended as `host,port` |
| `UseSecure` | `bool` | Require an encrypted connection; default `false` |
| `TrustServerCertificate` | `bool` | Accept the server's certificate without validating it |
| `UseStrictEncryption` | `bool` | `Encrypt=Strict` — TLS before the login (TDS 8.0, SQL Server 2022) — instead of `Mandatory` |
| `ConnectionOptions` | `IDictionary<string, string>` | Every other connection-string key — `HostNameInCertificate`, `Server Certificate`, `Server SPN`, `Authentication`, `Application Intent`, `MultiSubnetFailover`, timeouts — written into the connection string as given. The properties above hold the server, database, user, password, `Integrated Security`, `Encrypt` and `TrustServerCertificate`: one of them set here with another value (`Encrypt=Strict` beside `UseStrictEncryption = false`) makes `BuildConnectionString` throw `ArgumentException` |

```csharp
var settings = new SqlServerSettings("localhost", "shop", "sa", "pass");
string cs    = settings.BuildConnectionString();
```

`SqlServerSettings.FromConnectionString` keeps every key of the connection string: the properties above, and the rest
in `ConnectionOptions`, each with the value Microsoft.Data.SqlClient reads (a key written twice, or under two
spellings, keeps the last). A backup or restore connects with every key of the connection string, as the same
identity. Settings built by hand without `UseSecure` connect with `Encrypt=Optional`; a connection string without
`Encrypt` gets Microsoft.Data.SqlClient's own default, `Encrypt=Mandatory`.

`ConnectionOptions` is written into the connection string as it is, so it is configuration of the same trust as a
connection string: fill it from configuration, never from a request. It survives configuration binding and a
System.Text.Json round trip.

```csharp
var settings = SqlServerSettings.FromConnectionString(
    "Server=db01.example.com;Database=shop;Integrated Security=true;Encrypt=Strict;HostNameInCertificate=db.example.com");

// or by hand
var byHand = new SqlServerSettings("db01", "shop", "app", "pass")
{
    UseSecure         = true,
    ConnectionOptions = { ["HostNameInCertificate"] = "db.example.com" }
};
```

The other authentication modes (Microsoft Entra ID, a managed identity) are kept the same way: with an
`Authentication` key, the settings add neither Windows authentication nor an empty password.
`Microsoft.Data.SqlClient` 7 ships those `Authentication=Active Directory …` modes in a separate package, so the
application also references `Microsoft.Data.SqlClient.Extensions.Azure`.

## SqlServerBackupService / SqlServerRestoreService

Both work on the database named in the connection (`Database` / `Initial Catalog`).

```csharp
var options = new SqlServerOptions
{
    DbSettings      = new SqlServerSettings("localhost", "shop", "sa", "pass"),
    BackupDirectory = @"D:\SqlBackups",
    Overwrite       = true
};

// second parameter: an optional ILogger<SqlServerBackupService> (ILogger<SqlServerRestoreService> for the restore)
IMemoryFile backup = await new SqlServerBackupService(options).Backup();
await new SqlServerRestoreService(options).Restore(backup);
```

### The backup directory

SQL Server writes and reads the `.bak` file itself: on its own file system, under its own service account. `BackupDirectory` is therefore required, and it must be reachable from both sides — SQL Server's service account and this process each need read and write access.

`BackupDirectory` is the path as SQL Server sees it. `LocalBackupDirectory` is the same directory as this process sees it, and defaults to `BackupDirectory`, which is right when both run on one machine.

| SQL Server runs | `BackupDirectory` | `LocalBackupDirectory` |
|-----------------|-------------------|------------------------|
| On this machine | `D:\SqlBackups` | — |
| On another machine, folder shared | `D:\SqlBackups` | `\\db01\SqlBackups` |
| In a Linux container (`-v C:\sqlbackups:/var/opt/mssql/backup`) | `/var/opt/mssql/backup` | `C:\sqlbackups` |

The instance's own backup folder (`MSSQL\Backup`) usually admits only the service account and administrators, so an application can rarely read it. Every call uses a new file and deletes it afterwards; a file this process cannot delete is left in place with a logged warning. When a backup cannot be read because `LocalBackupDirectory` does not lead to it, the `IOException` names the file SQL Server wrote in `BackupDirectory`, which this process cannot delete either.

### Backup

`Backup()` takes a copy-only full backup, so the differential base and log chain of a scheduled backup plan are left untouched. The returned file holds the whole `.bak` in memory.

### Restore

`Restore(file)` connects through `master` and creates the target database from the backup:

- An existing target database throws, unless `Overwrite = true`: then it is taken offline, rolling back its open sessions, and dropped. That happens only after SQL Server has read the backup's file list, so a file it cannot open never costs you the existing database. Offline, no application can reconnect before the drop; SQL Server keeps an offline database's files, and the restore overwrites them where they sit at the paths below; a file elsewhere is left where it is.
- The data and log files go to the server's default data and log directories, named after the target database (`shop_staging.mdf`, `shop_staging_log.ldf`), so a backup restores under a new name beside its source.
- A planned file that belongs to another database — one renamed, or taken offline — fails the restore before anything is dropped. A target that did not exist is restored without `REPLACE`, so a stray file at a planned path fails the restore rather than being overwritten.

`Exists` checks for a database on an open connection:

<!-- no-compile -->
```csharp
bool exists = await restoreService.Exists(connection, "shop_staging");
```

Neither service joins an ambient `TransactionScope`: SQL Server refuses to back up or restore inside a transaction. Backup needs `db_backupoperator` (or `db_owner`) on the database; restore needs `dbcreator`.

## Backup/Restore contracts

Both services implement the shared contracts from [Common](https://regira.github.io/Regira-Packages/src/Common#dal-abstractions):

```csharp
public interface IDbBackupService  { Task<IMemoryFile> Backup(); }
public interface IDbRestoreService { Task Restore(IMemoryFile file); }
```

## Overview

1. **[Index](https://regira.github.io/Regira-Packages/src/DAL.SqlServer/)** — Settings, the backup directory, backup and restore
1. [Examples](https://regira.github.io/Regira-Packages/src/DAL.SqlServer/docs/examples.html) — Copy a database under a new name, archive a backup and restore it later

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).

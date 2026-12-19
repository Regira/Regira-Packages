# Regira DAL — PostgreSQL

Regira DAL.PostgreSQL provides PostgreSQL backup/restore via `pg_dump`/`pg_restore` (settings, options, and backup/restore services — no CRUD or communicator surface).

## Projects

| Project | Package | Backend | CRUD | Backup / Restore |
|---------|---------|---------|------|-----------------|
| `DAL.PostgreSQL` | `Regira.DAL.PostgreSQL` | PostgreSQL | — | ✓ (pg_dump) |

## Installation

```xml
<PackageReference Include="Regira.DAL.PostgreSQL" Version="6.*" />
```

---

## PgSettings

| Property | Type | Description |
|----------|------|-------------|
| `Host` | `string` | Hostname |
| `DatabaseName` | `string` | Target database |
| `Username` | `string?` | Auth username. Left out, here or in a connection string, it stays out: Npgsql and the tools take `PGUSER`, else the account's name. `PgDefaults.Username` fills one in for every settings object that has none (`null` by default) |
| `Password` | `string?` | Auth password. Left out, it stays out: Npgsql and the tools take `PGPASSWORD`, else the `.pgpass` file, else none. `PgDefaults.Password` fills one in (`null` by default) |
| `Port` | `string` | Default `"5432"` |
| `ConnectionOptions` | `IDictionary<string, string>` | Every other connection-string key — TLS (`SSL Mode`, `Root Certificate`, `SSL Certificate`, `SSL Key`), `Target Session Attributes`, `Options`, `Timeout` — written into the connection string as given. The properties above hold the host, port, database, user and password: one of them set here with another value makes `BuildConnectionString` throw `ArgumentException` |

```csharp
var settings = new PgSettings("localhost", "mydb", "postgres", "pass");
```

`PgSettings.FromConnectionString` keeps every key of the connection string: the five above as properties, the rest
in `ConnectionOptions`, each with the value Npgsql reads (a key written twice, or under two spellings, keeps the last).
The restore's own connection to the maintenance database is the connection string's, every key included; `pg_dump`
and `pg_restore` connect with the same TLS, certificates, authentication and target as the app (see below). Without a
TLS key, the drivers' own default applies (Npgsql `SSL Mode=Prefer`, libpq `sslmode=prefer`: encrypted when the
server offers it, its certificate not verified).

`ConnectionOptions` is written into the connection string as it is, so it is configuration of the same trust as a
connection string: fill it from configuration, never from a request. It survives configuration binding and a
System.Text.Json round trip.

```csharp
var settings = PgSettings.FromConnectionString(
    "Host=pg.example.com;Database=shop;Username=backup;Password=pass;SSL Mode=VerifyFull;Root Certificate=/etc/ssl/pg-ca.pem");

// or by hand
var byHand = new PgSettings("pg.example.com", "shop", "backup", "pass")
{
    ConnectionOptions = { ["SSL Mode"] = "VerifyFull", ["Root Certificate"] = "/etc/ssl/pg-ca.pem" }
};
```

### What the tools are told

`pg_dump` and `pg_restore` take their connection settings from libpq's environment variables, set on the process
they run in. They get the password, and the settings that protect or target the connection:

| Connection-string key | Environment variable |
|-----------------------|----------------------|
| `SSL Mode` | `PGSSLMODE` (`disable`, `allow`, `prefer`, `require`, `verify-ca`, `verify-full`); `prefer` when the connection string has none |
| `Root Certificate` | `PGSSLROOTCERT` |
| `SSL Certificate` / `SSL Key` | `PGSSLCERT` / `PGSSLKEY` |
| `SSL Negotiation` | `PGSSLNEGOTIATION` |
| `GSS Encryption Mode` | `PGGSSENCMODE` |
| `Channel Binding` | `PGCHANNELBINDING` |
| `Kerberos Service Name` | `PGKRBSRVNAME` |
| `Require Auth` | `PGREQUIREAUTH`, in libpq's spelling (`ScramSHA256` becomes `scram-sha-256`) |
| `Target Session Attributes` | `PGTARGETSESSIONATTRS`; `prefer-primary`, which libpq does not have, is left out: with a host list the tools are given only the server Npgsql chose by it (see below) |
| `Passfile` | `PGPASSFILE` |
| `Timeout` | `PGCONNECT_TIMEOUT` |

- **The host's `PG…` variables do not reach the tools.** Every `PG…` variable this process inherited is removed
  from the tools' environment — `PGSERVICE`, `PGSSLMODE`, `PGHOSTADDR`, `PGOPTIONS` and the rest — so neither a
  service file nor a machine-wide setting overrides or redirects them. Where the connection string leaves one of
  them unset, the variables Npgsql itself reads are passed on, as Npgsql uses them: `PGSSLROOTCERT`, `PGSSLCERT`,
  `PGSSLKEY`, `PGPASSFILE`, `PGSSLNEGOTIATION`, `PGGSSENCMODE`, `PGREQUIREAUTH` and `PGTARGETSESSIONATTRS`. Removing
  inherited variables needs an `IProcessHelper` that honours a `null` value, as `ProcessHelper` does.
- `SSL Mode=VerifyFull` or `VerifyCA` trusts the root certificate Npgsql trusts: the `Root Certificate`, else the
  file `PGSSLROOTCERT` names, else `root.crt` in the PostgreSQL folder of the user's profile
  (`%APPDATA%\postgresql\root.crt`, `~/.postgresql/root.crt`) when it exists. Only without any of them does Npgsql
  verify against the system's trusted roots; the tools then get `PGSSLROOTCERT=system`, which needs libpq 16 or later
  (an older `pg_dump` fails to connect rather than skip the check).
- What is refused fails the backup or restore with `NotSupportedException` before anything is done to the server or
  to a file: `SSL Mode=VerifyCA` with no root certificate at all (libpq has no system-roots mode for it),
  `Check Certificate Revocation=true` (libpq checks only against a CRL file), an unknown `Require Auth` method, and a
  TLS or authentication key a later Npgsql adds that is not known here.
- Not passed on: settings that shape only this process's connections and sessions — pooling, keepalive, buffer sizes,
  `Command Timeout`, `Search Path`, `Client Encoding` (it would set the dump's encoding), `Options`, `Timezone`,
  `Application Name`, `Include Error Detail`, `Log Parameters` — and keys Npgsql itself ignores
  (`Trust Server Certificate`, `Internal Command Timeout`, `Load Table Composites`, `Server Compatibility Mode`).
  `SSL Password` has no libpq variable, so an encrypted client key is refused with `NotSupportedException` before
  a tool starts: OpenSSL would ask for its passphrase on the terminal, where a tool started from a console waits for
  good. This covers the key libpq would load, `SSL Key` or `PGSSLKEY` or `postgresql.key` in the profile's PostgreSQL
  folder, whenever there is a client certificate to load it with and `SSL Mode` is not `Disable`; an unencrypted key
  needs no password. Give the tools an unencrypted key, readable by the account that runs them only.
- **A host list resolves to one server.** With `Host=db01,db02`, every step of one backup or restore goes to the
  server the application's own connection reaches by `Target Session Attributes` and `Load Balance Hosts`: a restore
  opens its maintenance connection, and creates, drops and renames databases and runs `pg_restore` on the server that
  connection reached; a backup opens a connection to the source database first and runs `pg_dump` against the server
  it reached, so with `prefer-primary` it reads from the primary when one answers, and with `prefer-standby` or
  `Load Balance Hosts=true` from the server Npgsql picked. The tools get that host and port alone.

## PgBackupService / PgRestoreService

Requires `pg_dump` / `pg_restore` executables. Supports schema-specific backups.

```csharp
var settings = new PgSettings("localhost", "mydb", "postgres", "pass");
IProcessHelper processHelper = new ProcessHelper();   // Regira.System

var options = new PgOptions
{
    DbSettings     = settings,
    ToolsDirectory = "/usr/lib/postgresql/16/bin",
    BackupSchemas  = ["public", "reports"],
    Overwrite      = true
};

IMemoryFile backup = await new PgBackupService(options, processHelper).Backup();
await new PgRestoreService(options, processHelper).Restore(backup);
```

Both services start `pg_dump` / `pg_restore` directly, without a shell in between, so they run on Windows,
Linux and macOS alike, and a database, user or schema name reaches the tool exactly as written. An
`IProcessHelper` of your own sees `ExecuteFile` rather than `ExecuteCommand`.

The password reaches the tools through the process environment (`PGPASSWORD`), never through the arguments —
`ProcessHelper` sets it on the process itself. A custom `IProcessHelper` has to override the environment
overload of `ExecuteFile` to pass it on; the default implementation throws `NotSupportedException` rather than
start the tool without it.

## PgOptions

| Property | Type | Description |
|----------|------|-------------|
| `DbSettings` | `PgSettings?` | Connection details, or use `ConnectionString` |
| `ConnectionString` | `string?` | Alternative to `DbSettings` |
| `ToolsDirectory` | `string` | Where `pg_dump` / `pg_restore` live |
| `BackupSchemas` | `ICollection<string>?` | Backup these schemas only — each name matched exactly, case and all; a schema that does not exist fails the backup |
| `Overwrite` | `bool` | Replace the target database if it exists |
| `MaintenanceDatabase` | `string?` | Database to create/drop from, default `postgres` |

`Restore` creates the databases itself, connecting to `MaintenanceDatabase` with the same settings to do so —
`CREATE DATABASE` cannot run from a connection to the database it creates. The backup is restored into a new
database of its own (`regira_restore_` and 32 hex digits), which takes the target's name only once `pg_restore`
succeeded: a restore that fails drops it again and leaves the target as it was, data and all. When the target already
exists, `Overwrite` then drops it and renames the restored database to it (so anything the backup does not contain is
lost); without `Overwrite` the restore fails before anything is created. While the backup is restored, the server holds
both databases, so it needs the room for both. A failure after the new database was created (`pg_restore`, or the
drop of the target) drops it again; should that drop fail too, or the rename, the exception names the new database,
which then holds the restored data. The maintenance connection never joins an ambient `TransactionScope`, inside which
PostgreSQL refuses to create or drop a database.

Every restore needs a role that may create databases (`CREATEDB`; no grant on a tablespace: the database is created
in the template's). `Overwrite` onto an existing database also needs PostgreSQL 13 or later and a role that may drop
the target (its owner, a member of the owner's role, or a superuser) and end the sessions on it (superuser, a member of
their role, or `pg_signal_backend` for a session that is no superuser's). Both are checked before anything is created,
and the restore fails naming the restoring role or the sessions' roles; a session opened after that check makes the drop fail,
and the restore then drops the database it created. It ends those sessions (`DROP DATABASE … WITH (FORCE)`)
and clears the Npgsql pools of connections this process opened from a connection string, so an app can restore its
own database while it runs:

- a query running on the target at that moment fails;
- a pool the clear does not reach, an `NpgsqlDataSource` of the app's own (`AddNpgsqlDataSource`, or EF Core's
  `UseNpgsql` with `MapEnum` or a plugin) or another process, fails its next query once, unless you call its
  `Clear()` after the restore;
- the app keeps the old database while `pg_restore` runs, and writes it makes then are lost with it; between the drop
  and the rename, a moment, it sees the database missing.

The three database operations are also available on their own, against a connection to any *other*
database on the same server. `Drop` ends no session: PostgreSQL refuses it while other sessions are connected.

<!-- no-compile -->
```csharp
bool exists = await pgRestore.Exists(connection, "staging-db");
await pgRestore.Drop(connection, "staging-db");
await pgRestore.Create(connection, "staging-db");
```

## BackupRestoreManager

Standalone manager — useful when you want both backup and restore from the same object. `Backup` writes the dump
to a new file next to the target and moves it into place only once `pg_dump` succeeded, so a failed or refused backup
leaves a file already at that path as it was. This process creates that file itself, exclusively, under a name no
other process can predict:

- on Linux and macOS it is readable and writable by its owner alone (`0600`); when it replaces a file, it takes that
  file's mode, so a backup restricted to its owner stays so, and one readable by a group stays so;
- on Windows a new backup takes the ACL the folder passes on, and one that replaces a file keeps that file's own ACL
  and attributes;
- a target that is a symbolic link is replaced by a regular file, not written through;
- a file or link already at the temporary path fails the backup and is left alone, and the temporary file is removed
  when the backup fails.

```csharp
var settings = new PgSettings("localhost", "mydb", "postgres", "pass");
var options  = new PgOptions { DbSettings = settings, ToolsDirectory = "/usr/lib/postgresql/16/bin" };
IProcessHelper processHelper = new ProcessHelper();   // Regira.System

var mgr = new BackupRestoreManager(processHelper, options);
mgr.Backup(settings, "source-db", "/backups/snapshot.dump");   // synchronous (void)
// overwrite: restores into a new database, then ends target-db's sessions, drops it and renames the new one to it
await mgr.Restore(settings, "target-db", "/backups/snapshot.dump", overwrite: true);
```

## Backup/Restore contracts

Both services implement the shared contracts from [Common](https://regira.github.io/Regira-Packages/src/Common#dal-abstractions):

```csharp
public interface IDbBackupService  { Task<IMemoryFile> Backup(); }
public interface IDbRestoreService { Task Restore(IMemoryFile file); }
```

## Overview

1. **[Index](https://regira.github.io/Regira-Packages/src/DAL.PostgreSQL/)** — Settings, backup/restore, and BackupRestoreManager
1. [Examples](https://regira.github.io/Regira-Packages/src/DAL.PostgreSQL/docs/examples.html) — Schema-specific backup, copying a database, managing it yourself, backup over TLS

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).

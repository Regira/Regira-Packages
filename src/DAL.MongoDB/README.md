# Regira DAL — MongoDB

Regira DAL.MongoDB provides lightweight MongoDB connectivity using the MongoDB Driver, plus backup/restore via `mongodump`/`mongorestore`.

## Projects

| Project | Package | Backend | CRUD | Backup / Restore |
|---------|---------|---------|------|-----------------|
| `DAL.MongoDB` | `Regira.DAL.MongoDB` | MongoDB | via MongoDB Driver | ✓ (mongodump) |

## Installation

```xml
<PackageReference Include="Regira.DAL.MongoDB" Version="6.*" />
```

---

## MongoSettings

| Property | Type | Description |
|----------|------|-------------|
| `Host` | `string` | Hostname / replica set |
| `DatabaseName` | `string` | Target database. Required by `MongoCommunicator` and every repository; in a connection string it is the path, `mongodb://host:27017/mydb` |
| `Port` | `string` | Port (default `27017`) |
| `Username` | `string?` | Auth username |
| `Password` | `string?` | Auth password |
| `AuthenticationDatabase` | `string?` | `authSource` — the database holding the credentials, when that is not `DatabaseName`. Left empty, MongoDB resolves it itself: `DatabaseName`, or `admin` when no database is named |
| `UseSecure` (UseTls) | `bool` | TLS/SSL. Off unless set (`MongoDefaults.UseTls` is `false`) |
| `UseSrv` | `bool` | The `mongodb+srv://` scheme, where DNS supplies the hosts and the port |
| `UriOptions` | `IList<KeyValuePair<string, string>>` | Every other connection-string option — `authMechanism`, `replicaSet`, `directConnection`, `readPreference`, `tlsCAFile`, … — in order and unescaped, a repeated one once per occurrence; an explicit `tls=false` is kept too, and left out while `UseSecure` is on |

```csharp
var settings = new MongoSettings("localhost", "mydb");
// or parse from connection string:
settings = MongoSettings.FromConnectionString("mongodb://user:pass@host:27017/mydb?authSource=admin");
```

A `Username` makes every connection an authenticated one — the communicator's and `mongodump`/`mongorestore`'s alike. Options kept in `UriOptions` reach both as well, so an X.509 login or a replica set reached through one member connects the way the connection string says.

`BuildConnectionString()` composes the URI back, percent-encoding the credentials and every option; `BuildConnectionString(includePassword: false)` composes the same URI without the password, for a caller that passes the password through a channel of its own.

## MongoCommunicator

```csharp
var settings = new MongoSettings("localhost", "mydb");
var comm = new MongoCommunicator(settings);
var names = comm.ListCollectionNames();   // IAsyncEnumerable<string>
```

The underlying `IMongoDatabase` (`Database`) is `protected internal` — it is not accessible on the communicator from consumer code, only from repository classes derived from `MongoDbRepositoryBase<TEntity>`.

## MongoDbRepositoryBase\<TEntity\>

Extend this to build a repository (`TEntity` must be a class with a parameterless constructor). The base constructor takes the communicator, an `ISerializer`, id accessor delegates, and an optional collection name. Override `GetFilter()`, `SortResult()`, and `PageResult()` for custom queries.

The defaults: `GetFilter` matches `id` only (as an `ObjectId` when it parses as one), and `List` and `Count` both apply it;
`SortResult` keeps the stored order; `PageResult` reads `page` and `pageSize`, where `page` is zero-based (it skips
`page × pageSize` documents); the collection is named `typeof(TEntity).FullName` unless you pass a name; `Save` of an item
without an id inserts it and sets its id to the generated `_id`.

The entity is stored as the JSON the `ISerializer` writes, so a filter or a sort names a field the way that serializer does: camelCase with `Regira.Serializing.Newtonsoft`. The search object reaches the overrides as a dictionary whose keys are read regardless of case. With Newtonsoft's defaults a `bool` is stored as `1`/`0` and a date as an ISO-8601 string, not a BSON date: compare dates as strings of one format, or store a numeric copy (Unix milliseconds) for range filters and sorting.

```csharp
public class Product
{
    public string? Id { get; set; }
    public string? Name { get; set; }
}

public class ProductRepository(MongoCommunicator comm, ISerializer serializer)
    : MongoDbRepositoryBase<Product>(
        comm,
        serializer,
        getIdFunc: p => p.Id,
        setIdAction: (p, id) => p.Id = id,
        collectionName: "products")
{
    protected override FilterDefinition<BsonDocument> GetFilter(IDictionary<string, object?>? so)
    {
        var filter = base.GetFilter(so);
        if (so?.TryGetValue("name", out var name) == true && name != null)
        {
            filter &= Builders<BsonDocument>.Filter.Eq("name", name.ToString());
        }
        return filter;
    }
}
```

CRUD methods:

<!-- no-compile -->
```csharp
Task<TEntity?>             Details(object id)     // ArgumentException for a null or empty id
Task<IEnumerable<TEntity>> List(object? searchObject = null)
Task<long>                 Count(object? searchObject = null)   // the documents GetFilter matches, without paging
Task<long>                 Save(TEntity item)     // inserted (1) or modified count; no id inserts, an empty id throws ArgumentException
Task<long>                 Delete(TEntity item)   // deleted count; ArgumentException for a null or empty id
```

`Details`, `Delete` and a `Save` that names an id need a real one: a null or empty id would leave the filter empty, which matches the first document of the collection, so they throw `ArgumentException` before reaching the server.

## MongoBackupService / MongoRestoreService

Requires the `mongodump` / `mongorestore` executables of the [MongoDB Database Tools](https://www.mongodb.com/docs/database-tools/) 100.3.0 or later in `MongoOptions.ToolsDirectory`. Both services also take an `IProcessHelper` (e.g. `ProcessHelper` from `Regira.System`) to run those executables, and an optional `ILogger` that records the command without its password.

```csharp
var settings = new MongoSettings("mongo.example.com", "mydb", username: "app", password: "s3cret")
{
    AuthenticationDatabase = "admin"
};
var options = new MongoOptions
{
    DbSettings     = settings,
    ToolsDirectory = "/usr/bin"
};
IProcessHelper processHelper = new ProcessHelper();

IMemoryFile backup = await new MongoBackupService(options, processHelper).Backup();
await new MongoRestoreService(options, processHelper).Restore(backup);
```

### Authentication

The connection reaches the tool in a temporary YAML file it reads through `--config`, deleted again once the tool has run: the URI — username, `authSource` for `AuthenticationDatabase`, `tls=true` for `UseSecure`, and every `UriOptions` entry — and the password beside it. The tools take both on the command line as well, but a command line is readable by every other process on the machine for as long as the dump runs, and a URI can carry secrets of its own (`tlsCertificateKeyFilePassword`, an `AWS_SESSION_TOKEN` in `authMechanismProperties`). They accept the password nowhere else, reading no environment variable and answering their interactive prompt from the console rather than from stdin. The debug log names the host and the database, and nothing else of the URI. The file has a random name in the temporary folder, is created new (a file or link already at that path fails the backup), and is readable by this account only from the moment it exists: mode 0600 on Linux and macOS, an access list naming this account alone, with nothing inherited from the folder, on Windows. An administrator or root can still read it while the tool runs.

A `Password` without a `Username` is refused with an `ArgumentException`: there is nothing to authenticate as. So is a `Username` without a `Password`, which would leave the tool waiting at its prompt — unless `UriOptions` names an `authMechanism` that needs no password (`MONGODB-X509`, `MONGODB-AWS`, `GSSAPI`, `MONGODB-OIDC`).

Both services start the executable directly, without a shell in between, so an `IProcessHelper` of your own sees `ExecuteFile` rather than `ExecuteCommand`.

## Backup/Restore contracts

Both services implement the shared contracts from [Common](https://regira.github.io/Regira-Packages/src/Common#dal-abstractions):

```csharp
public interface IDbBackupService  { Task<IMemoryFile> Backup(); }
public interface IDbRestoreService { Task Restore(IMemoryFile file); }
```

## Overview

1. **[Index](https://regira.github.io/Regira-Packages/src/DAL.MongoDB/)** — Settings, communicator, repository, and backup/restore
1. [Examples](https://regira.github.io/Regira-Packages/src/DAL.MongoDB/docs/examples.html) — Connect, query, and backup

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).

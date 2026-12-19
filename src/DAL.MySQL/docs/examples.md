# Regira DAL.MySQL — Examples

## Example 1: Connect and query with Dapper

<!-- no-compile -->
```csharp
var settings = new MySqlSettings("localhost", "mydb", username: "root", password: "pass");
var comm     = new MySqlCommunicator(settings.BuildConnectionString());

comm.Open();
var orders = await comm.DbConnection.QueryAsync<Order>(
    "SELECT * FROM orders WHERE status = @status",
    new { status = "pending" });
comm.Close();
```

---

## Example 2: Backup and restore

<!-- no-compile -->
```csharp
var options = new MySqlBackupOptions { DbSettings = settings };

// Backup
IMemoryFile backup = await new MySqlBackupService(options).Backup();
await fileService.Save("backups/mysql-latest.sql", backup.GetBytes()!);   // plain SQL

// Restore to a different database
var restoreOptions = new MySqlBackupOptions
{
    DbSettings = new MySqlSettings("localhost", "mydb-staging", username: "root", password: "pass")
};
IMemoryFile snapshot = (await fileService.GetBytes("backups/mysql-latest.sql"))!.ToBinaryFile();
await new MySqlRestoreService(restoreOptions).Restore(snapshot);
```

---

## Example 3: Backup over a verified TLS connection

The backup connects as the connection string says: here TLS, with the server's certificate checked against the
given CA and host name.

```csharp
var options = new MySqlBackupOptions
{
    DbSettings = MySqlSettings.FromConnectionString(
        "Server=db.example.com;Database=shop;User ID=backup;Password=pass;SslMode=VerifyFull;SslCa=/etc/ssl/db-ca.pem")
};

IMemoryFile backup = await new MySqlBackupService(options).Backup();
```

---

## Overview

1. [Index](../README.md) — Settings, communicator, backup/restore
1. **[Examples](examples.md)** — Connect, query, backup, and restore, backup over TLS

using System.Text.RegularExpressions;
using Npgsql;
using NUnit.Framework;
using Regira.System;
using Regira.System.Abstractions;

namespace DAL.PostgreSQL.Testing;

/// <summary>
/// Stands in for <c>pg_dump</c> and <c>pg_restore</c>: reports success without starting a process, and captures the
/// executable, its arguments and the bytes of the backup file the arguments point at.
/// </summary>
/// <remarks>
/// Reading the file here is the point of the stub: the real tool opens the backup itself, so a restore
/// that still holds the file open (or has not flushed it) fails at exactly this moment.
/// </remarks>
public class CapturingProcessHelper : IProcessHelper
{
    public string? FileName { get; private set; }
    public string? Arguments { get; private set; }
    public string? SourcePath { get; private set; }
    public byte[]? SourceBytes { get; private set; }
    public IDictionary<string, string>? EnvironmentVariables { get; private set; }
    /// <summary>
    /// Exit code to report for the `pg_restore --list` call that reads the archive before the target database is
    /// touched. Non-zero stands in for a corrupt or truncated backup.
    /// </summary>
    public int ListExitCode { get; set; }
    /// <summary>
    /// Exit code to report for <c>pg_dump</c>. Zero writes <see cref="DumpBytes"/> to the file its <c>--file</c>
    /// argument names, as the tool does; non-zero leaves an empty file there, as the tool does when it fails after
    /// opening its output.
    /// </summary>
    public int DumpExitCode { get; set; }
    public byte[] DumpBytes { get; set; } = "PGDMP"u8.ToArray();
    /// <summary>
    /// Exit code to report for the restoring <c>pg_restore</c> call; non-zero stands in for a restore that fails
    /// halfway.
    /// </summary>
    public int RestoreExitCode { get; set; }
    /// <summary>
    /// Makes the restoring <c>pg_restore</c> call do what the real tool does with its arguments: connect to the host,
    /// port and database they name, with the password of its environment, and write there (a table
    /// <c>restored</c>). Where the server refuses (a standby, a missing database), it fails as the tool would.
    /// </summary>
    public bool RestoreToServer { get; set; }
    /// <summary>
    /// Runs while the restoring <c>pg_restore</c> call is under way, after the staging database exists: what another
    /// client does on the server in the meantime.
    /// </summary>
    public Action? DuringRestore { get; set; }
    /// <summary>
    /// The environment the started tool would see: this process's own, with the variables given added, and those given
    /// as null removed, as <see cref="ProcessHelper"/> starts it.
    /// </summary>
    public IDictionary<string, string>? ChildEnvironment { get; private set; }

    /// <summary>
    /// The services start the tools directly; a shell command would run through a generated <c>.bat</c>, which no
    /// platform but Windows can start.
    /// </summary>
    public IProcessOutput ExecuteCommand(string command, bool waitForOutput = false)
        => throw new AssertionException($"The tools must be started directly, not through a shell command: {command}");

    public IProcessOutput ExecuteFile(string filename, bool waitForOutput = false, string? arguments = null)
    {
        FileName = filename;
        Arguments = arguments;
        var isList = arguments?.StartsWith("--list") ?? false;
        if (filename.Contains("pg_dump") && Regex.Match(arguments ?? string.Empty, "--file \"([^\"]*)\"") is { Success: true } file)
        {
            File.WriteAllBytes(file.Groups[1].Value, DumpExitCode == 0 ? DumpBytes : []);
            if (DumpExitCode != 0)
            {
                return new ProcessOutput { ExitCode = DumpExitCode, Error = "pg_dump: error: connection failed" };
            }
        }
        // last quoted argument: the archive, for both pg_restore calls
        SourcePath = Regex.Matches(arguments ?? string.Empty, "\"([^\"]*)\"").LastOrDefault()?.Groups[1].Value;
        if (SourcePath != null && File.Exists(SourcePath) && !filename.Contains("pg_dump"))
        {
            SourceBytes = File.ReadAllBytes(SourcePath);
        }

        if (!isList && filename.Contains("pg_restore"))
        {
            DuringRestore?.Invoke();
            if (RestoreExitCode != 0)
            {
                return new ProcessOutput { ExitCode = RestoreExitCode, Error = "pg_restore: error: could not execute query" };
            }
            if (RestoreToServer)
            {
                return RestoreTo(arguments ?? string.Empty);
            }
        }

        return new ProcessOutput { ExitCode = isList ? ListExitCode : 0 };
    }

    private ProcessOutput RestoreTo(string arguments)
    {
        string Argument(string name) => Regex.Match(arguments, $"--{name} \"([^\"]*)\"").Groups[1].Value;
        var connectionString = new NpgsqlConnectionStringBuilder
        {
            Host = Argument("host"),
            Port = int.Parse(Argument("port")),
            Username = Argument("username"),
            Database = Argument("dbname"),
            Password = EnvironmentVariables != null && EnvironmentVariables.TryGetValue("PGPASSWORD", out var password) ? password : null,
            Pooling = false,
            Timeout = 5
        }.ConnectionString;
        try
        {
            using var cn = new NpgsqlConnection(connectionString);
            cn.Open();
            using var command = new NpgsqlCommand("CREATE TABLE restored (id int); INSERT INTO restored VALUES (1);", cn);
            command.ExecuteNonQuery();
            return new ProcessOutput { ExitCode = 0 };
        }
        catch (Exception ex)
        {
            return new ProcessOutput { ExitCode = 1, Error = $"pg_restore: error: {ex.Message}" };
        }
    }

    /// <summary>
    /// Overridden so the stub records the variables, the way <see cref="ProcessHelper"/> hands them to the process.
    /// Inheriting the default would throw for any variable given.
    /// </summary>
    public IProcessOutput ExecuteFile(string filename, IDictionary<string, string> environment, bool waitForOutput = false, string? arguments = null)
    {
        EnvironmentVariables = environment;
        var child = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .ToDictionary(e => (string)e.Key, e => (string)e.Value!, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in environment)
        {
            if (value is null)
            {
                child.Remove(key);
            }
            else
            {
                child[key] = value;
            }
        }
        ChildEnvironment = child;
        return ExecuteFile(filename, waitForOutput, arguments);
    }
}

using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Regira.System.Abstractions;

namespace Regira.System;

public class ProcessHelper : IProcessHelper
{
    public class Options
    {
        /// <summary>
        /// Folder in which <see cref="ExecuteCommand(string, bool)"/> creates, for each call, a folder of its own that
        /// only this account can open, holding the temporary .bat file; both are removed again. Created when missing,
        /// and left in place. Defaults to the system's temp folder.
        /// </summary>
        public string? TempFolder { get; set; }
        public Action<object, DataReceivedEventArgs>? OnOutputDataReceived { get; set; }
    }

    private readonly string _tempFolder;
    private readonly Action<object, DataReceivedEventArgs>? _onOutputDataReceived;
    /// <summary>
    /// ProcessHelper
    /// </summary>
    /// <param name="options"></param>
    public ProcessHelper(Options? options = null)
    {
        _tempFolder = options?.TempFolder ?? Path.GetTempPath();
        _onOutputDataReceived = options?.OnOutputDataReceived;
    }

    /// <summary>
    /// Runs <paramref name="command"/> as a Windows batch file and removes it again. Every call writes its script into a
    /// folder of its own, created new inside <see cref="Options.TempFolder"/> under a random name, whose access list
    /// names this account alone and inherits nothing (mode 0700 elsewhere), and holds the script open for reading until
    /// the process ends: another account that can write to the temp folder, or rename a folder above it, cannot change
    /// or replace the script while it runs. Concurrent calls on one instance never touch each other's script.
    /// </summary>
    public IProcessOutput ExecuteCommand(string command, bool waitForOutput = false)
        => ExecuteCommand(command, new Dictionary<string, string>(), waitForOutput);
    /// <inheritdoc cref="ExecuteCommand(string, bool)"/>
    public IProcessOutput ExecuteCommand(string command, IDictionary<string, string> environment, bool waitForOutput = false)
    {
        Directory.CreateDirectory(_tempFolder);
        var scriptFolder = Path.Combine(_tempFolder, $"regira-{RandomNumberGenerator.GetHexString(32, lowercase: true)}");
        CreateOwnerOnlyFolder(scriptFolder);
        var batFilePath = Path.Combine(scriptFolder, "command.bat");
        // @echo off, or cmd repeats every line of the script back on stdout before the command's own output —
        // noise when the output is captured, and a disclosure when a line carries a secret (`set PGPASSWORD=...`)
        try
        {
            using (var script = new FileStream(batFilePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(script))
            {
                writer.Write($"@echo off{Environment.NewLine}{command}");
            }
            // held open, for reading only, until the process ends: nobody can change, replace or delete the script, or
            // rename a folder above it to swap in another, while cmd reopens it before each line
            using (new FileStream(batFilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                return ExecuteFile(batFilePath, environment, waitForOutput);
            }
        }
        finally
        {
            // the script and its folder go whether or not the process ran
            try
            {
                Directory.Delete(scriptFolder, true);
            }
            catch (Exception)
            {
                // best effort — a failure to clean up must not replace what the command reported
            }
        }
    }
    /// <summary>
    /// Creates <paramref name="path"/> new (an existing folder or file there fails the call), open to this account only
    /// from the moment it exists.
    /// </summary>
    private static void CreateOwnerOnlyFolder(string path)
    {
        if (Directory.Exists(path) || File.Exists(path))
        {
            throw new IOException($"The script folder {path} exists already.");
        }
        if (OperatingSystem.IsWindows())
        {
            var security = new DirectorySecurity();
            // protected: nothing is inherited from the temp folder
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            new DirectoryInfo(path).Create(security);
        }
        else
        {
            Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public IProcessOutput ExecuteFile(string filename, bool waitForOutput = false, string? arguments = null)
        => ExecuteFile(filename, new Dictionary<string, string>(), waitForOutput, arguments);
    public IProcessOutput ExecuteFile(string filename, IDictionary<string, string> environment, bool waitForOutput = false, string? arguments = null)
    {
        // redirect when the caller wants the text back, and when a callback is waiting to be fed it
        var redirect = waitForOutput || _onOutputDataReceived != null;
        var startInfo = new ProcessStartInfo
        {
            FileName = filename,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = redirect,
            RedirectStandardError = redirect,
            Arguments = arguments ?? string.Empty
        };
        // set on the process itself, so a secret never reaches the generated script; a null value removes a variable
        // the process would otherwise inherit (set to null, it would reach the process as an empty value)
        foreach (var variable in environment)
        {
            if (variable.Value is null)
            {
                startInfo.Environment.Remove(variable.Key);
            }
            else
            {
                startInfo.Environment[variable.Key] = variable.Value;
            }
        }

        var process = new Process { StartInfo = startInfo };
        process.EnableRaisingEvents = true;

        // Line events rather than ReadToEnd: they are the only shape that can feed the caller's callback, and they
        // empty both pipes while the process is still running. Reading one stream to the end first leaves the other
        // unattended, and a process writing more than its buffer holds — a tool logging its progress to stderr, say —
        // then blocks on that write while we block on the stream it has finished with.
        var outputBuilder = new StringBuilder();
        var errorBuilder = new StringBuilder();
        if (redirect)
        {
            // the text is kept only when the caller asked for it: a callback alone must not hold a long run's output
            process.OutputDataReceived += (sender, e) =>
            {
                if (waitForOutput && e.Data != null)
                {
                    outputBuilder.AppendLine(e.Data);
                }

                process_OutputDataReceived(sender, e);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (waitForOutput && e.Data != null)
                {
                    errorBuilder.AppendLine(e.Data);
                }
            };
        }

        process.Start();
        try
        {
            if (redirect)
            {
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }

            // the parameterless overload also waits for the readers above to drain, so the text below is complete
            process.WaitForExit();

            return new ProcessOutput
            {
                Output = waitForOutput ? outputBuilder.ToString() : null,
                Error = waitForOutput ? errorBuilder.ToString() : null,
                ExitCode = process.ExitCode
            };
        }
        finally
        {
            process.Close();
        }
    }

    protected virtual void process_OutputDataReceived(object sender, DataReceivedEventArgs e)
    {
        _onOutputDataReceived?.Invoke(sender, e);
    }
}
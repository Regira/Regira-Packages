// Stands in for a system tool (copied as sc.exe or ping.exe) when a test runs a generated script with cmd.exe.
// Appends one line per call to the file ARGV_STUB_LOG names: the tool's name, then each argument as the C runtime
// splits the command line (the way sc.exe reads it), separated by tabs. Exits with 1073 ("the service exists") when
// ARGV_STUB_FAIL names the first argument, else 0.
var log = Environment.GetEnvironmentVariable("ARGV_STUB_LOG");
var tool = Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "?";
if (!string.IsNullOrEmpty(log))
{
    File.AppendAllText(log, string.Join('\t', new[] { tool }.Concat(args)) + Environment.NewLine);
}
return args.Length > 0 && string.Equals(args[0], Environment.GetEnvironmentVariable("ARGV_STUB_FAIL"), StringComparison.OrdinalIgnoreCase) ? 1073 : 0;

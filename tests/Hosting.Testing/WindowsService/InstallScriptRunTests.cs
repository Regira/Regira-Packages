using System.Diagnostics;
using System.Text;
using Regira.System.Hosting.WindowsService;

namespace Hosting.Testing.WindowsService;

/// <summary>
/// Runs the generated scripts with the real <c>cmd.exe</c>, with <c>SystemRoot</c> pointing at a folder whose
/// <c>System32</c> holds a stub for <c>sc.exe</c> and <c>ping.exe</c> that logs the arguments it receives. No service is
/// created, nothing runs elevated and nothing is written outside a temporary folder. Windows only.
/// </summary>
[TestFixture]
[NonParallelizable]
public class InstallScriptRunTests
{
    private string _root = null!;
    private string _log = null!;

    [SetUp]
    public void SetUp()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("The scripts run with cmd.exe.");
        }
        _root = Directory.CreateTempSubdirectory("svc-run-").FullName;
        var system32 = Directory.CreateDirectory(Path.Combine(_root, "System32")).FullName;
        var stub = Path.Combine(AppContext.BaseDirectory, "Hosting.Testing.ArgvStub");
        foreach (var extension in new[] { ".dll", ".runtimeconfig.json", ".deps.json" })
        {
            File.Copy(stub + extension, Path.Combine(system32, "Hosting.Testing.ArgvStub" + extension));
        }
        foreach (var tool in new[] { "sc.exe", "ping.exe", "timeout.exe" })
        {
            File.Copy(stub + ".exe", Path.Combine(system32, tool));
        }
        _log = Path.Combine(_root, "calls.log");
    }
    [TearDown]
    public void TearDown()
    {
        if (_root != null)
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // the folder is the app's: its characters reach sc.exe as they are, the path quoted
    [TestCase("a b")]
    [TestCase("R&D (x86) a)b")]
    [TestCase("100%PATH% done")]
    [TestCase("Hi! there!x! x^y ^^z")]
    [TestCase("a;b,c=d")]
    [TestCase("Ünïcødé 日本 é")]
    public void The_Install_Script_Hands_Sc_The_Quoted_Path_Of_Its_Own_Folder(string folderName)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, folderName)).FullName;

        var result = Run(folder, "install.bat", WindowsServiceHostExtensions.InstallScript("My Api", "MyApi", @"NT SERVICE\MyApi"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ExitCode, Is.Zero, result.Output + result.Error);
            Assert.That(result.Calls, Is.EqualTo(new[]
            {
                new[] { "sc", "create", "My Api", "binPath=", $"\"{Path.Combine(folder, "MyApi.exe")}\"", "start=", "auto", "obj=", @"NT SERVICE\MyApi" },
                new[] { "sc", "failure", "My Api", "actions=", "restart/60000/restart/60000/restart/60000", "reset=", "86400" },
                new[] { "sc", "start", "My Api" }
            }));
        }
    }

    [Test]
    public void The_Uninstall_Script_Stops_Waits_And_Deletes()
    {
        var result = Run(_root, "uninstall.bat", WindowsServiceHostExtensions.UninstallScript("My Api"), redirectInput: true);

        Assert.That(result.Calls.Select(c => c[0] + " " + c[1]), Is.EqualTo(new[] { "sc stop", "ping -n", "sc delete" }));
    }

    // a failed create (the service exists, access is denied) stops the script with sc.exe's code, before it
    // configures or starts a service it did not create
    [Test]
    public void A_Failed_Create_Stops_The_Install_Script()
    {
        var result = Run(_root, "install.bat", WindowsServiceHostExtensions.InstallScript("MyApi", "MyApi"), fail: "create");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ExitCode, Is.EqualTo(1073));
            Assert.That(result.Calls.Select(c => c[1]), Is.EqualTo(new[] { "create" }));
            Assert.That(result.Error, Does.Contain("not created"));
        }
    }

    // without SystemRoot, %SystemRoot%\System32\sc.exe would be looked up from the current drive's root
    [TestCase("install.bat")]
    [TestCase("uninstall.bat")]
    public void Without_SystemRoot_A_Script_Runs_Nothing(string script)
    {
        var text = script == "install.bat" ? WindowsServiceHostExtensions.InstallScript("MyApi", "MyApi") : WindowsServiceHostExtensions.UninstallScript("MyApi");

        var result = Run(_root, script, text, systemRoot: null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ExitCode, Is.Not.Zero);
            Assert.That(result.Calls, Is.Empty);
        }
    }

    // each character .NET counts as a line break: one inside a value would start a command of its own
    [TestCase('\u2028')]
    [TestCase('\u2029')]
    [TestCase('\u0085')]
    [TestCase('\u000B')]
    [TestCase('\u000C')]
    [TestCase('\r')]
    [TestCase('\n')]
    public void A_Line_Break_In_A_Value_Never_Becomes_A_Command(char lineBreak)
    {
        var payload = $"x{lineBreak}echo x>PWNED.txt&rem ";
        using (Assert.EnterMultipleScope())
        {
            foreach (var (what, script) in Scripts(payload))
            {
                string? text = null;
                try
                {
                    text = script();
                }
                catch (ArgumentException)
                {
                    continue;
                }
                var result = Run(_root, "install.bat", text);
                Assert.That(File.Exists(Path.Combine(_root, "PWNED.txt")), Is.False, $"{what}: {result.Output}");
            }
        }
    }

    // cmd.exe drops the rest of a line after U+0000 and joins the next line on, which moves a value outside its quotes
    [TestCase("x&echo x>PWNED.txt&rem \0")]
    [TestCase("x\0&echo x>PWNED.txt&rem ")]
    [TestCase("\0")]
    public void A_Nul_In_A_Value_Never_Becomes_A_Command(string payload)
    {
        using (Assert.EnterMultipleScope())
        {
            foreach (var (what, script) in Scripts(payload))
            {
                Assert.Throws<ArgumentException>(() => script(), what);
            }
            Assert.That(File.Exists(Path.Combine(_root, "PWNED.txt")), Is.False);
        }
    }

    private static IEnumerable<(string, Func<string>)> Scripts(string value)
    {
        yield return ("service name", () => WindowsServiceHostExtensions.InstallScript(value, "MyApi"));
        yield return ("service name, uninstall", () => WindowsServiceHostExtensions.UninstallScript(value));
        yield return ("account", () => WindowsServiceHostExtensions.InstallScript("MyApi", "MyApi", @"NT SERVICE\" + value));
        yield return ("executable", () => WindowsServiceHostExtensions.InstallScript("MyApi", value));
    }

    private record Result(int ExitCode, string Output, string Error, string[][] Calls);

    private Result Run(string folder, string fileName, string script, string? fail = null, string? systemRoot = "", bool redirectInput = false)
    {
        File.WriteAllText(Path.Combine(folder, fileName), script);
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /c .\\{fileName}")
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = redirectInput,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        if (systemRoot == null)
        {
            start.Environment.Remove("SystemRoot");
        }
        else
        {
            start.Environment["SystemRoot"] = _root;
        }
        start.Environment["ARGV_STUB_LOG"] = _log;
        start.Environment["ARGV_STUB_FAIL"] = fail ?? string.Empty;
        File.Delete(_log);

        using var process = Process.Start(start)!;
        if (redirectInput)
        {
            process.StandardInput.Close();
        }
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        if (!process.WaitForExit(30_000))
        {
            process.Kill();
            Assert.Fail("the script did not end");
        }
        var calls = File.Exists(_log) ? File.ReadAllLines(_log).Select(l => l.Split('\t')).ToArray() : [];
        return new Result(process.ExitCode, output, error.Result, calls);
    }
}

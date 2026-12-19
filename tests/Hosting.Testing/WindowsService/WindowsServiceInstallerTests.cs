using Microsoft.Extensions.Logging;
using Regira.System.Hosting.WindowsService;

namespace Hosting.Testing.WindowsService;

/// <summary>
/// The scripts <c>AddWindowsServiceInstaller</c> writes, as text: what each line asks <c>sc.exe</c> for, and which values
/// are refused before anything is written. Nothing here runs a script or creates a service.
/// </summary>
[TestFixture]
public class WindowsServiceInstallerTests
{
    private const string Sc = "\"%SystemRoot%\\System32\\sc.exe\"";
    private const string RequireSystemRoot = "if not defined SystemRoot (echo SystemRoot is not set: run this script from a Windows command prompt. 1>&2& exit /b 1)";
    private string _dir = null!;

    [SetUp]
    public void SetUp() => _dir = Directory.CreateTempSubdirectory("svc-").FullName;
    [TearDown]
    public void TearDown() => Directory.Delete(_dir, recursive: true);

    private static string[] Lines(string script) => script.Split("\r\n");

    [Test]
    public void The_Install_Script_Stores_A_Quoted_Path_And_Starts_The_Service_Automatically()
        => Assert.That(Lines(WindowsServiceHostExtensions.InstallScript("MyApi", "MyApi")), Is.EqualTo(new[]
        {
            "@echo off",
            RequireSystemRoot,
            "setlocal DisableDelayedExpansion",
            "set \"BIN=%~dp0MyApi.exe\"",
            "setlocal EnableDelayedExpansion",
            Sc + " create \"MyApi\" binPath= \"\\\"!BIN!\\\"\" start= auto",
            "if errorlevel 1 (echo The service was not created: see the message above. 1>&2& exit /b %errorlevel%)",
            Sc + " failure \"MyApi\" actions= restart/60000/restart/60000/restart/60000 reset= 86400",
            Sc + " start \"MyApi\"",
            ""
        }));

    [Test]
    public void The_Uninstall_Script_Stops_And_Deletes_The_Service()
        => Assert.That(Lines(WindowsServiceHostExtensions.UninstallScript("MyApi")), Is.EqualTo(new[]
        {
            "@echo off",
            RequireSystemRoot,
            Sc + " stop \"MyApi\"",
            "\"%SystemRoot%\\System32\\ping.exe\" -n 6 127.0.0.1 > NUL",
            Sc + " delete \"MyApi\"",
            ""
        }));

    // a name with a space, & | < > ( ) or a ' stays inside its quotes: cmd reads none of them there
    [TestCase("My Api")]
    [TestCase("R&D | <tools> (x86)")]
    [TestCase("it's")]
    public void A_Name_Cmd_Reads_Literally_Inside_Quotes_Is_Written_As_It_Is(string name)
    {
        var install = WindowsServiceHostExtensions.InstallScript(name, "MyApi");
        var uninstall = WindowsServiceHostExtensions.UninstallScript(name);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(install, Does.Contain($" create \"{name}\" binPath="));
            Assert.That(uninstall, Does.Contain($" delete \"{name}\""));
        }
    }

    // a quote ends the value early, % and ! start a variable, ^ escapes, a line break starts another command, and
    // a / or \ is no part of a service name (a \ before a " would also escape it for sc.exe)
    [TestCase("My\"Api")]
    [TestCase("My%PATH%Api")]
    [TestCase("My!x!Api")]
    [TestCase("My^Api")]
    [TestCase("MyApi\r\nnet user x /add")]
    [TestCase("MyApi\n")]
    [TestCase("My\tApi")]
    [TestCase("My/Api")]
    [TestCase("MyApi\\")]
    [TestCase("")]
    [TestCase("   ")]
    public void A_Name_A_Script_Line_Cannot_Carry_Is_Refused(string name)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.Throws<ArgumentException>(() => WindowsServiceHostExtensions.InstallScript(name, "MyApi"));
            Assert.Throws<ArgumentException>(() => WindowsServiceHostExtensions.UninstallScript(name));
        }
    }

    [Test]
    public void A_Name_Over_256_Characters_Is_Refused()
        => Assert.Throws<ArgumentException>(() => WindowsServiceHostExtensions.InstallScript(new string('a', 257), "MyApi"));

    [Test]
    public void No_Name_Is_Refused()
        => Assert.Throws<ArgumentException>(() => WindowsServiceHostExtensions.InstallScript(null, "MyApi"));

    // the executable's name is set while delayed expansion is off, inside quotes: only a % is doubled
    [TestCase("My App", "My App")]
    [TestCase("100%App", "100%%App")]
    [TestCase("R&D!^App", "R&D!^App")]
    public void The_Executable_Name_Is_Escaped_For_Its_Set_Line(string executable, string expected)
        => Assert.That(Lines(WindowsServiceHostExtensions.InstallScript("MyApi", executable))[3], Is.EqualTo($"set \"BIN=%~dp0{expected}.exe\""));

    [TestCase("My\"App")]
    [TestCase("My\nApp")]
    public void An_Executable_Name_A_Script_Line_Cannot_Carry_Is_Refused(string executable)
        => Assert.Throws<ArgumentException>(() => WindowsServiceHostExtensions.InstallScript("MyApi", executable));

    // the built-in low-privilege accounts take an empty password; a virtual or managed account takes none
    [TestCase(@"NT AUTHORITY\LocalService", " obj= \"NT AUTHORITY\\LocalService\" password= \"\"")]
    [TestCase(@"NT AUTHORITY\NetworkService", " obj= \"NT AUTHORITY\\NetworkService\" password= \"\"")]
    [TestCase(@"NT SERVICE\MyApi", " obj= \"NT SERVICE\\MyApi\"")]
    [TestCase(@"CONTOSO\svc-api$", " obj= \"CONTOSO\\svc-api$\"")]
    public void A_Service_Account_Is_Named_On_Create(string account, string expected)
        => Assert.That(Lines(WindowsServiceHostExtensions.InstallScript("MyApi", "MyApi", account))[5], Does.EndWith(" start= auto" + expected));

    [TestCase(@"NT SERVICE\")]
    [TestCase(@"\x")]
    [TestCase("x\"y")]
    [TestCase("x%y%")]
    [TestCase("x!y")]
    [TestCase("x^y")]
    [TestCase("x\ny")]
    [TestCase("")]
    public void An_Account_A_Script_Line_Cannot_Carry_Is_Refused(string account)
        => Assert.Throws<ArgumentException>(() => WindowsServiceHostExtensions.InstallScript("MyApi", "MyApi", account));

    [Test]
    public void Without_An_Account_The_Service_Runs_As_LocalSystem()
        => Assert.That(WindowsServiceHostExtensions.InstallScript("MyApi", "MyApi"), Does.Not.Contain("obj="));

    [Test]
    public void The_Scripts_Are_Written_Next_To_The_Executable()
    {
        WindowsServiceHostExtensions.WriteScripts(_dir, "MyApi", "My.Api", new WindowsServiceOptions());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(File.ReadAllText(Path.Combine(_dir, "install.bat")), Is.EqualTo(WindowsServiceHostExtensions.InstallScript("My_Api", "MyApi")));
            Assert.That(File.ReadAllText(Path.Combine(_dir, "uninstall.bat")), Is.EqualTo(WindowsServiceHostExtensions.UninstallScript("My_Api")));
        }
    }

    // a script an earlier version wrote, left as it was, is replaced; one of the user's own stays
    [Test]
    public void A_Script_An_Earlier_Version_Wrote_Is_Replaced()
    {
        File.WriteAllText(Path.Combine(_dir, "install.bat"), "sc create \"MyApi\" binPath= \"%~dp0MyApi.exe\"\r\n" +
                                                             "sc failure \"MyApi\" actions= restart/60000/restart/60000/restart/60000 reset= 86400\r\n" +
                                                             "sc start \"MyApi\"\r\n" +
                                                             "sc config \"MyApi\" start=auto");
        File.WriteAllText(Path.Combine(_dir, "uninstall.bat"), "old");

        WindowsServiceHostExtensions.WriteScripts(_dir, "MyApi", "MyApi", new WindowsServiceOptions { ServiceName = "MyApi" });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(File.ReadAllText(Path.Combine(_dir, "install.bat")), Does.Contain("binPath= \"\\\"!BIN!\\\"\""));
            Assert.That(File.ReadAllText(Path.Combine(_dir, "uninstall.bat")), Is.EqualTo(WindowsServiceHostExtensions.UninstallScript("MyApi")));
        }
    }

    [Test]
    public void A_Script_Of_The_Users_Own_Stays()
    {
        File.WriteAllText(Path.Combine(_dir, "install.bat"), "rem mine");

        WindowsServiceHostExtensions.WriteScripts(_dir, "MyApi", "MyApi", new WindowsServiceOptions());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(File.ReadAllText(Path.Combine(_dir, "install.bat")), Is.EqualTo("rem mine"));
            Assert.That(File.Exists(Path.Combine(_dir, "uninstall.bat")), Is.False);
        }
    }

    // a value that cannot be written leaves no half-written pair behind
    [Test]
    public void A_Refused_Value_Writes_Nothing()
    {
        Assert.Throws<ArgumentException>(() => WindowsServiceHostExtensions.WriteScripts(_dir, "MyApi", "MyApi", new WindowsServiceOptions { ServiceName = "a%b" }));

        Assert.That(Directory.GetFiles(_dir), Is.Empty);
    }

    // every character .NET or cmd may count as a line break, and anything outside printable ASCII, is refused in each value
    [TestCase('\0')]
    [TestCase('\u0001')]
    [TestCase('\t')]
    [TestCase('\r')]
    [TestCase('\n')]
    [TestCase('\u2028')]
    [TestCase('\u2029')]
    [TestCase('\u0085')]
    [TestCase('\u000B')]
    [TestCase('\u000C')]
    [TestCase('\u001A')]
    [TestCase('\u007F')]
    [TestCase('\u00A0')]
    [TestCase('\u00E9')]
    [TestCase('\uFF02')]
    [TestCase('\uFEFF')]
    public void A_Character_Outside_Printable_Ascii_Is_Refused_In_Every_Value(char c)
    {
        var value = $"My{c}Api";
        using (Assert.EnterMultipleScope())
        {
            Assert.Throws<ArgumentException>(() => WindowsServiceHostExtensions.InstallScript(value, "MyApi"), "service name");
            Assert.Throws<ArgumentException>(() => WindowsServiceHostExtensions.UninstallScript(value), "service name, uninstall");
            Assert.Throws<ArgumentException>(() => WindowsServiceHostExtensions.InstallScript("MyApi", "MyApi", @"NT SERVICE\" + value), "account");
            Assert.Throws<ArgumentException>(() => WindowsServiceHostExtensions.InstallScript("MyApi", value), "executable");
        }
    }

    // the edges of what is written: a space and a ~, and every printable ASCII character but the refused ones
    [Test]
    public void Printable_Ascii_Is_Written_As_It_Is()
    {
        var all = new string(Enumerable.Range(' ', '~' - ' ' + 1).Select(i => (char)i).Where(c => !"\"%!^/\\".Contains(c)).ToArray());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Lines(WindowsServiceHostExtensions.InstallScript(all, "MyApi"))[5], Does.Contain($" create \"{all}\" binPath="));
            Assert.That(Lines(WindowsServiceHostExtensions.InstallScript("MyApi", "MyApi", @"CONTOSO\" + all))[5], Does.EndWith($" obj= \"CONTOSO\\{all}\""));
        }
    }

    // whatever the values, a script has the template's lines and no more
    [TestCase("My Api", "My App", null)]
    [TestCase("R&D | <tools> (x86)", "R&D!^App", @"NT SERVICE\MyApi")]
    [TestCase("a=b;c,d'e", "100%App", @"NT AUTHORITY\LocalService")]
    public void A_Script_Has_The_Templates_Lines_Whatever_The_Values(string name, string executable, string? account)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Lines(WindowsServiceHostExtensions.InstallScript(name, executable, account)), Has.Length.EqualTo(10));
            Assert.That(Lines(WindowsServiceHostExtensions.UninstallScript(name)), Has.Length.EqualTo(6));
        }
    }

    [Test]
    public void An_Account_With_Two_Backslashes_Is_Refused()
        => Assert.Throws<ArgumentException>(() => WindowsServiceHostExtensions.InstallScript("MyApi", "MyApi", @"A\B\C"));

    // writing is best effort: a script the process may not replace is logged once, and the host starts
    [Test]
    public void A_Script_That_Cannot_Be_Replaced_Is_Logged_And_Left()
    {
        var install = Path.Combine(_dir, "install.bat");
        File.WriteAllText(install, WindowsServiceHostExtensions.LegacyInstallScript("MyApi", "MyApi"));
        File.SetAttributes(install, FileAttributes.ReadOnly);
        var logger = new ListLogger();
        try
        {
            var written = WindowsServiceHostExtensions.TryWriteScripts(_dir, "MyApi", "MyApi", new WindowsServiceOptions { ServiceName = "MyApi" }, logger);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(written, Is.False);
                Assert.That(File.ReadAllText(install), Is.EqualTo(WindowsServiceHostExtensions.LegacyInstallScript("MyApi", "MyApi")));
                Assert.That(logger.Entries, Has.Count.EqualTo(1));
                Assert.That(logger.Entries[0].Level, Is.EqualTo(LogLevel.Warning));
                Assert.That(Directory.GetFiles(_dir, "*.tmp"), Is.Empty);
            }
        }
        finally
        {
            File.SetAttributes(install, FileAttributes.Normal);
        }
    }

    [Test]
    public void A_Refused_Value_Is_Logged_And_Nothing_Is_Written()
    {
        var logger = new ListLogger();

        var written = WindowsServiceHostExtensions.TryWriteScripts(_dir, "MyApi", "MyApi", new WindowsServiceOptions { ServiceName = "My\u2028Api" }, logger);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(written, Is.False);
            Assert.That(logger.Entries, Has.Count.EqualTo(1));
            Assert.That(Directory.GetFiles(_dir), Is.Empty);
        }
    }

    // a link planted where a script goes is replaced by the script, never written through
    [Test]
    public void A_Link_In_Place_Of_A_Script_Is_Replaced_Not_Followed()
    {
        var target = Path.Combine(_dir, "elsewhere.txt");
        File.WriteAllText(target, "untouched");
        var uninstall = Path.Combine(_dir, "uninstall.bat");
        try
        {
            File.CreateSymbolicLink(uninstall, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Ignore($"Creating a symbolic link needs a privilege this account lacks: {ex.Message}");
        }

        WindowsServiceHostExtensions.WriteScripts(_dir, "MyApi", "MyApi", new WindowsServiceOptions());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(File.ReadAllText(target), Is.EqualTo("untouched"));
            Assert.That(new FileInfo(uninstall).LinkTarget, Is.Null);
            Assert.That(File.ReadAllText(uninstall), Is.EqualTo(WindowsServiceHostExtensions.UninstallScript("MyApi")));
        }
    }

    // the same for a hard link, which needs no privilege to plant: the other name keeps its own content
    [Test]
    public void A_Hard_Link_In_Place_Of_A_Script_Is_Replaced_Not_Written_Through()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("mklink is a cmd.exe command.");
        }
        var target = Path.Combine(_dir, "elsewhere.txt");
        File.WriteAllText(target, "untouched");
        var uninstall = Path.Combine(_dir, "uninstall.bat");
        using (var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                   $"/d /c mklink /H \"{uninstall}\" \"{target}\"") { UseShellExecute = false, RedirectStandardOutput = true })!)
        {
            mklink.WaitForExit();
            Assert.That(mklink.ExitCode, Is.Zero, "mklink /H failed");
        }

        WindowsServiceHostExtensions.WriteScripts(_dir, "MyApi", "MyApi", new WindowsServiceOptions());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(File.ReadAllText(target), Is.EqualTo("untouched"));
            Assert.That(File.ReadAllText(uninstall), Is.EqualTo(WindowsServiceHostExtensions.UninstallScript("MyApi")));
        }
    }

    // two instances starting at once: each writes a complete script or logs, and none stops
    [Test]
    public void Two_Writers_At_Once_Leave_Complete_Scripts()
    {
        var logger = new ListLogger();

        Parallel.For(0, 8, _ => WindowsServiceHostExtensions.TryWriteScripts(_dir, "MyApi", "MyApi", new WindowsServiceOptions(), logger));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(File.ReadAllText(Path.Combine(_dir, "install.bat")), Is.EqualTo(WindowsServiceHostExtensions.InstallScript("MyApi", "MyApi")));
            Assert.That(File.ReadAllText(Path.Combine(_dir, "uninstall.bat")), Is.EqualTo(WindowsServiceHostExtensions.UninstallScript("MyApi")));
            Assert.That(Directory.GetFiles(_dir, "*.tmp"), Is.Empty);
        }
    }

    private sealed class ListLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Entries)
            {
                Entries.Add((logLevel, formatter(state, exception)));
            }
        }
    }
}

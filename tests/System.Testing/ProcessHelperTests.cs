using Regira.System.Abstractions;

namespace Regira.System.Testing;

/// <summary>
/// Drives real processes through <see cref="ProcessHelper"/>. <see cref="ProcessHelper.ExecuteCommand"/> runs a
/// batch file, so the fixture is skipped off Windows.
/// </summary>
public class ProcessHelperTests
{
    /// <summary>
    /// Long enough that the flood below passes the largest pipe buffer either platform hands out
    /// </summary>
    private const int FloodLines = 2000;
    private static readonly string Line = new('x', 60);

    [SetUp]
    public void SetUp()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("ExecuteCommand runs a .bat file, so these tests are Windows-only.");
        }
    }

    // a null value removes what the process would inherit; set to null on ProcessStartInfo, it would arrive empty
    [Test]
    [NonParallelizable]
    public void A_Variable_Given_As_Null_Is_Removed_From_What_The_Process_Inherits()
    {
        Environment.SetEnvironmentVariable("REGIRA_TEST_INHERITED", "inherited");
        Environment.SetEnvironmentVariable("REGIRA_TEST_KEPT", "kept");
        try
        {
            var result = new ProcessHelper().ExecuteFile(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                new Dictionary<string, string> { ["REGIRA_TEST_INHERITED"] = null!, ["REGIRA_TEST_ADDED"] = "added" },
                waitForOutput: true, arguments: "/d /c set REGIRA_TEST_");

            Assert.That(result.Output!.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries),
                Is.EquivalentTo(new[] { "REGIRA_TEST_ADDED=added", "REGIRA_TEST_KEPT=kept" }));
        }
        finally
        {
            Environment.SetEnvironmentVariable("REGIRA_TEST_INHERITED", null);
            Environment.SetEnvironmentVariable("REGIRA_TEST_KEPT", null);
        }
    }

    [Test]
    public void Captures_A_Process_That_Writes_Past_The_Pipe_Buffer_On_Stderr()
    {
        // reading stdout to the end first leaves this process blocked on its own write, and both sides wait forever
        var result = Run($"for /L %%i in (1,1,{FloodLines}) do @echo {Line} 1>&2");

        Assert.That(result.Error, Is.Not.Null);
        Assert.That(result.Error!.Length, Is.GreaterThan(64 * 1024), "the whole stderr stream should have been read");
    }

    [Test]
    public void Captures_A_Process_That_Writes_Past_The_Pipe_Buffer_On_Both_Streams()
    {
        var result = Run($"for /L %%i in (1,1,{FloodLines}) do @(echo {Line}& echo {Line} 1>&2)");

        Assert.Multiple(() =>
        {
            Assert.That(result.Output!.Length, Is.GreaterThan(64 * 1024));
            Assert.That(result.Error!.Length, Is.GreaterThan(64 * 1024));
        });
    }

    [Test]
    public void Keeps_Each_Stream_To_Itself_And_Reports_The_Exit_Code()
    {
        var result = Run($"echo to stdout{Environment.NewLine}echo to stderr 1>&2{Environment.NewLine}exit /b 3");

        Assert.Multiple(() =>
        {
            Assert.That(result.Output!.Trim(), Is.EqualTo("to stdout"));
            Assert.That(result.Error!.Trim(), Is.EqualTo("to stderr"));
            Assert.That(result.ExitCode, Is.EqualTo(3));
        });
    }

    [Test]
    public void Leaves_Both_Streams_Empty_Without_WaitForOutput()
    {
        var result = new ProcessHelper().ExecuteCommand($"echo to stdout{Environment.NewLine}exit /b 3");

        Assert.Multiple(() =>
        {
            Assert.That(result.Output, Is.Null);
            Assert.That(result.Error, Is.Null);
            Assert.That(result.ExitCode, Is.EqualTo(3));
        });
    }

    [Test]
    public void Does_Not_Echo_The_Command_Back_Into_The_Captured_Output()
    {
        // the command's own text is where a secret sits — pg_dump is driven by `set PGPASSWORD=...` ahead of it
        var result = Run($"set SOME_SECRET=hunter2{Environment.NewLine}echo the tool ran{Environment.NewLine}set SOME_SECRET=");

        Assert.Multiple(() =>
        {
            Assert.That(result.Output, Does.Not.Contain("hunter2"));
            Assert.That(result.Output, Does.Not.Contain("SOME_SECRET"));
            Assert.That(result.Output!.Trim(), Is.EqualTo("the tool ran"));
        });
    }

    // The script is written into a folder of its own, created new, that only this account can open, and removed with it:
    // another account that can write to TempFolder cannot change the script while it runs
    [Test]
    public void Writes_The_Script_Into_A_New_Folder_Only_This_Account_Can_Open()
    {
        var scripts = Directory.CreateTempSubdirectory("regira-process-").FullName;
        try
        {
            var helper = new ProcessHelper(new ProcessHelper.Options { TempFolder = scripts });

            var result = helper.ExecuteCommand($"echo %~dp0{Environment.NewLine}icacls \"%~dp0.\"", waitForOutput: true);

            var lines = result.Output!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var folder = lines[0].TrimEnd('\\');
            var entries = lines.Skip(1).Where(line => line.Contains(":(")).ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(Path.GetDirectoryName(folder), Is.EqualTo(scripts.TrimEnd('\\')).IgnoreCase, "a folder of its own inside TempFolder");
                Assert.That(entries, Has.Length.EqualTo(1), string.Join(Environment.NewLine, lines));
                Assert.That(entries.FirstOrDefault(), Does.Contain(Environment.UserName).IgnoreCase);
                Assert.That(Directory.GetFileSystemEntries(scripts), Is.Empty, "the folder is removed with the script");
            });
        }
        finally
        {
            Directory.Delete(scripts, true);
        }
    }

    // while the script runs, it is held open: the folders above it cannot be renamed to swap in another script
    [Test]
    public async Task The_Script_Is_Held_Open_While_It_Runs()
    {
        var scripts = Directory.CreateTempSubdirectory("regira-process-").FullName;
        var moved = scripts + "-moved";
        try
        {
            var helper = new ProcessHelper(new ProcessHelper.Options { TempFolder = scripts });
            var run = Task.Run(() => helper.ExecuteCommand($"ping -n 4 127.0.0.1 >nul{Environment.NewLine}echo done", waitForOutput: true));
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (Directory.GetDirectories(scripts).Length == 0 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(50);
            }
            await Task.Delay(300);

            Exception? refused = null;
            try
            {
                Directory.Move(scripts, moved);
                Directory.Move(moved, scripts);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                refused = ex;
            }
            var result = await run;

            Assert.Multiple(() =>
            {
                Assert.That(refused, Is.Not.Null, "the temp folder was renamed while the script ran");
                Assert.That(result.Output, Does.Contain("done"));
            });
        }
        finally
        {
            if (Directory.Exists(moved))
            {
                Directory.Delete(moved, true);
            }
            if (Directory.Exists(scripts))
            {
                Directory.Delete(scripts, true);
            }
        }
    }

    // a path that is no existing file is refused, and nothing is started: the path never reaches a command line
    [TestCase("missing-file.txt")]
    [TestCase("x\" & echo injected > regira-open.txt & \"")]
    public void OpenFileByOS_Refuses_A_Path_That_Is_No_Existing_File(string name)
    {
        var folder = Directory.CreateTempSubdirectory("regira-open-").FullName;
        try
        {
            var path = Path.Combine(folder, name);
            Assert.Throws<FileNotFoundException>(() => new ProcessHelper().OpenFileByOS(path));
            Thread.Sleep(500);
            Assert.That(File.Exists(Path.Combine(Environment.CurrentDirectory, "regira-open.txt")), Is.False);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Test]
    public void Concurrent_Commands_On_One_Instance_Keep_Their_Own_Scripts()
    {
        var folder = Directory.CreateTempSubdirectory("regira-process-").FullName;
        try
        {
            // one instance, as a singleton registration shares it, with a folder the first call has to create; the pause
            // keeps every script running while others end
            var scripts = Path.Combine(folder, "scripts");
            var helper = new ProcessHelper(new ProcessHelper.Options { TempFolder = scripts });
            var runs = Enumerable.Range(0, 8)
                .Select(i => Task.Run(() => helper.ExecuteCommand($"ping -n {1 + i % 3} 127.0.0.1 >nul{Environment.NewLine}echo run {i}", waitForOutput: true)))
                .ToArray();

            Assert.That(Task.WaitAll(runs, TimeSpan.FromSeconds(60)), Is.True);
            Assert.Multiple(() =>
            {
                for (var i = 0; i < runs.Length; i++)
                {
                    Assert.That(runs[i].Result.ExitCode, Is.Zero, runs[i].Result.Error);
                    Assert.That(runs[i].Result.Output!.Trim(), Is.EqualTo($"run {i}"));
                }
                Assert.That(Directory.GetFileSystemEntries(scripts), Is.Empty, "every script is removed again, with its folder");
            });
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// Bounded, so a helper that stops draining concurrently fails the test instead of hanging the run. Loose on purpose:
    /// that helper never returns at all, while a full parallel test run can stretch the flood past half a minute
    /// </summary>
    private static IProcessOutput Run(string command)
    {
        var run = Task.Run(() => new ProcessHelper().ExecuteCommand(command, waitForOutput: true));

        Assert.That(run.Wait(TimeSpan.FromMinutes(2)), Is.True, "ExecuteCommand never returned — the two pipes are not being drained at the same time.");

        return run.Result;
    }
}

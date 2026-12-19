using Regira.IO.Extensions;
using Regira.IO.Models;
using Regira.Media.Drawing.Dimensions;
using Regira.Media.Drawing.Enums;
using Regira.Media.FFMpeg;
using Regira.System;
using Regira.System.Abstractions;
using ImageService = Regira.Drawing.SkiaSharp.Services.ImageService;

namespace Media.Testing;

// The ffmpeg command line SnapshotService composes, and the temporary files it leaves. A stand-in process helper
// writes the frame ffmpeg would, so no ffmpeg is needed.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class SnapshotServiceTests
{
    private static readonly ImageSize Size = new(64, 48);
    // a full path the stand-in process helpers are handed; nothing is started from it
    private static readonly SnapshotOptions FakeFFMpeg = new() { FFMpegPath = Path.Combine(Path.GetTempPath(), "no-such-folder", "ffmpeg.exe") };

    private static async Task<FrameWriter> Snapshot(TimeSpan? time, BinaryFileItem? input = null)
    {
        var processHelper = new FrameWriter();
        var service = new SnapshotService(new ImageService(), processHelper, FakeFFMpeg);

        using var thumb = await service.Snapshot(input ?? new BinaryFileItem { Bytes = [0] }, Size, time);

        Assert.That(thumb, Is.Not.Null);
        return processHelper;
    }

    [Test]
    public async Task Without_A_Time_Takes_The_First_Frame()
    {
        var command = (await Snapshot(null)).Command!;

        Assert.That(command, Does.StartWith("-nostdin -protocol_whitelist file -i "));
        Assert.That(command, Does.Not.Contain("-ss"));
    }

    // before -i, so ffmpeg seeks the input instead of decoding everything up to the position
    [TestCase(5, "-nostdin -ss 5 -protocol_whitelist file -i ")]
    [TestCase(1.5, "-nostdin -ss 1.5 -protocol_whitelist file -i ")]
    [TestCase(3723.25, "-nostdin -ss 3723.25 -protocol_whitelist file -i ")]
    public async Task Seeks_To_The_Time_In_Seconds_Before_Reading_The_Input(double seconds, string expected)
    {
        var command = (await Snapshot(TimeSpan.FromSeconds(seconds))).Command!;

        Assert.That(command, Does.StartWith(expected));
    }

    [TestCase(0, true)]
    [TestCase(1, false)]
    public void IsAvailable_Asks_FFMpeg_For_Its_Version(int exitCode, bool expected)
    {
        var processHelper = new VersionAnswer(exitCode);
        var service = new SnapshotService(new ImageService(), processHelper, FakeFFMpeg);

        Assert.That(service.IsAvailable(), Is.EqualTo(expected));
        Assert.That(processHelper.Command, Is.EqualTo("-version"));
    }

    [Test]
    public void IsAvailable_Is_False_When_The_Process_Cannot_Start()
    {
        var service = new SnapshotService(new ImageService(), new VersionAnswer(0) { Throws = true }, FakeFFMpeg);

        Assert.That(service.IsAvailable(), Is.False);
    }

    [Test]
    public async Task Leaves_No_Temporary_Files()
    {
        var run = await Snapshot(TimeSpan.FromSeconds(1));

        Assert.That(File.Exists(run.FramePath), Is.False, "the frame ffmpeg wrote");
        Assert.That(File.Exists(Path.ChangeExtension(run.FramePath, null)), Is.False, "a file beside the frame");
        Assert.That(File.Exists(run.InputPath), Is.False, "the input written to disk for ffmpeg");
    }

    [Test]
    public async Task Leaves_No_Temporary_Files_When_FFMpeg_Fails()
    {
        var processHelper = new FrameWriter { ExitCode = 1 };
        var service = new SnapshotService(new ImageService(), processHelper, FakeFFMpeg);

        await Assert.ThrowsAsync<Exception>(() => service.Snapshot(new BinaryFileItem { Bytes = [0] }, Size, TimeSpan.FromSeconds(1)));

        Assert.That(File.Exists(processHelper.FramePath), Is.False, "the frame ffmpeg wrote");
        Assert.That(File.Exists(processHelper.InputPath), Is.False, "the input written to disk for ffmpeg");
    }

    [Test]
    public async Task Keeps_An_Input_File_It_Did_Not_Write()
    {
        var inputPath = Path.Combine(Path.GetTempPath(), $"regira-snapshot-input-{Guid.NewGuid():N}.mp4");
        await File.WriteAllBytesAsync(inputPath, [0]);
        try
        {
            var run = await Snapshot(null, new BinaryFileItem { Path = inputPath });

            Assert.That(run.InputPath, Is.EqualTo(inputPath));
            Assert.That(File.Exists(inputPath), Is.True);
        }
        finally
        {
            File.Delete(inputPath);
        }
    }

    // ffmpeg is started directly, its arguments given one by one: no shell reads the input's path
    [Test]
    public async Task Starts_FFMpeg_Directly_Without_A_Shell()
    {
        var processHelper = new ArgumentRecorder();
        var service = new SnapshotService(new ImageService(), processHelper, FakeFFMpeg);

        await Assert.ThrowsAsync<Exception>(() => service.Snapshot(new BinaryFileItem { Bytes = [0] }, Size));

        Assert.That(processHelper.CommandLines, Is.Empty, "no command line for a shell");
        Assert.That(processHelper.Files, Is.EqualTo(new[] { FakeFFMpeg.FFMpegPath }));
    }

    // a relative path would be resolved against the working directory
    [TestCase("ffmpeg")]
    [TestCase("tools/ffmpeg.exe")]
    public void A_Relative_FFMpegPath_Is_Refused(string path)
    {
        var service = new SnapshotService(new ImageService(), new ArgumentRecorder(), new SnapshotOptions { FFMpegPath = path });

        Assert.That(() => service.Snapshot(new BinaryFileItem { Bytes = [0] }, Size), Throws.TypeOf<ArgumentException>());
        Assert.That(service.IsAvailable(), Is.False);
    }

    // PATH's relative entries are passed over: "." would be the working directory, which holds an ffmpeg here
    [Test]
    [NonParallelizable]
    public void Never_Takes_FFMpeg_From_The_Working_Directory()
    {
        var folder = Directory.CreateTempSubdirectory("regira-path-").FullName;
        var previousDirectory = Environment.CurrentDirectory;
        var previousPath = Environment.GetEnvironmentVariable("PATH");
        var processHelper = new ArgumentRecorder();
        try
        {
            File.WriteAllBytes(Path.Combine(folder, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg"), []);
            Environment.CurrentDirectory = folder;
            Environment.SetEnvironmentVariable("PATH", ".");
            var service = new SnapshotService(new ImageService(), processHelper);

            Assert.That(() => service.Snapshot(new BinaryFileItem { Bytes = [0] }, Size), Throws.TypeOf<FileNotFoundException>());
            Assert.That(service.IsAvailable(), Is.False);
            Assert.That(processHelper.Files, Is.Empty);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", previousPath);
            Environment.CurrentDirectory = previousDirectory;
            Directory.Delete(folder, true);
        }
    }

    // a run past the timeout is stopped with every process it started: cmd, given fixed arguments of the test's own,
    // starts a ping that writes a marker after about 20 seconds; stopped in time, it never does
    [Test]
    [NonParallelizable]
    public void A_Run_Past_The_Timeout_Is_Stopped()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("the stand-in is cmd.exe");
        }
        var folder = Directory.CreateTempSubdirectory("regira-ffmpeg-").FullName;
        try
        {
            var marker = Path.Combine(folder, "still-running.txt");
            var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            var watch = System.Diagnostics.Stopwatch.StartNew();

            Assert.That(() => SnapshotService.RunWithTimeout(cmd, ["/d", "/c", $"ping -n 20 127.0.0.1 >nul & echo late>{marker}"], TimeSpan.FromSeconds(1)),
                Throws.TypeOf<TimeoutException>());

            Assert.That(watch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(10)));
            Thread.Sleep(TimeSpan.FromSeconds(22));
            Assert.That(File.Exists(marker), Is.False, "cmd and its ping were stopped");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // Windows runs a batch file through cmd, which reads the command line: an ffmpeg that is a .cmd or .bat is refused
    [TestCase("ffmpeg.cmd")]
    [TestCase("ffmpeg.bat")]
    [TestCase("FFMPEG.CMD")]
    [TestCase("ffmpeg.cmd.")]
    [TestCase("ffmpeg.cmd ")]
    [TestCase("ffmpeg.bat. .")]
    [TestCase("ffmpeg.com")]
    [TestCase("ffmpeg")]
    public void A_Batch_File_FFMpegPath_Is_Refused(string name)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("a batch file runs through cmd on Windows only");
        }
        var processHelper = new ArgumentRecorder();
        var service = new SnapshotService(new ImageService(), processHelper, new SnapshotOptions { FFMpegPath = Path.Combine(Path.GetTempPath(), name) });

        Assert.That(() => service.Snapshot(new BinaryFileItem { Bytes = [0] }, Size), Throws.TypeOf<ArgumentException>());
        Assert.That(service.IsAvailable(), Is.False);
        Assert.That(processHelper.Files, Is.Empty);
    }

    // the ffmpeg.exe of a path Windows resolves with its trailing dots and spaces dropped
    [TestCase("ffmpeg.exe")]
    [TestCase("FFMPEG.EXE")]
    [TestCase("ffmpeg.exe.")]
    public async Task An_Exe_FFMpegPath_Is_Started(string name)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("the .exe rule is Windows only");
        }
        var processHelper = new ArgumentRecorder();
        var service = new SnapshotService(new ImageService(), processHelper, new SnapshotOptions { FFMpegPath = Path.Combine(Path.GetTempPath(), name) });

        await Assert.ThrowsAsync<Exception>(() => service.Snapshot(new BinaryFileItem { Bytes = [0] }, Size));
        Assert.That(processHelper.Files, Has.Count.EqualTo(1));
    }

    // ffprobe, run for a snapshot without a size, reads the input as a local file only too
    [Test]
    public async Task Probes_The_Input_Through_The_File_Protocol_Only()
    {
        string? probed = null;
        var service = new SnapshotService(new ImageService(), new ArgumentRecorder(), FakeFFMpeg)
        {
            Probe = (_, _, customArguments, _) =>
            {
                probed = customArguments;
                throw new InvalidOperationException("probed");
            }
        };

        Assert.That(() => service.Snapshot(new BinaryFileItem { Bytes = [0] }), Throws.InvalidOperationException);
        Assert.That(probed, Is.EqualTo("-protocol_whitelist file"));
    }

    // ffmpeg reads the input as a local file only, and never waits on stdin
    [Test]
    public async Task Reads_The_Input_Through_The_File_Protocol_Only()
    {
        var command = (await Snapshot(null)).Command!;

        Assert.That(command, Does.StartWith("-nostdin -protocol_whitelist file -i "));
    }

    private sealed class ArgumentRecorder : IProcessHelper
    {
        public List<string> CommandLines { get; } = [];
        public List<string> Files { get; } = [];

        public IProcessOutput ExecuteCommand(string command, bool waitForOutput = false)
        {
            CommandLines.Add(command);
            return new ProcessOutput { ExitCode = 1 };
        }

        public IProcessOutput ExecuteFile(string filename, bool waitForOutput = false, string? arguments = null)
        {
            Files.Add(filename);
            return new ProcessOutput { ExitCode = 1 };
        }
    }

    private sealed class VersionAnswer(int exitCode) : IProcessHelper
    {
        public bool Throws { get; init; }
        public string? Command { get; private set; }

        public IProcessOutput ExecuteCommand(string command, bool waitForOutput = false)
            => throw new NotSupportedException();

        public IProcessOutput ExecuteFile(string filename, bool waitForOutput = false, string? arguments = null)
        {
            Command = arguments;
            return Throws ? throw new InvalidOperationException("cannot start") : new ProcessOutput { ExitCode = exitCode };
        }
    }

    private sealed class FrameWriter : IProcessHelper
    {
        public int ExitCode { get; init; }
        public string? Command { get; private set; }
        public string? InputPath { get; private set; }
        public string? FramePath { get; private set; }

        public IProcessOutput ExecuteCommand(string command, bool waitForOutput = false)
            => throw new NotSupportedException();

        public IProcessOutput ExecuteFile(string filename, bool waitForOutput = false, string? arguments = null)
        {
            Command = arguments;
            // the input follows -i, the output is the last argument; neither temp path holds a space
            var parts = arguments!.Split(' ');
            InputPath = parts[Array.IndexOf(parts, "-i") + 1].Trim('"');
            FramePath = parts[^1].Trim('"');
            // PNG bytes under the .bmp name: the image service reads a file by its content
            using var frame = new ImageService().Create(Size, format: ImageFormat.Png).GetAwaiter().GetResult();
            File.WriteAllBytes(FramePath, frame.GetBytes()!);
            return new ProcessOutput { ExitCode = ExitCode, Error = ExitCode == 0 ? null : "stand-in failure" };
        }
    }
}

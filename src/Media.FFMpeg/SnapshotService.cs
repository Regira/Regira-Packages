using FFMpegCore;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Regira.IO.Abstractions;
using Regira.IO.Extensions;
using Regira.IO.Models;
using Regira.Media.Drawing.Dimensions;
using Regira.Media.Drawing.Models.Abstractions;
using Regira.Media.Drawing.Services.Abstractions;
using Regira.Media.Drawing.Utilities;
using Regira.System;
using Regira.System.Abstractions;

namespace Regira.Media.FFMpeg;

/// <summary>
/// Extracts one frame of a video with <c>ffmpeg</c>. The executable is started directly, with its arguments one by
/// one: no shell reads them. It is the one <see cref="SnapshotOptions.FFMpegPath"/> names, or else the first found on
/// <c>PATH</c>, never one in the working directory. Started by the service itself (no <see cref="IProcessHelper"/>
/// given), a run that passes <see cref="SnapshotOptions.Timeout"/> is stopped with every process it started.
/// </summary>
public class SnapshotService(IImageService imageService, IProcessHelper? processHelper = null, SnapshotOptions? options = null)
{
    private readonly SnapshotOptions _options = options ?? new SnapshotOptions();
    /// <summary>Runs ffprobe (FFMpegCore's <c>FFProbe.AnalyseAsync</c>); tests put a stand-in here to see its arguments.</summary>
    internal Func<string, FFOptions, string?, CancellationToken, Task<IMediaAnalysis>> Probe { get; init; } = FFProbe.AnalyseAsync;
    private const string LocalFileOnly = "-protocol_whitelist file";

    /// <summary>
    /// Whether <c>ffmpeg</c> is found and runs, as <see cref="Snapshot"/> runs it: check it once at startup and skip
    /// snapshots without it, since <see cref="Snapshot"/> throws then. A snapshot without a size also needs
    /// <c>ffprobe</c>, beside it.
    /// </summary>
    public bool IsAvailable()
    {
        try
        {
            return Run(ResolveFFMpeg(), ["-version"]).ExitCode == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public async Task<IImageFile?> Snapshot(IBinaryFile input, ImageSize? size = null, TimeSpan? time = null, CancellationToken cancellationToken = default)
    {
        var ffmpeg = ResolveFFMpeg();
        // a file without a path is written to a temporary one for ffmpeg, removed again below
        var inputIsTemporary = !input.HasPath();
        var inputPath = Path.GetFullPath(input.GetPath());
        var framePath = Path.Combine(Path.GetTempPath(), $"regira-snapshot-{Guid.NewGuid():N}.bmp");
        try
        {
            if (!size.HasValue || size.Value.Width == 0 || size.Value.Height == 0)
            {
                // ffprobe from beside the ffmpeg this service runs, held to the same timeout
                using var probeTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                probeTimeout.CancelAfter(_options.Timeout);
                IMediaAnalysis mediaInfo;
                try
                {
                    mediaInfo = await Probe(inputPath, new FFOptions { BinaryFolder = Path.GetDirectoryName(ffmpeg)! }, LocalFileOnly, probeTimeout.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new TimeoutException($"ffprobe did not finish within {_options.Timeout} ({nameof(SnapshotOptions)}.{nameof(SnapshotOptions.Timeout)}), and was stopped.");
                }
                var (width, height) = VideoManager.GetDimensions(mediaInfo.PrimaryVideoStream!);
                size = new ImageSize(width, height);
            }

            // ffmpeg reads the position in seconds; without one it takes the first frame. Before -i it seeks the input
            // rather than decoding everything up to the position, and stays frame-accurate since it re-encodes the frame
            // -nostdin: never waits on a console; -protocol_whitelist file (for ffprobe above too): the input, and anything
            // a playlist in it names, is opened as a local file only, never a URL
            var arguments = new List<string> { "-nostdin" };
            if (time.HasValue)
            {
                arguments.AddRange(["-ss", time.Value.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)]);
            }
            arguments.AddRange(["-protocol_whitelist", "file", "-i", inputPath, "-update", "1", "-frames:v", "1", framePath]);
            // capture what ffmpeg has to say: it reports every failure on stderr, and without it there is only an exit code
            var result = Run(ffmpeg, arguments);

            if (result.ExitCode != 0)
            {
                throw new Exception($"Internal error while creating snapshot (ExitCode {result.ExitCode}): {result.Error}");
            }

            using var frameFile = new BinaryFileItem(framePath);
            using var img = frameFile.ToImageFile();
            if (img.Length <= 0)
            {
                throw new Exception("Empty file");
            }
            using var jpeg = await imageService.ChangeFormat(img, Drawing.Enums.ImageFormat.Jpeg, cancellationToken);
            return await imageService.Resize(jpeg, size.Value, cancellationToken: cancellationToken);
        }
        finally
        {
            TempFiles.TryDelete(framePath);
            if (inputIsTemporary)
            {
                TempFiles.TryDelete(inputPath);
            }
        }
    }

    /// <summary>The configured <c>ffmpeg</c>, or the first on <c>PATH</c>'s rooted entries.</summary>
    /// <exception cref="ArgumentException"><see cref="SnapshotOptions.FFMpegPath"/> is not a full path, or on Windows
    /// names no <c>.exe</c> (judged without trailing dots and spaces, as Windows opens it): a batch file would run
    /// through <c>cmd</c>, a shell that reads the arguments</exception>
    /// <exception cref="FileNotFoundException">None is configured and none is on <c>PATH</c></exception>
    private string ResolveFFMpeg()
    {
        if (_options.FFMpegPath != null)
        {
            if (!Path.IsPathFullyQualified(_options.FFMpegPath))
            {
                throw new ArgumentException($"{nameof(SnapshotOptions)}.{nameof(SnapshotOptions.FFMpegPath)} must be a full path: {_options.FFMpegPath}", nameof(options));
            }
            // judged as Windows opens the file, without the trailing dots and spaces it drops: "ffmpeg.cmd." runs ffmpeg.cmd
            if (OperatingSystem.IsWindows()
                && !string.Equals(Path.GetExtension(Path.GetFullPath(_options.FFMpegPath).TrimEnd('.', ' ')), ".exe", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"{nameof(SnapshotOptions)}.{nameof(SnapshotOptions.FFMpegPath)} must name ffmpeg's .exe: another file, a batch file among them, may run through cmd, which reads the arguments: {_options.FFMpegPath}", nameof(options));
            }
            return _options.FFMpegPath;
        }
        return FindOnPath("ffmpeg")
            ?? throw new FileNotFoundException($"ffmpeg is not on PATH: install it, or set {nameof(SnapshotOptions)}.{nameof(SnapshotOptions.FFMpegPath)}.", "ffmpeg");
    }

    private static string? FindOnPath(string name)
    {
        var fileName = OperatingSystem.IsWindows() ? $"{name}.exe" : name;
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return folders
            // a relative entry (".", "bin") would resolve against the working directory
            .Where(Path.IsPathFullyQualified)
            .Select(folder => Path.Combine(folder, fileName))
            .FirstOrDefault(File.Exists);
    }

    private IProcessOutput Run(string executable, IReadOnlyList<string> arguments)
        => processHelper != null
            ? processHelper.ExecuteFile(executable, waitForOutput: true, arguments: string.Join(' ', arguments.Select(QuoteArgument)))
            : RunWithTimeout(executable, arguments, _options.Timeout);

    internal static ProcessOutput RunWithTimeout(string executable, IReadOnlyList<string> arguments, TimeSpan timeout)
    {
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        var output = new StringBuilder();
        var error = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data != null) { lock (output) { output.AppendLine(e.Data); } } };
        process.ErrorDataReceived += (_, e) => { if (e.Data != null) { lock (error) { error.AppendLine(e.Data); } } };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (!process.WaitForExit(timeout))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // it ended meanwhile
            }
            process.WaitForExit();
            throw new TimeoutException($"ffmpeg did not finish within {timeout} ({nameof(SnapshotOptions)}.{nameof(SnapshotOptions.Timeout)}), and was stopped.");
        }
        // the parameterless overload also waits for the readers above to drain
        process.WaitForExit();
        return new ProcessOutput { Output = output.ToString(), Error = error.ToString(), ExitCode = process.ExitCode };
    }

    // one argument as the Windows command-line parser reads it back, for an IProcessHelper that takes a single string
    private static string QuoteArgument(string argument)
    {
        if (argument.Length > 0 && argument.All(c => !char.IsWhiteSpace(c) && c != '"'))
        {
            return argument;
        }
        var quoted = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }
            if (c == '"')
            {
                quoted.Append('\\', backslashes * 2 + 1).Append('"');
            }
            else
            {
                quoted.Append('\\', backslashes).Append(c);
            }
            backslashes = 0;
        }
        return quoted.Append('\\', backslashes * 2).Append('"').ToString();
    }
}

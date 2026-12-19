namespace Regira.Media.FFMpeg;

/// <summary>Where <see cref="SnapshotService"/> finds <c>ffmpeg</c>, and how long a snapshot may take.</summary>
public class SnapshotOptions
{
    /// <summary>
    /// The full path of the <c>ffmpeg</c> executable; <c>ffprobe</c> is taken from the same folder. A relative path is
    /// refused, and so, on Windows, is a path that names no <c>.exe</c> (judged without trailing dots and spaces, as
    /// Windows opens it): a batch file (<c>.cmd</c>, <c>.bat</c>) would run through <c>cmd</c>, which reads the
    /// arguments, the input's path among them. <c>null</c> (the default): found on <c>PATH</c>, in its rooted entries only, never in the working
    /// directory.
    /// </summary>
    public string? FFMpegPath { get; set; }

    /// <summary>
    /// How long one <c>ffmpeg</c> run may take before it is stopped, with every process it started, and the snapshot
    /// throws <see cref="TimeoutException"/>. Two minutes by default. Applies when the service starts <c>ffmpeg</c>
    /// itself, and to the <c>ffprobe</c> run of a snapshot without a size; an <c>IProcessHelper</c> passed to the service
    /// runs <c>ffmpeg</c> on its own terms. The <c>CancellationToken</c> of a snapshot stops <c>ffprobe</c>, not a
    /// running <c>ffmpeg</c>.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(2);
}

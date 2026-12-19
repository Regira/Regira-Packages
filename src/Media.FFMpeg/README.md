# Regira.Media.FFMpeg

Video backend for [Regira Media](https://regira.github.io/Regira-Packages/src/Common.Media/), built on [FFMpegCore](https://www.nuget.org/packages/FFMpegCore). `VideoManager` implements `IVideoService` and `ICompressService`: it reads a video's frame rate and size, and compresses a video to VP9/WebM at the frame rate and size it is given. `SnapshotService` extracts one frame as an image, at a position or the first frame.

## Installation

```xml
<PackageReference Include="Regira.Media.FFMpeg" Version="6.*" />
```

- The FFMpeg binaries, `ffmpeg` and `ffprobe`, must be on `PATH`; the package does not ship them. Builds for each platform are listed at [ffmpeg.org](https://ffmpeg.org/download.html).
- `SnapshotService` starts `ffmpeg` directly with its arguments one by one, no shell, on any platform: from `SnapshotOptions.FFMpegPath` (on Windows it must name an `.exe`, so a `.cmd` or `.bat` wrapper, which `cmd` would run reading its arguments, is refused), or else the first on `PATH`'s full-path entries, never the working directory. `ffprobe` and `ffmpeg` both read the input as a local file only (`-protocol_whitelist file`). A run past `SnapshotOptions.Timeout` (two minutes by default), the `ffprobe` run of a snapshot without a size included, is stopped with every process it started.

## Documentation

- [Video processing](https://regira.github.io/Regira-Packages/src/Common.Media/docs/video.html) — compression settings, snapshot parameters, and what each one defaults to

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).

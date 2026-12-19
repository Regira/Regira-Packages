# Regira Media

Regira Media provides video processing — compression and snapshot extraction — via FFMpeg.

## Projects

| Project | Package | Backend |
|---------|---------|---------|
| `Media.FFMpeg` | `Regira.Media.FFMpeg` | FFMpegCore |

## Installation

```xml
<PackageReference Include="Regira.Media.FFMpeg" Version="6.*" />
```

The FFMpeg binaries, `ffmpeg` and `ffprobe`, must be on `PATH`. `VideoManager` also finds them where
`FFMpegCore.GlobalFFOptions` points; `SnapshotService` takes the full path of `ffmpeg` from
`SnapshotOptions.FFMpegPath` (with `ffprobe` beside it; on Windows it must name an `.exe`, so a `.cmd` or `.bat`
wrapper, which `cmd` would run reading its arguments, is refused) or else finds it in `PATH`'s full-path entries, never in the working directory.

## VideoManager

Implements `ICompressService` and `IVideoService`.

```csharp
using Regira.Media.FFMpeg;

var vm = new VideoManager();
```

### Get video metadata

<!-- no-compile -->
```csharp
VideoSettings? info = await vm.GetInfo(videoFile);
// info.Size (Size2D: width × height), info.FrameRate
```

### Compress

Encodes to VP9/WebM at a fixed quality (constant rate factor 31). `FrameRate` sets the output's frames per second
and `Size` its dimensions. Left `null`, `FrameRate` keeps the source's frame rate and `Size` becomes half its width and
height; the settings object itself is not changed.

<!-- no-compile -->
```csharp
IMemoryFile? compressed = await vm.Compress(videoFile, new VideoSettings
{
    Size      = new Size2D(1280, 720),
    FrameRate = 30
});
```

## SnapshotService

Extracts a single frame as an `IImageFile`. It starts `ffmpeg` directly, with its arguments one by one, so no shell
reads the input's path, on any platform. A run that takes longer than `SnapshotOptions.Timeout` (two minutes by
default) is stopped with every process it started, and `Snapshot` throws `TimeoutException`. An `IProcessHelper`
passed as the second constructor argument starts it instead (`ExecuteFile`), on its own terms: the timeout is then its
own.

<!-- no-compile -->
```csharp
var snapshots = new SnapshotService(imageService, options: new SnapshotOptions
{
    FFMpegPath = @"C:\Tools\ffmpeg\bin\ffmpeg.exe",   // optional: else the first ffmpeg on PATH
    Timeout = TimeSpan.FromSeconds(30)
});

IImageFile? thumb = await snapshots.Snapshot(videoFile,
    size: new ImageSize(640, 360),
    time: TimeSpan.FromSeconds(5));
```

| Parameter | Type | Default | Description |
|-----------|------|---------|-------------|
| `input` | `IBinaryFile` | *(required)* | Source video |
| `size` | `ImageSize?` | `null` | Output dimensions (`null`: the video's own, read with `ffprobe`) |
| `time` | `TimeSpan?` | `null` | Frame position (`null`: the first frame) |

## Notes

- `SnapshotService` requires an `IImageService` (inject `Regira.Drawing.SkiaSharp.Services.ImageService`).
- Output codec is VP9 / WebM.

## Overview

1. [Index](../README.md) — Overview, models, and API reference
1. [Examples](examples.md) — Thumbnail, watermark, badge builder, and API service pattern
1. **[Video processing](video.md)** — Video compression and snapshot extraction via FFMpeg

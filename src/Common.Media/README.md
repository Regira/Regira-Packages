# Regira Drawing

Regira Drawing is a .NET image processing library that provides a **consistent abstraction** over image manipulation, format conversion, and multi-layer composition. All operations are available through a single `IImageService` interface, implemented by both backends.

## Projects

| Project | Package | Purpose |
|---------|---------|---------|
| `Common.Media` | `Regira.Media` | Shared abstractions, models, DTOs, and `ImageBuilder` |
| `Drawing.SkiaSharp` | `Regira.Drawing.SkiaSharp` | **Preferred** — cross-platform (SkiaSharp) |
| `Drawing.GDI` | `Regira.Drawing.GDI` | Windows-only alternative (GDI+) |

## Installation

```xml
<!-- Preferred (cross-platform) -->
<PackageReference Include="Regira.Drawing.SkiaSharp" Version="6.*" />

<!-- Windows-only alternative -->
<PackageReference Include="Regira.Drawing.GDI" Version="6.*" />
```

## Quick Start

<!-- no-compile -->
```csharp
// Register
services.AddSingleton<IImageService, Regira.Drawing.SkiaSharp.Services.ImageService>();

// Use
using var image   = await imageService.Parse(inputBytes);
if (image == null) return null;   // not an image
var size          = await imageService.GetDimensions(image);
using var resized = size.Width > 200 || size.Height > 200   // Resize also enlarges
    ? await imageService.Resize(image, new ImageSize(200, 200))
    : null;
using var webp    = await imageService.ChangeFormat(resized ?? image, ImageFormat.Webp);
return webp.GetBytes()!;
```

## Core Models

### IImageFile / ImageFile

Represents an image held in memory. Implements `IDisposable`.

| Property | Type | Description |
|----------|------|-------------|
| `Bytes` | `byte[]?` | Raw encoded image bytes |
| `Stream` | `Stream?` | Stream-based access |
| `Size` | `ImageSize?` | Width × height |
| `Format` | `ImageFormat?` | Detected or set format |
| `ContentType` | `string?` | MIME type |

### ImageSize

```csharp
var size   = new ImageSize(800, 600);
var half   = size / 2;          // (400, 300)
var square = (ImageSize)128;    // (128, 128) — implicit from int
```

| Member | Description |
|--------|-------------|
| `Width`, `Height` | Integer dimensions |
| `Empty` | `(0, 0)` sentinel |
| `*`, `/` operators | Scale by integer factor |
| Implicit from `int` | Creates a square of that side |
| Implicit from `int[]` | `[width, height]` |

### Color

RGBA struct with hex string support.

| Format | Example | Alpha |
|--------|---------|-------|
| `#RGB` | `#F00` | 255 (opaque) |
| `#RGBA` | `#F008` | from hex |
| `#RRGGBB` | `#FF0000` | 255 (opaque) |
| `#RRGGBBAA` | `#FF000080` | from hex |
| Static constants | `Color.White`, `Color.Black`, `Color.Transparent` | |

```csharp
Color c = "#FF000080";   // implicit from string
string rgb  = c.Hex;    // "#FF0000"
string rgba = c.HexA;   // "#FF000080"
```

### ImageFormat

```
Png  Jpeg  Webp  Gif  Bmp  Tiff  Ico  Heif  Tga  Wbmp  …
```

### ImageEdgeOffset

CSS-style distance from each edge.

<!-- no-compile -->
```csharp
new ImageEdgeOffset(top: 10, left: 20, bottom: 10, right: 20)
new ImageEdgeOffset(10, 20)   // top + left; Bottom and Right stay null
```

### ImagePosition

Flags enum for layer alignment. Combine with `|`.

| Value | Description |
|-------|-------------|
| `Absolute` | Use `Offset` coordinates directly |
| `Left` / `Right` | Horizontal edge alignment |
| `Top` / `Bottom` | Vertical edge alignment |
| `HCenter` | Horizontal center |
| `VCenter` | Vertical center |

### ImageLayerOptions

Controls how a layer is positioned and rendered when composited.

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Size` | `ImageSize?` | *(natural size)* | Override layer dimensions |
| `Margin` | `int` | `0` | Inset from the position anchor |
| `Position` | `ImagePosition` | `Absolute` | Alignment within the canvas |
| `Offset` | `ImageEdgeOffset?` | `(0, 0)` | Pixel offset for `Absolute` positioning |
| `Rotation` | `int` | `0` | Clockwise rotation in degrees |
| `Opacity` | `float` | `1.0` | Transparency (0 = invisible, 1 = opaque) |

## IImageService — Image Operations

`IImageService` is a composite of five focused sub-interfaces. Every method returns a `Task` and accepts an optional trailing `CancellationToken` (omitted below for brevity).

### Parsing

<!-- no-compile -->
```csharp
Task<IImageFile?> Parse(Stream? stream)
Task<IImageFile?> Parse(byte[]? bytes)
Task<IImageFile?> Parse(byte[] rawBytes, ImageSize size, ImageFormat? format = null)
Task<IImageFile?> Parse(IMemoryFile file)
```

Check the result before using it: for content it cannot decode, such as an uploaded file that is not an image, the SkiaSharp backend returns `null` and the GDI backend throws `ArgumentException`. Every other operation given such a file, or an empty one, throws `ArgumentException` on both.

The raw-pixels overload takes 4 bytes per pixel in B, G, R, A order, rows from top to bottom with no padding between them: exactly `width × height × 4` bytes (`RawPixelUtility.RequiredLength(size)`, `Regira.Media.Drawing.Utilities`), with straight alpha, as Docnet's `GetImage()` renders a page. Both backends check that length before they read a byte: another length, a width or height that is not positive, or a size whose bytes no array can hold throws `ArgumentException` naming the numbers; an implementation of your own calls `RawPixelUtility.EnsureLength` first. Take the width, height and bytes from one source, never pixels from a request with a size from elsewhere. The backends agree on opaque pixels only: GDI keeps the straight alpha, SkiaSharp reads it as premultiplied and draws onto white, so its image is opaque and a semi-transparent pixel (an anti-aliased edge of coloured text) comes out lighter than it is.

A stream you pass in stays open, and disposing it is up to you. The SkiaSharp backend's parsed file keeps a stream that can seek and reads it again for every operation, so dispose the stream after the last one; disposing the parsed file disposes it too. `Parse` copies a stream that cannot seek, such as an unbuffered request body, into memory. The stream of an uploaded `IFormFile` can normally seek, so it is kept: leave it open until the last operation. An `ImageFile` you build yourself for SkiaSharp needs a stream that can seek.

### Size limit

A decoded image takes width × height × 4 bytes whatever its file size, so every bitmap the library makes is held to `ImageLimits.MaxPixels` (`Regira.Media.Drawing.Utilities`): 268,435,456 pixels (256 megapixels, 16,384 × 16,384) by default, about 1 GiB decoded. A 200-megapixel phone sensor, a 150-megapixel medium-format camera and an A4 page scanned at 1,200 dpi (about 140 megapixels) all fit. Past it, `ArgumentException` naming `ImageLimits.MaxPixels`:

- decoding (`Parse`, `GetDimensions` and every transform of an encoded image), checked from the header before the pixels are decoded;
- the raw-pixels `Parse`, from the size given;
- the size a transform makes: `Create`, `CreateTextImage`, `Resize` and `ResizeFixed` (an aspect ratio that turns a small target into a huge one included), `CropRectangle`, a rotation's bounding box and a drawing's canvas.

The barcode, OCR, printing and PDF-to-image packages apply the same limit to the images they read and the bitmaps they make. Where the decoder cannot be asked first (OCR, and barcode reading with Spire), `ImageHeaderUtility.EnsureWithinLimit` reads the size from the headers: the largest frame or page anywhere in a PNG (APNG frames too), JPEG, GIF (every frame, and the frames together), BMP, WebP (animation frames too), TIFF, BigTIFF, PNM or JPEG 2000 (past four components, its area once per four). An image whose size it cannot read is refused with `ArgumentException` naming `ImageLimits.AllowUnsizedImages`, which passes such images to the decoder unchecked. A read takes several times the bitmap: the barcode and OCR guides give the measured multiples. The limit is one setting for the whole process; set it once at startup:

```csharp
using Regira.Media.Drawing.Utilities;

// a host that renders A0 drawings scanned at 600 dpi, about 560 megapixels each
ImageLimits.MaxPixels = 600_000_000;
```

The limit bounds one bitmap, not a request: cap a request's body size and how many images it may hold in the host. A size an encoder cannot write (WebP takes at most 16,383 pixels a side, JPEG 65,500) throws `ArgumentException` too, and so does a format SkiaSharp has no encoder for (GIF, BMP, ICO), at any size.

### Format

<!-- no-compile -->
```csharp
Task<ImageFormat> GetFormat(IImageFile input)
Task<IImageFile>  ChangeFormat(IImageFile input, ImageFormat targetFormat)
```

### Transform

<!-- no-compile -->
```csharp
Task<ImageSize>  GetDimensions(IImageFile input)
Task<IImageFile> Resize(IImageFile input, ImageSize wantedSize, int quality = 100)     // preserves aspect ratio; scales up as well as down: compare GetDimensions first to only shrink
Task<IImageFile> ResizeFixed(IImageFile input, ImageSize size, int quality = 100)      // ignores aspect ratio
Task<IImageFile> CropRectangle(IImageFile input, ImageEdgeOffset rect)
Task<IImageFile> Rotate(IImageFile input, int degrees, Color? background = null)
Task<IImageFile> FlipHorizontal(IImageFile input)
Task<IImageFile> FlipVertical(IImageFile input)
```

> **Default quality** follows the type you call through: 100 on `IImageService`, 80 on the concrete SkiaSharp `ImageService`. On SkiaSharp, a quality below 100 passes the pixels through a lossy JPEG round trip, which drops transparency; the output keeps the source's format (a PNG stays PNG). Pass 100 for a PNG with alpha, and call `ChangeFormat(image, ImageFormat.Jpeg)` when you need JPEG bytes. GDI ignores `quality`: a resize re-encodes in the source's own format at 80, so a JPEG loses detail and a PNG keeps its alpha.

### Color

<!-- no-compile -->
```csharp
Task<Color>      GetPixelColor(IImageFile input, int x, int y)
Task<IImageFile> MakeTransparent(IImageFile input, Color? color = null)  // null = light gray (245, 245, 245)
Task<IImageFile> MakeOpaque(IImageFile input)
```

`MakeTransparent` clears the pixels of exactly that colour, matching its red, green and blue, and returns a PNG; every
other pixel keeps its colour and alpha. A photo's background is seldom one exact colour, so it clears little there.

### Draw / Create

<!-- no-compile -->
```csharp
Task<IImageFile> Create(ImageSize size, Color? backgroundColor = null, ImageFormat? format = null)
Task<IImageFile> CreateTextImage(LabelImageOptions? options = null)
Task<IImageFile> Draw(IEnumerable<ImageLayer> items, IImageFile? target = null)
```

## Layer Composition — ImageBuilder

`ImageBuilder` composes multiple layers onto a single canvas using a fluent API.

### Registration

<!-- no-compile -->
```csharp
services.AddSingleton<IImageService, Regira.Drawing.SkiaSharp.Services.ImageService>();
services.AddSingleton<IImageCreator, CanvasImageCreator>();
services.AddSingleton<IImageCreator, LabelImageCreator>();
services.AddSingleton<IImageCreator>(provider =>
    AggregateImageCreator.Create(
        provider.GetRequiredService<IImageService>(),
        provider.GetServices<IImageCreator>()
    )
);
```

### Fluent API

<!-- no-compile -->
```csharp
var result = await new ImageBuilder(imageService, imageCreators)
    .SetBaseLayer(new CanvasImageOptions { Size = new ImageSize(800, 600), BackgroundColor = Color.White })
    .Add(layer1, layer2, layer3)
    .Build();
```

### SetBaseLayer overloads

| Overload | Description |
|----------|-------------|
| `SetBaseLayer(IImageFile target)` | Existing image as canvas |
| `SetBaseLayer(CanvasImageOptions options)` | Create a blank canvas |
| `SetBaseLayer(IImageLayer layer)` | Any resolved `IImageLayer` |

If no base layer is set, `Build()` auto-calculates a canvas that fits all added layers.

### Layer types

Three generic types let you add image files, canvases, or labels as layers:

<!-- no-compile -->
```csharp
// Existing image — pin to bottom-right
new ImageLayer { Source = imageFile,
                 Options = new() { Position = ImagePosition.Right | ImagePosition.Bottom, Margin = 10 } }

// Blank colored rectangle — absolute position
new ImageLayer<CanvasImageOptions> { Source = new() { Size = new ImageSize(100, 30), BackgroundColor = "#0000FF80" },
                                     Options = new() { Offset = new ImageEdgeOffset(top: 20, left: 15) } }

// Text label — centered with rotation and opacity
new ImageLayer<LabelImageOptions>  { Source = new() { Text = "DRAFT", FontSize = 32, TextColor = "#FF0000",
                                                       BackgroundColor = Color.Transparent },
                                     Options = new() { Position = ImagePosition.HCenter | ImagePosition.VCenter,
                                                       Rotation = -30, Opacity = 0.4f } }
```

### Custom IImageCreator

Implement `IImageCreator<T>` — or derive from `ImageCreatorBase<T>` and override the async `Create` — to make
`ImageBuilder` understand any source type. `Regira.Office.Barcodes` ships one that turns a `BarcodeInput` into a layer:

<!-- no-compile -->
```csharp
// Regira.Office.Barcodes.Drawing.BarcodeImageCreator
public class BarcodeImageCreator(IBarcodeWriter barcodeWriter) : ImageCreatorBase<BarcodeInput>
{
    public override async Task<IImageFile?> Create(BarcodeInput input, CancellationToken cancellationToken = default)
        => await barcodeWriter.Create(input);
}

services.AddSingleton<IImageCreator, BarcodeImageCreator>();
```

## Text Images

```csharp
IImageService imageService = new Regira.Drawing.SkiaSharp.Services.ImageService();

using var img = await imageService.CreateTextImage("Hello World");   // implicit string shorthand
```

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Text` | `string` | *(required)* | Content to render, on one line with SkiaSharp (a `\n` renders as a glyph; GDI breaks the line): compose one text layer per line |
| `FontName` | `string?` | `"Arial"` | Font family |
| `FontSize` | `int?` | `15` | Size in points |
| `Padding` | `int?` | `0` | Padding in pixels |
| `TextColor` | `Color?` | `#000000FF` | Foreground color |
| `BackgroundColor` | `Color?` | `#FFFFFFFF` | Background fill |

> Use `Color.Transparent` as background when compositing the label over another image.

## SkiaSharp vs GDI

| Feature | `Drawing.SkiaSharp` | `Drawing.GDI` |
|---------|---------------------|---------------|
| **Recommended** | ✓ | – |
| **Cross-platform** | ✓ (Win / Linux / macOS) | Windows only |
| **Default resize quality** | 80 on the class, 100 through `IImageService` | ignored: a resize re-encodes at 80 |
| **EXIF auto-rotate** | – | – |
| **Engine** | Google Skia | GDI+ (`System.Drawing.Common`) |

Both implement `IImageService` and are interchangeable in consuming code.

Neither backend applies a photo's EXIF orientation: read it with SkiaSharp and turn the image before resizing. `Rotate` turns clockwise for positive degrees. `SKCodec.Create(stream)` closes the stream it is given; wrapping the stream in an `SKManagedStream` leaves it open:

```csharp
using SkiaSharp;
using System.IO;

using var stream = File.OpenRead("photo.jpg");
SKEncodedOrigin? origin;
using (var codec = SKCodec.Create(new SKManagedStream(stream, disposeManagedStream: false)))
{
    origin = codec?.EncodedOrigin; // null when the file is not an image
}
stream.Position = 0; // ready for Parse
```

## DTOs & API Integration

`Common.Media` ships DTO types for JSON API contracts. `DtoExtensions` converts them to domain objects.

| DTO | Description |
|-----|-------------|
| `ImageLayerDto` | Image bytes + draw options |
| `ImageLayerOptionsDto` | Draw options: unit, size, position, rotation, opacity |
| `CanvasImageDto` | Blank canvas definition |
| `CanvasImageLayerDto` | Canvas with draw positioning |
| `LabelImageLayerDto` | Text content + label style + draw options |

All measurement properties (`Width`, `Height`, `Top`, `Left`, …) are `float` and interpreted according to the DTO's `DimensionUnit` property, of type `LengthUnit`:

| `LengthUnit` | Description |
|--------------|-------------|
| `Points` | Points / pixels (default) |
| `Inches` | Physical inches |
| `Millimeters` | Physical millimeters |
| `Percent` | Relative to canvas size |

A live demo is available at [services.regira.com/office](https://services.regira.com/office/index.html) — endpoint `/drawing/create`, samples at `/drawing/samples/**`.

## Overview

1. **[Index](https://regira.github.io/Regira-Packages/src/Common.Media/)** — Overview, models, and API reference
1. [Examples](https://regira.github.io/Regira-Packages/src/Common.Media/docs/examples.html) — Thumbnail, watermark, badge builder, and API service pattern
1. [Video processing](https://regira.github.io/Regira-Packages/src/Common.Media/docs/video.html) — Video compression and snapshot extraction via FFMpeg

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).

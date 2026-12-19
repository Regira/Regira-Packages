# Regira Office.Barcodes AI Agent Instructions

---

## Module Context

Part of **Regira Office**. For routing and full module overview, see [`office.instructions.md`](./office.instructions.md).

| Namespace | Covers |
|---|---|
| `Regira.Office.Barcodes` | Barcode and QR code generation and scanning |

Exact usings: `office.namespaces.md`.

> **A QR code *is* a barcode** — specifically the 2D `BarcodeFormat.QRCode`. This module treats QR as a subset of barcodes: `QRCodeInput : BarcodeInput`, and `IQRCodeService` is just a QR-restricted convenience over `IBarcodeService`. Anything QR can also be done through the general barcode services. See [Barcode vs QR — which to use](#barcode-vs-qr--which-to-use).

**Related:**
- **Media / Drawing** — `IImageFile` is the return type of `Create()`. `get_package(id: "Regira.Media", section: "media.instructions")`, or `media.instructions.md` locally.
- **IO.Storage** — `IMemoryFile` for file input/output. `get_package(id: "Regira.IO.Storage", section: "io.storage.instructions")`, or `io.storage.instructions.md` locally.

---

## Installation

```bash
# ZXing — recommended (all formats, cross-platform)
dotnet add package Regira.Office.Barcodes.ZXing

# Spire — all formats, Windows only
dotnet add package Regira.Office.Barcodes.Spire

# QRCoder — write-only QR
dotnet add package Regira.Office.Barcodes.QRCoder

# UziGranot — embedded QR, no external dependency
dotnet add package Regira.Office.Barcodes.UziGranot
```

---

## Backend Comparison

| Package | Backend | Formats | Read | Write | Platform |
|---|---|---|---|---|---|
| `Regira.Office.Barcodes.ZXing` | ZXing.Net (SkiaSharp) | All 13 | ✓ | ✓ | **Cross-platform** |
| `Regira.Office.Barcodes.Spire` | FreeSpire.Barcode (GDI+) | All 13 | ✓ | ✓ | Windows only |
| `Regira.Office.Barcodes.QRCoder` | QRCoder (GDI+) | QR only | — | ✓ | Windows only |
| `Regira.Office.Barcodes.UziGranot` | Embedded CPOL (GDI+) | QR only | ✓ | ✓ | Windows only |

> Only **ZXing** is cross-platform. 
> Spire, QRCoder, and UziGranot render through `Regira.Drawing.GDI` / `System.Drawing` (GDI+), which is **Windows-only**.

**Default recommendation:** Use `ZXing` for general use — all formats, read + write, and the only fully cross-platform backend.

### Implementation classes

Each backend lives in its own namespace. Note that **QRCoder is write-only QR** and ships only a writer (`QRCodeWriter`, not `QRCodeService`):

| Package | Barcode service | QR service |
|---|---|---|
| `…ZXing` | `Regira.Office.Barcodes.ZXing.BarcodeService` | `Regira.Office.Barcodes.ZXing.QRCodeService` |
| `…Spire` | `Regira.Office.Barcodes.Spire.BarcodeService` | `Regira.Office.Barcodes.Spire.QRCodeService` |
| `…UziGranot` | — | `Regira.Office.Barcodes.UziGranot.QRCodeService` |
| `…QRCoder` | — | `Regira.Office.Barcodes.QRCoder.QRCodeWriter` *(write-only — `IQRCodeWriter`, no `Read`)* |

There is no `Add…` extension: register the classes yourself. None keeps state between calls, so a singleton is safe:

```csharp
using Regira.Office.Barcodes.Abstractions;

services.AddSingleton<IBarcodeService, Regira.Office.Barcodes.ZXing.BarcodeService>();
services.AddSingleton<IQRCodeService, Regira.Office.Barcodes.ZXing.QRCodeService>();
```

---

## Interfaces

### `IBarcodeWriter`

<!-- no-compile -->
```csharp
Task<IImageFile> Create(BarcodeInput input, CancellationToken cancellationToken = default);
```

### `IBarcodeReader`

<!-- no-compile -->
```csharp
Task<BarcodeReadResult?> Read(IImageFile img, BarcodeFormat? format = null, CancellationToken cancellationToken = default);
```

### `IQRCodeWriter`

<!-- no-compile -->
```csharp
Task<IImageFile> Create(QRCodeInput input, CancellationToken cancellationToken = default);
```

### `IQRCodeReader`

<!-- no-compile -->
```csharp
Task<BarcodeReadResult?> Read(IImageFile qrCode, CancellationToken cancellationToken = default);
```

### `IQRCodeService` (extends `IQRCodeWriter` + `IQRCodeReader`)

QR-restricted convenience over the barcode services. Note that `Create` takes a **`QRCodeInput`** (a `string` works via its implicit conversion) and QR `Read` has **no `format` parameter** — it always scans for `BarcodeFormat.QRCode`:

<!-- no-compile -->
```csharp
Task<IImageFile>          Create(QRCodeInput input, CancellationToken cancellationToken = default);
Task<BarcodeReadResult?>  Read(IImageFile qrCode, CancellationToken cancellationToken = default);
```

### `IBarcodeService` (extends `IBarcodeReader` + `IBarcodeWriter`)

<!-- no-compile -->
```csharp
Task<IImageFile>          Create(BarcodeInput input, CancellationToken cancellationToken = default);
Task<BarcodeReadResult?>  Read(IImageFile img, BarcodeFormat? format = null, CancellationToken cancellationToken = default);
```

---

## Models

### `BarcodeInput`

| Property | Type | Default | Description |
|---|---|---|---|
| `Content` | `string` | *(required)* | Data to encode |
| `Format` | `BarcodeFormat` | `Code128` | Barcode format (e.g. `BarcodeFormat.Code128`) |
| `Size` | `ImageSize` | `400 × 100` | Output image dimensions |
| `Color` | `Color` | `Black` | Foreground color (ignored by QRCoder and UziGranot, which always draw black) |
| `BackgroundColor` | `Color` | `White` | Background color (ignored by Spire, QRCoder and UziGranot, which always draw white) |

A `string` converts implicitly to a `BarcodeInput` (`Content`-only), so `await bc.Create("ABC-1234")` works.

Every service holds the bitmap it makes, and the image it reads, to `ImageLimits.MaxPixels`
(`Regira.Media.Drawing.Utilities`, 256 megapixels by default): a `Size` past it, or an image whose header declares
more, throws `ArgumentException` before the library allocates.

A read takes several times the bitmap's 4 bytes a pixel. Measured on one 16-megapixel image (Windows x64), the peak
memory of a read was about 11 bytes a pixel with ZXing (16 bytes a pixel of managed memory allocated along the way),
33 with Spire (136 allocated), so an image at the default limit costs about 2.7 GiB with ZXing and 8 GiB with Spire.
For a host that reads uploads, lower the limit to what a barcode photo needs, once at startup:
`ImageLimits.MaxPixels = 40_000_000;`. Spire checks the size from the header (PNG, JPEG, GIF with every frame, BMP,
WebP, TIFF, BigTIFF, PNM, JPEG 2000) and refuses an image it cannot size (`ImageLimits.AllowUnsizedImages` passes it to Spire
unchecked); ZXing decodes through SkiaSharp, which reads the size itself.

### `QRCodeInput`

A subclass of `BarcodeInput` used by the QR services. Its constructor sets `Format = BarcodeFormat.QRCode` and a square `Size` of 400 × 400 (`BarcodeDefaults.Size.Width`). A `string` converts implicitly, so `await qr.Create("https://…")` works.

### `BarcodeReadResult`

| Property | Type | Description |
|---|---|---|
| `Contents` | `string[]?` | Decoded values (one per barcode found) |
| `Format` | `BarcodeFormat?` | Detected format |

---

## Usage

```csharp
// Generate a QR code
IQRCodeService qr = new Regira.Office.Barcodes.ZXing.QRCodeService();
IImageFile img = await qr.Create("https://example.com");

// Generate a Code128 barcode
IBarcodeService bc = new Regira.Office.Barcodes.ZXing.BarcodeService();
IImageFile barcode = await bc.Create(new BarcodeInput { Content = "ABC-1234" });

// Read / scan a barcode
BarcodeReadResult? result = await bc.Read(barcode);
Console.WriteLine(result?.Contents?[0]);  // "ABC-1234"
```

> **Output format:** all backends return a **JPEG**; `BarcodeInput` has no output-format option. Save with a `.jpg` extension, or re-encode via `IImageService.ChangeFormat`.

**Quiet zone.** ZXing draws each format's quiet zone, the blank border a reader needs, inside the requested `Size`.
Keep it when you place the image: an EAN or UPC cropped to its bars does not decode.

**GS1-128** (an SSCC, application identifier 00): `BarcodeFormat` has no GS1 value. On ZXing, prefix `Content` with
FNC1, `(char)0x00F1`, and use `Code128`: `new BarcodeInput { Content = "ñ" + "00" + sscc, Format = BarcodeFormat.Code128 }`.
Reading it back returns the digits without the FNC1.

---

## Barcode vs QR — which to use

A QR code is just one barcode format (`BarcodeFormat.QRCode`), so there are two overlapping entry points:

- **`IBarcodeService`** — general purpose. `Create(BarcodeInput)` with any `Format`; `Read(img, format?)` scans any (or a specified) format. Use for 1D barcodes (Code128, EAN, …), DataMatrix, PDF417, **and** QR.
- **`IQRCodeService`** — QR-only convenience. `Create(QRCodeInput)` (string-friendly) and `Read(qrCode)` hard-wired to QR. Use when you only deal with QR and want the smaller surface.

`new BarcodeService().Create(new BarcodeInput { Content = "…", Format = BarcodeFormat.QRCode })` and `new QRCodeService().Create("…")` produce the same QR image.


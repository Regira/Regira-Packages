# Regira Office.OCR AI Agent Instructions

---

## Module Context

Part of **Regira Office**. For routing and full module overview, see [`office.instructions.md`](./office.instructions.md).

| Namespace | Covers |
|---|---|
| `Regira.Office.OCR` | Optical character recognition via Tesseract and PaddleOCR |

Exact usings: `office.namespaces.md`.

**Related:**
- **IO.Storage** — `IMemoryFile` used as image input. `get_package(id: "Regira.IO.Storage", section: "io.storage.instructions")`, or `io.storage.instructions.md` locally.
- **Media / Drawing** — image preprocessing before OCR. `get_package(id: "Regira.Media", section: "media.instructions")`, or `media.instructions.md` locally.

---

## Installation

```bash
# Tesseract — English bundled, more by .traineddata; Windows natives bundled
dotnet add package Regira.Office.OCR.Tesseract

# PaddleOCR — multilingual including Chinese, Windows-only
dotnet add package Regira.Office.OCR.PaddleOCR
```

---

## Backend Comparison

| Package | Engine | Languages | Platform |
|---|---|---|---|
| `Regira.Office.OCR.Tesseract` | Tesseract 5 | English bundled; others from their `.traineddata` | Windows natives bundled; on Linux or macOS, install the Tesseract 5 and Leptonica natives |
| `Regira.Office.OCR.PaddleOCR` | PaddleOCR (ONNX) | 12 scripts: English, Latin, Chinese, Korean, Arabic, Cyrillic, East Slavic, Devanagari, Greek, Tamil, Telugu, Thai | Windows only |

---

## `IOcrService`

<!-- no-compile -->
```csharp
Task<OcrResult> Read(IMemoryFile imgFile, string? lang = null, CancellationToken cancellationToken = default);
```

`OcrResult` exposes `string Language` and `string? Text`.

Pass `lang` as an ISO 639-1 code (`"en"`, `"nl"`, `"zh"`). When `null`, Tesseract uses its `Options.Language` and
PaddleOCR the English model. When no text is detected, `Text` is an empty string, not `null`; it is declared `string?`,
so test it with `string.IsNullOrWhiteSpace`.

There is no `Add…` extension: register the backend yourself. Neither `OcrManager` keeps state between calls (each
`Read` builds its own engine), so a singleton is safe:

```csharp
using Regira.Office.OCR.Abstractions;

services.AddSingleton<IOcrService, Regira.Office.OCR.PaddleOCR.OcrManager>();
```

Tesseract takes its `Options` through the constructor, so register an instance:
`services.AddSingleton<IOcrService>(new Regira.Office.OCR.Tesseract.OcrManager(new() { DataDirectory = "./tessdata" }));`.

---

## Tesseract

The package brings Tesseract's native libraries (Windows x86 and x64) and `eng.traineddata`, which its build copies
to the output's `tessdata/` folder. The default `DataDirectory`, `./tessdata`, finds it there whatever the working
directory: a relative `DataDirectory` that does not exist under the working directory resolves against the output
folder (`AppContext.BaseDirectory`), and an empty one leaves the folder to Tesseract's `TESSDATA_PREFIX` (a system
`tessdata`). For another language, add its `.traineddata` from
`github.com/tesseract-ocr/tessdata` to that folder, named by the ISO 639-2 code `lang` maps to: `nl` → `nld.traineddata`,
`fr` → `fra`, `de` → `deu`. The input is an image: render a PDF's pages first (`IPdfToImageService`).

<!-- no-compile -->
```csharp
var ocr = new Regira.Office.OCR.Tesseract.OcrManager(new OcrManager.Options
{
    Language      = "en",
    DataDirectory = "./tessdata"
});

OcrResult result = await ocr.Read(imageFile);
string? text     = result.Text;

OcrResult nl = await ocr.Read(imageFile, lang: "nl");
```

---

## PaddleOCR

Uses bundled local model files (`Sdcb.PaddleOCR.Models.LocalV5`). No external data directory required.

<!-- no-compile -->
```csharp
var ocr = new Regira.Office.OCR.PaddleOCR.OcrManager();

OcrResult result = await ocr.Read(imageFile);
string? text     = result.Text;

OcrResult zh = await ocr.Read(imageFile, lang: "zh");
OcrResult nl = await ocr.Read(imageFile, lang: "nl");
```

`lang` selects the PP-OCRv5 model for that language's **script**, not the language itself: `"zh"`/`"cn"` → Chinese,
`"ko"` → Korean, `"ar"`/`"fa"`/`"ur"`/`"ug"` → Arabic, `"ru"`/`"uk"`/`"be"` → East Slavic,
`"bg"`/`"mk"`/`"sr"`/`"mn"` → Cyrillic, `"hi"`/`"mr"`/`"ne"`/`"sa"` → Devanagari, `"el"` → Greek, `"ta"` → Tamil,
`"te"` → Telugu, `"th"` → Thai, and the Latin-script codes it lists (`"nl"`, `"fr"`, `"de"`, `"es"`, `"pl"`, `"tr"`,
`"vi"`, …) → Latin. `"en"`, unknown codes, and `null` use the English model.

> Depends on `OpenCvSharp4.runtime.win` — **Windows only**.

---

## Notes

- Input is any `IMemoryFile`: `bytes.ToMemoryFile("image/png")` or `ToBinaryFile()`.
- The size an image's headers declare is held to `ImageLimits.MaxPixels` (`Regira.Media.Drawing.Utilities`, 256
  megapixels by default) before Tesseract or PaddleOCR decodes it: the largest frame or page anywhere in the file, and
  a GIF's frames together. Past it, `ArgumentException`. PNG, JPEG, GIF, BMP, WebP, TIFF, BigTIFF, PNM and JPEG 2000 are
  read; an image whose size cannot be read (an EMF, a HEIC) is refused with `ArgumentException` too, unless
  `ImageLimits.AllowUnsizedImages = true` passes it to the decoder unchecked.
- A read takes several times the bitmap's 4 bytes a pixel. Measured on one 16-megapixel image (Windows x64), the
  peak memory of a read was about 10 bytes a pixel with Tesseract and 12 with PaddleOCR, so an image at the default
  limit costs 2.5 to 3 GiB. For a host that reads uploads, lower the limit to what a page scan needs (an A4 page at
  300 dpi is 8.7 megapixels), once at startup: `ImageLimits.MaxPixels = 40_000_000;`.
- Tesseract also runs on Linux and macOS once the Tesseract 5 and Leptonica natives are installed; PaddleOCR is
  Windows-only but bundles models automatically.

---

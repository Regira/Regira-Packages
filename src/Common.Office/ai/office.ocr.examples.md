# Office.OCR — Example: Scanned Invoice Processing

> Context: An accounting app accepts scanned invoice images uploaded by users and extracts the text content for further parsing.

## Tesseract — extract text from a scanned invoice

<!-- no-compile -->
```csharp
var ocr = new Regira.Office.OCR.Tesseract.OcrManager(new Regira.Office.OCR.Tesseract.OcrManager.Options
{
    Language      = "en",
    DataDirectory = "./tessdata"
});

byte[]     imageBytes = await _fileService.GetBytes("scans/invoice-2024-001.jpg") ?? [];
IMemoryFile imgFile   = imageBytes.ToMemoryFile("image/jpeg");

OcrResult result = await ocr.Read(imgFile);
if (!string.IsNullOrWhiteSpace(result.Text))   // no text detected is an empty string
    await ParseInvoiceText(result.Text);
```

## Preprocess before OCR (crop + flatten transparency)

<!-- no-compile -->
```csharp
public async Task<string?> ReadCroppedRegion(byte[] imageBytes)
{
    using var img     = await _imageService.Parse(imageBytes);
    if (img == null) return null;   // not an image (the GDI backend throws ArgumentException)
    using var cropped = await _imageService.CropRectangle(img, new ImageEdgeOffset(top: 50, left: 30, bottom: 50, right: 30));
    using var gray    = await _imageService.MakeOpaque(cropped);

    var result = await _ocr.Read(new ImageFile { Bytes = gray.GetBytes() });
    return result.Text;
}
```

## PaddleOCR — multilingual receipt scanning (Windows)

<!-- no-compile -->
```csharp
var ocr = new Regira.Office.OCR.PaddleOCR.OcrManager();

IMemoryFile scan = receiptBytes.ToMemoryFile("image/png");
OcrResult result = await ocr.Read(scan, lang: "en");
string? text     = result.Text;
```

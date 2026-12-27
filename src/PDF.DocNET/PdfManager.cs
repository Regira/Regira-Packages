using Docnet.Core;
using Docnet.Core.Editors;
using Docnet.Core.Models;
using Docnet.Core.Readers;
using Regira.IO.Abstractions;
using Regira.IO.Extensions;
using Regira.Media.Drawing.Dimensions;
using Regira.Media.Drawing.Models.Abstractions;
using Regira.Media.Drawing.Services.Abstractions;
using Regira.Office.MimeTypes;
using Regira.Office.PDF.Abstractions;
using Regira.Office.PDF.Defaults;
using Regira.Office.PDF.Internal;
using Regira.Office.PDF.Models;
using Regira.Office.PDF.Utilities;
using ImageFormat = Regira.Media.Drawing.Enums.ImageFormat;

namespace Regira.Office.PDF.DocNET;

/// <remarks>
/// Every call into Docnet.Core, and so into PDFium, holds <see cref="PdfiumLock.Sync"/>: PDFium is not thread-safe, and
/// <c>Regira.Office.PDF.PdfPig</c> loads the same copy of it.
/// </remarks>
public class PdfManager(IImageService imageService) : IPdfService
{
    public Task<int> GetPageCount(IMemoryFile pdf, CancellationToken cancellationToken = default)
    {
        lock (PdfiumLock.Sync)
        {
            using var docReader = DocLib.Instance.GetDocReader(pdf.GetBytes(), new PageDimensions());
            return Task.FromResult(docReader.GetPageCount());
        }
    }


    public async Task<IEnumerable<IMemoryFile>> Split(IMemoryFile pdf, IEnumerable<PdfSplitRange> ranges, CancellationToken cancellationToken = default)
    {
        var pageRanges = PdfSplitRanges.Resolve(ranges, await GetPageCount(pdf, cancellationToken));
        var result = new List<IMemoryFile>();
        foreach (var (start, end) in pageRanges)
        {
            byte[] splitBytes;
            lock (PdfiumLock.Sync)
            {
                splitBytes = DocLib.Instance.Split(pdf.GetBytes(), start - 1, end - 1);
            }
            var file = splitBytes.ToMemoryFile(ContentTypes.PDF);
            result.Add(file);
        }
        return result;
    }
    public IMemoryFile Merge(IEnumerable<string> pdfPaths)
    {
        var list = pdfPaths.ToArray();
        var maxBatchSize = 10;
        var batchSize = (int)Math.Ceiling(list.Length / (double)maxBatchSize);
        var partlyMergedPdfs = new List<byte[]>(batchSize);
        for (var i = 0; i < batchSize; i++)
        {
            var pdfBatch = list
                .Skip(i * maxBatchSize)
                .Take(maxBatchSize)
                .Select(File.ReadAllBytes)
                .ToArray();
            byte[] merged;
            lock (PdfiumLock.Sync)
            {
                merged = DocLib.Instance.Merge(pdfBatch);
            }
            partlyMergedPdfs.Add(merged);
        }

        byte[] mergedBytes;
        lock (PdfiumLock.Sync)
        {
            mergedBytes = DocLib.Instance.Merge(partlyMergedPdfs.ToArray());
        }
        return mergedBytes.ToMemoryFile(ContentTypes.PDF);
    }
    public Task<IMemoryFile?> Merge(IEnumerable<IMemoryFile> items, CancellationToken cancellationToken = default)
    {
        byte[]? resultBytes = null;
        foreach (var pdf in items)
        {
            var bytes = pdf.GetBytes();
            if (resultBytes == null)
            {
                resultBytes = bytes;
                continue;
            }
            lock (PdfiumLock.Sync)
            {
                resultBytes = DocLib.Instance.Merge(resultBytes, bytes);
            }
        }

        var ms = resultBytes != null
            ? new MemoryStream(resultBytes)
            : null;
        return Task.FromResult(ms?.ToMemoryFile(ContentTypes.PDF));
    }
    public async Task<IMemoryFile?> RemovePages(IMemoryFile pdf, IEnumerable<int> pages, CancellationToken cancellationToken = default)
    {
        var pagesToRemove = pages.ToHashSet();

        var pageCount = await GetPageCount(pdf, cancellationToken);

        // the runs of consecutive pages that stay, so the order and duplicates of pagesToRemove don't matter
        var ranges = new List<PdfSplitRange>();
        for (var page = 1; page <= pageCount; page++)
        {
            if (pagesToRemove.Contains(page))
            {
                continue;
            }

            var prev = ranges.LastOrDefault();
            if (prev?.End == page - 1)
            {
                prev.End = page;
            }
            else
            {
                ranges.Add(new PdfSplitRange { Start = page, End = page });
            }
        }

        if (ranges.Count == 0)
        {
            return null;
        }

        // one pass over the document, where splitting per run and merging the pieces parses it once per run
        var pageRange = string.Join(",", ranges.Select(r => r.Start == r.End ? $"{r.Start}" : $"{r.Start}-{r.End}"));
        lock (PdfiumLock.Sync)
        {
            return DocLib.Instance.Split(pdf.GetBytes(), pageRange).ToMemoryFile(ContentTypes.PDF);
        }
    }


    public async Task<string> GetText(IMemoryFile pdf, CancellationToken cancellationToken = default)
    {
        var texts = (await GetTextPerPage(pdf, cancellationToken))
            .Select(line => line.Trim());
        return string.Join(Environment.NewLine, texts);
    }
    public Task<IList<string>> GetTextPerPage(IMemoryFile pdf, CancellationToken cancellationToken = default)
    {
        var pageDim = new PageDimensions();
        lock (PdfiumLock.Sync)
        {
            using var docReader = DocLib.Instance.GetDocReader(pdf.GetBytes(), pageDim);

            var pageCount = docReader.GetPageCount();
            var pageTexts = new List<string>(pageCount);
            for (var pageIndex = 0; pageIndex < pageCount; pageIndex++)
            {
                using var pageReader = docReader.GetPageReader(pageIndex);
                var pageText = pageReader.GetText();
                pageTexts.Add(pageText);
            }

            return Task.FromResult<IList<string>>(pageTexts);
        }
    }
    public async Task<IMemoryFile?> RemoveEmptyPages(IMemoryFile pdf, CancellationToken cancellationToken = default)
    {
        var texts = await GetTextPerPage(pdf, cancellationToken);
        var emptyPages = texts
            .Select((x, i) => new { page = i + 1, isEmpty = string.IsNullOrWhiteSpace(x) })
            .Where(x => x.isEmpty)
            .Select(x => x.page)
            .ToArray();

        return emptyPages.Any()
            ? await RemovePages(pdf, emptyPages, cancellationToken)
            : pdf;
    }


    public async Task<IMemoryFile?> ImagesToPdf(ImagesInput input, CancellationToken cancellationToken = default)
    {
        if (imageService == null)
        {
            throw new NullReferenceException($"{nameof(IImageService)} is not initialized");
        }
        if (input.Images.Count == 0)
        {
            return null;
        }

        var maxDim = new[]
        {
            (int)(input.MaxDimensions.Width - (input.Margins.Left + input.Margins.Right)),
            (int)(input.MaxDimensions.Height - (input.Margins.Top + input.Margins.Bottom))
        };
        var jpegImages = new List<JpegImage>();
        foreach (var imgBytes in input.Images)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var imageFile = await imageService.Parse(imgBytes, cancellationToken)
                ?? throw new ArgumentException("An image could not be read.", nameof(input));
            var resized = await imageService.Resize(imageFile, maxDim, cancellationToken: cancellationToken);
            var jpeg = await imageService.ChangeFormat(resized, ImageFormat.Jpeg, cancellationToken);
            jpegImages.Add(new JpegImage
            {
                Bytes = jpeg.Bytes,
                Width = jpeg.Size?.Width ?? 0,
                Height = jpeg.Size?.Height ?? 0
            });
        }

        byte[] pdfBytes;
        lock (PdfiumLock.Sync)
        {
            pdfBytes = DocLib.Instance.JpegToPdf(jpegImages.ToArray());
        }
        return pdfBytes.ToMemoryFile(ContentTypes.PDF);
    }
    public async Task<IList<IImageFile>> ToImages(IMemoryFile pdf, PdfToImagesOptions? options = null, CancellationToken cancellationToken = default)
    {
        // Docnet fits a page's shorter side to the first dimension and its longer side to the second, and refuses a
        // first that is larger, so the size fits either way round
        var size = options?.Size ?? PdfDefaults.ImageSize;
        // every page renders within this box: held to ImageLimits.MaxPixels before a page is rendered
        Regira.Media.Drawing.Utilities.ImageLimits.EnsureWithinLimit(size, nameof(options));
        var pageDimensions = new PageDimensions(Math.Min(size.Width, size.Height), Math.Max(size.Width, size.Height));

        // the lock is held per page, never across an await: the document stays open between pages
        IDocReader docReader;
        int pageCount;
        lock (PdfiumLock.Sync)
        {
            docReader = DocLib.Instance.GetDocReader(pdf.GetBytes(), pageDimensions);
            pageCount = docReader.GetPageCount();
        }
        try
        {
            var images = new List<IImageFile>(pageCount);
            for (var pageIndex = 0; pageIndex < pageCount; pageIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                byte[] imgBytes;
                int width, height;
                lock (PdfiumLock.Sync)
                {
                    using var pr = docReader.GetPageReader(pageIndex);
                    imgBytes = pr.GetImage();
                    width = pr.GetPageWidth();
                    height = pr.GetPageHeight();
                }

                images.Add((await imageService.Parse(imgBytes, new ImageSize(width, height), options?.Format, cancellationToken))!);
            }
            return images;
        }
        finally
        {
            lock (PdfiumLock.Sync)
            {
                docReader.Dispose();
            }
        }
    }
}

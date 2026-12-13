using Regira.IO.Abstractions;
using Regira.IO.Extensions;
using Regira.Office.MimeTypes;
using Regira.Office.PDF.Abstractions;
using Regira.Office.PDF.Models;
using Regira.Utilities;
using SelectPdf;

namespace Regira.Office.PDF.SelectPdf;

/// <summary>
/// HTML to PDF with Select.HtmlToPdf. Its <see cref="SelectPdfConfig"/> decides whether scripts run and local files
/// load; by default neither does.
/// </summary>
/// <param name="config">What the conversion runs and loads; <see cref="SelectPdfConfig"/>'s defaults treat the HTML as untrusted.</param>
public class PdfManager(SelectPdfConfig config) : IHtmlToPdfService
{
    // a PDF point is 1/72 inch
    private const int PdfPointsPerInch = 72;

    private readonly SelectPdfConfig _config = config ?? throw new ArgumentNullException(nameof(config));

    /// <summary>
    /// A manager on <see cref="SelectPdfConfig"/>'s defaults: no scripts, no local files, and 15 seconds for the page,
    /// a header or a footer to load.
    /// </summary>
    public PdfManager()
        : this(new SelectPdfConfig())
    {
    }

    public Task<IMemoryFile> Create(HtmlInput template, CancellationToken cancellationToken = default)
    {
        var doc = GetPdfDocument(template);
        var ms = new MemoryStream();
        doc.Save(ms);
        doc.Close();
        // rewind, otherwise consumers read from the end of the stream
        ms.Position = 0;
        var pdf = ms.ToMemoryFile(ContentTypes.PDF);
        return Task.FromResult(pdf);
    }

    protected PdfDocument GetPdfDocument(HtmlInput template)
    {
        var converter = CreateConverter(template);
        var doc = converter.ConvertHtmlString(template.HtmlContent ?? string.Empty);
        return doc;
    }

    internal HtmlToPdf CreateConverter(HtmlInput template)
    {
        var pageSize = (PdfPageSize)Enum.Parse(typeof(PdfPageSize), template.Format.ToString(), true);
        var pdfOrientation = (PdfPageOrientation)Enum.Parse(typeof(PdfPageOrientation), template.Orientation.ToString(), true);
        // HtmlInput measures its margins in units of its DPI; SelectPdf in PDF points
        var margins = template.Margins.ModifyDpi(template.DPI, PdfPointsPerInch);

        // what runs and loads comes from the config; plugins never run. The header and footer carry settings of
        // their own, so CreateSection repeats these for them
        var converter = new HtmlToPdf
        {
            Options =
            {
                PdfPageSize = pageSize,
                PdfPageOrientation = pdfOrientation,
                MarginTop = (int)Math.Round(margins.Top),
                MarginRight = (int)Math.Round(margins.Right),
                MarginBottom = (int)Math.Round(margins.Bottom),
                MarginLeft = (int)Math.Round(margins.Left),
                JavaScriptEnabled = _config.EnableJavaScript,
                PluginsEnabled = false,
                DenyLocalFileAccess = !_config.AllowLocalFileAccess,
                MaxPageLoadTime = MaxPageLoadSeconds
            }
        };

        // header
        if (template.HeaderHtmlContent != null)
        {
            var header = CreateSection(template.HeaderHtmlContent);
            converter.Header.Add(header);
            converter.Options.DisplayHeader = true;
            if (template.HeaderHeight.HasValue)
            {
                converter.Header.Height = MillimetersToPoints(template.HeaderHeight.Value);
            }
        }
        // footer
        if (template.FooterHtmlContent != null)
        {
            var footer = CreateSection(template.FooterHtmlContent);
            converter.Footer.Add(footer);
            converter.Options.DisplayFooter = true;
            if (template.FooterHeight.HasValue)
            {
                converter.Footer.Height = MillimetersToPoints(template.FooterHeight.Value);
            }
        }

        return converter;
    }

    internal PdfHtmlSection CreateSection(string html)
        => new(html, null)
        {
            JavaScriptEnabled = _config.EnableJavaScript,
            PluginsEnabled = false,
            DenyLocalFileAccess = !_config.AllowLocalFileAccess,
            MaxPageLoadTime = MaxPageLoadSeconds
        };

    // SelectPdf counts whole seconds
    private int MaxPageLoadSeconds => Math.Max(1, (int)Math.Ceiling(_config.MaxPageLoadTime.TotalSeconds));

    static int MillimetersToPoints(float mm)
    {
        return (int)Math.Round(DimensionsUtility.MmToPt(mm, PdfPointsPerInch));
    }
}

namespace Regira.Office.Word.Aspose;

/// <summary>
/// Configuration for <see cref="WordService"/>.
/// </summary>
/// <remarks>
/// Without a licence Aspose.Words runs in evaluation mode: it adds an evaluation watermark to every
/// document it loads or saves and truncates documents beyond a few hundred paragraphs.
/// When neither property is set, the <c>ASPOSE_WORDS_LICENSE</c> (Base64 content) and
/// <c>ASPOSE_WORDS_LICENSE_PATH</c> environment variables are used, in that order. When none of the four
/// is set either, constructing <see cref="WordService"/> throws, unless <see cref="AllowEvaluation"/> is on
/// or the process already holds a licence.
/// </remarks>
public class AsposeWordConfig
{
    /// <summary>
    /// Path to the Aspose licence file (<c>.lic</c>).
    /// </summary>
    public string? LicensePath { get; set; }

    /// <summary>
    /// The licence file's content, Base64-encoded — for hosts that keep it in a secret store rather
    /// than on disk. Takes precedence over <see cref="LicensePath"/>.
    /// </summary>
    public string? LicenseBase64 { get; set; }

    /// <summary>
    /// Accepts evaluation output when no licence is configured: watermarked documents, and long ones cut
    /// short. Off by default, so a licence setting that resolves to nothing fails at startup rather than in
    /// the documents a user receives.
    /// </summary>
    public bool AllowEvaluation { get; set; }

    /// <summary>
    /// Decides, per URL, whether a document may load an outside resource: an image, a stylesheet, a font, a file or
    /// another document. It holds for every document <see cref="WordService"/> handles, for its whole life: the HTML of
    /// an <c>html_</c> parameter, a template or input in any format (HTML, MHTML, RTF, DOC, DOCX, ODT), and what loading,
    /// inserting, saving and converting it would fetch. A picture linked to a refused source is removed, or keeps only
    /// its stored copy, and an <c>INCLUDEPICTURE</c>, <c>INCLUDETEXT</c>, <c>INCLUDE</c> or <c>LINK</c> field to a
    /// refused source is replaced by its last result. Not set (default), nothing is loaded and only <c>data:</c> URLs are
    /// read, so a document or HTML built from user input cannot make the converting host fetch an address or read a
    /// file. Allow by scheme and host, such as <c>uri =&gt; uri.Scheme == "https" &amp;&amp; uri.Host ==
    /// "cdn.example.com"</c>. Aspose.Words follows a redirect from an allowed address without asking again, so allow only
    /// addresses you control.
    /// </summary>
    public Func<Uri, bool>? AllowHtmlResource { get; set; }
}

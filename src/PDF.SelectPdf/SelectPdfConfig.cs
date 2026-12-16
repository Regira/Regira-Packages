namespace Regira.Office.PDF.SelectPdf;

/// <summary>
/// Configuration for <see cref="PdfManager"/>.
/// <para>
/// The defaults treat the HTML as untrusted: no scripts, no local files, and 15 seconds for the page, a header or a
/// footer to load. Turn a setting on only for HTML the application trusts, such as its own templates, and never for
/// HTML a caller sends: its scripts and <c>file:</c> URLs would run and load with the rights of the converting process.
/// Plugins never run.
/// </para>
/// </summary>
public class SelectPdfConfig
{
    /// <summary>
    /// Runs the scripts of the page, the header and the footer. <c>false</c> by default.
    /// <para>
    /// Only for HTML the application trusts, never for HTML a caller sends: a script can request any address the
    /// host reaches, and one that never ends holds the conversion, which <see cref="MaxPageLoadTime"/> does not stop.
    /// </para>
    /// </summary>
    public bool EnableJavaScript { get; set; }

    /// <summary>
    /// Loads <c>file:</c> URLs in the page, the header and the footer: images, stylesheets and frames from the host's
    /// disk. <c>false</c> by default.
    /// <para>
    /// Only for HTML the application trusts, never for HTML a caller sends: a <c>file:</c> URL reads from the disk of
    /// the host that converts it, and the PDF shows what it read.
    /// </para>
    /// </summary>
    public bool AllowLocalFileAccess { get; set; }

    /// <summary>
    /// How long the page, a header or a footer may take to load its resources; past it the conversion throws. 15
    /// seconds by default. SelectPdf counts whole seconds, so a fraction is rounded up, to at least one second. It
    /// does not stop a script that keeps running.
    /// </summary>
    public TimeSpan MaxPageLoadTime { get; set; } = TimeSpan.FromSeconds(15);
}

namespace Regira.Office.PDF.Utilities;

/// <summary>
/// The lock every Regira package takes around its calls into PDFium, the native library under <c>Regira.Office.PDF.PdfPig</c>'s
/// rendering (PDFtoImage) and <c>Regira.Office.PDF.DocNET</c> (Docnet.Core).
/// <para>
/// PDFium is not thread-safe, and a process loads one copy of it. Each of those libraries serialises its own calls
/// under a lock of its own, so the two used side by side would call PDFium at once, which ends the process with an
/// access violation. Code of the host's own that calls PDFtoImage, Docnet.Core or another PDFium wrapper takes this
/// lock too, for every call and for disposing what such a call returned.
/// </para>
/// </summary>
public static class PdfiumLock
{
    /// <summary>The object to <c>lock</c> on.</summary>
    public static object Sync { get; } = new();
}

using Aspose.Words;
using Aspose.Words.Drawing;
using Aspose.Words.Fields;
using Aspose.Words.Loading;

namespace Regira.Office.Word.Aspose.Internal;

/// <summary>
/// What a document <see cref="WordService"/> loads, builds or saves may read from outside the input itself: set on the
/// document for its whole life, so every load, HTML insert, layout and save asks it, whatever the format (HTML, MHTML,
/// RTF, DOC, DOCX, ODT) and whatever names the resource (an image, a linked picture, a stylesheet, a font, an
/// <c>INCLUDEPICTURE</c> or <c>INCLUDETEXT</c> field). A <c>data:</c> URL is read; any other address only when
/// <see cref="AsposeWordConfig.AllowHtmlResource"/> allows it.
/// </summary>
internal sealed class ResourceGuard(Func<Uri, bool>? allow) : IResourceLoadingCallback
{
    public ResourceLoadingAction ResourceLoading(ResourceLoadingArgs args)
        => Allows(args.OriginalUri) ? ResourceLoadingAction.Default : ResourceLoadingAction.Skip;

    public bool Allows(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return false;
        }
        if (address.TrimStart().StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri) && allow?.Invoke(uri) == true;
    }

    /// <summary>The options a document is loaded with: the guard decides what the load reads.</summary>
    public LoadOptions LoadOptions() => new() { ResourceLoadingCallback = this };

    /// <summary>Sets the guard on <paramref name="doc"/>, for every later insert, layout and save.</summary>
    public Document Attach(Document doc)
    {
        doc.ResourceLoadingCallback = this;
        return doc;
    }

    /// <summary>
    /// Removes what would make a reader of the output fetch or read an address the guard refuses: a picture that only
    /// links to it is removed, a picture that stores its image too loses the link, a field that includes or imports a
    /// picture, a text or a linked object from it (<c>INCLUDEPICTURE</c>, <c>IMPORT</c>, <c>INCLUDETEXT</c>,
    /// <c>INCLUDE</c>, <c>LINK</c>) is replaced by its last result, an OLE object linked to it is removed, and an
    /// attached template there is detached. Before every save, so the output carries no such link, and nothing loads it
    /// when the document is saved or laid out either. DDE fields and subdocument links are not looked at.
    /// </summary>
    public void RemoveRefusedLinks(Document doc)
    {
        Attach(doc);
        foreach (var field in doc.Range.Fields.ToList())
        {
            var source = field switch
            {
                FieldIncludePicture picture => picture.SourceFullName,
                FieldImport import => import.SourceFullName,
                FieldIncludeText text => text.SourceFullName,
                FieldInclude include => include.SourceFullName,
                FieldLink link => link.SourceFullName,
                _ => null
            };
            if (source != null && !Allows(source))
            {
                field.Unlink();
            }
        }
        // Word opens an attached template with the document
        if (!string.IsNullOrEmpty(doc.AttachedTemplate) && !Allows(doc.AttachedTemplate))
        {
            doc.AttachedTemplate = string.Empty;
        }
        foreach (var shape in doc.GetChildNodes(NodeType.Shape, true).OfType<Shape>().ToList())
        {
            if (shape.OleFormat is { IsLink: true } ole && !Allows(ole.SourceFullName))
            {
                shape.Remove();
                continue;
            }
            if (!shape.HasImage || !shape.ImageData.IsLink || Allows(shape.ImageData.SourceFullName))
            {
                continue;
            }
            if (shape.ImageData.IsLinkOnly)
            {
                shape.Remove();
            }
            else
            {
                shape.ImageData.SourceFullName = string.Empty;
            }
        }
    }
}

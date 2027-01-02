using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Reflection;
using Regira.Entities.Attachments.Abstractions;
using Regira.Entities.Attachments.Extensions;
using Regira.Entities.Attachments.Models;
using Regira.Entities.EFcore.Attachments;
using Regira.Entities.Mapping.Abstractions;
using Regira.Entities.Mapping.Models;
using Regira.Entities.Services;
using Regira.Entities.Services.Abstractions;
using Regira.Entities.Web.Controllers;
using Regira.Entities.Web.Models;
using Regira.Web.Extensions;
using Regira.Web.IO;

namespace Regira.Entities.Web.Attachments.Abstractions;

/// <summary>What a request to the shared attachment routes of <see cref="AttachmentControllerBase"/> does with a file.</summary>
public enum AttachmentAccess
{
    /// <summary><c>GET attachments/{id}</c>: download the file.</summary>
    Read,
    /// <summary>
    /// <c>PUT attachments/{id}</c>: replace the file's content and name. The row is changed in place, so every link that
    /// names the file sees the new content, and neither a link's nor an owner's validators run: a rule allows it only
    /// when the caller may write to every owner that links the file.
    /// </summary>
    Replace,
    /// <summary><c>POST attachments</c>: store a new file that no owner links.</summary>
    Create
}

/// <summary>
/// The shared attachment routes, <c>attachments</c> and <c>attachments/{id}</c>, over the attachment rows themselves: a
/// file by its attachment id, whichever owner links it. An attachment row has no owner, so neither the owner's global
/// filters nor the link checks of the owner-scoped routes (<see cref="EntityAttachmentControllerBase{TEntity}"/>, or
/// <c>MapEntityEndpoints()</c>) reach these routes. Every request goes through <see cref="CanAccess"/>, the one place
/// the subclass supplies its rule; a subclass that does not override it refuses every request, and startup validation
/// and the first refusal say so. Prefer the owner-scoped routes; see docs/attachments.md → The shared attachment routes.
/// </summary>
[ApiController]
[Route("attachments")]
[EntityConstraintConflict]
public abstract class AttachmentControllerBase(IEntityService<Attachment, int> service, IEntityMapper mapper) : ControllerBase
{
    // the controller types whose un-overridden check already logged its refusal
    private static readonly ConcurrentDictionary<Type, bool> WarnedUnchecked = new();
    private static readonly Type[] CanAccessParameters = [typeof(Attachment), typeof(AttachmentAccess)];

    /// <summary>Whether <paramref name="controller"/> overrides <see cref="CanAccess"/>, so supplies the app's rule.</summary>
    internal static bool SuppliesRule(Type controller)
        => controller.GetMethod(nameof(CanAccess), BindingFlags.Instance | BindingFlags.NonPublic, null, CanAccessParameters, null)
            ?.DeclaringType != typeof(AttachmentControllerBase);

    /// <summary>
    /// Whether the caller may <paramref name="access"/> <paramref name="attachment"/>. Every route calls it before it
    /// reads or writes the file: for <see cref="AttachmentAccess.Read"/> and <see cref="AttachmentAccess.Replace"/> with
    /// the stored row, without its content (nothing is read from storage before the rule allows it), for
    /// <see cref="AttachmentAccess.Create"/> with the new attachment before it is saved.
    /// <see langword="false"/> answers <c>404</c> on <c>GET</c> and <c>PUT</c>, as for an id that does not exist, and
    /// <c>403</c> on <c>POST</c>. <see cref="FindLinks"/> lists the owners that link the file, for a check through the
    /// owners' own services; an empty list means refuse. <see cref="AttachmentAccess.Replace"/> changes the file for every
    /// link that names it and runs no link or owner validator, so allow it only when the caller may write to every owner.
    /// The base refuses every request: a controller that does not override it logs one warning naming this method at its
    /// first refusal. An app that serves every file to every caller overrides it to answer <see langword="true"/>; an
    /// override that falls back to the base refuses quietly.
    /// </summary>
    protected virtual Task<bool> CanAccess(Attachment attachment, AttachmentAccess access)
    {
        if (!SuppliesRule(GetType()) && WarnedUnchecked.TryAdd(GetType(), true))
        {
            HttpContext.RequestServices.GetService<ILoggerFactory>()?.CreateLogger(GetType()).LogWarning(
                "{Controller} refuses every request to its shared attachment routes: it derives from AttachmentControllerBase " +
                "without overriding CanAccess(attachment, access). Override CanAccess with the app's rule, or serve files " +
                "through the owner-scoped attachment routes.", GetType().Name);
        }
        return Task.FromResult(false);
    }

    /// <summary>
    /// The links that name the attachment <paramref name="attachmentId"/>, across the link types
    /// <c>ConfigureTypedAttachmentService</c> lists: each gives the owner (<c>ObjectType</c>, <c>ObjectId</c>). Read past
    /// every global filter, so check an owner through its own entity service (its scope applies there) before allowing
    /// access. Empty for a new file (id <c>0</c>), a file no link names, and a link of a type not given to
    /// <c>ConfigureTypedAttachmentService</c>: an empty list means refuse, never "no owner to check". Without
    /// <c>ConfigureTypedAttachmentService</c>: <see cref="InvalidOperationException"/>; a custom
    /// <see cref="ITypedAttachmentService"/> without <c>ListByAttachment</c>: <see cref="NotSupportedException"/>. Both
    /// fail the request, so a misconfigured rule never serves a file.
    /// </summary>
    protected async Task<IList<IEntityAttachment<int, int, int, Attachment>>> FindLinks(int attachmentId)
    {
        var links = HttpContext.RequestServices.GetService<ITypedAttachmentService>()
            ?? throw new InvalidOperationException(
                $"{nameof(FindLinks)} reads the attachment links through {nameof(ITypedAttachmentService)}: register it with " +
                "ConfigureTypedAttachmentService(db => [db.ProductAttachments.ToDescriptor<Product>(), …]) after WithAttachments().");
        return await links.ListByAttachment(attachmentId, HttpContext.RequestAborted);
    }

    /// <summary>
    /// Downloads the file of the attachment <paramref name="id"/>, once <see cref="CanAccess"/> allows
    /// <see cref="AttachmentAccess.Read"/>; <c>404</c> for an id that does not exist or a refusal.
    /// </summary>
    [HttpGet("{id}")]
    public virtual async Task<IActionResult> GetFile([FromRoute] int id, bool inline = true)
    {
        var row = await FetchRow(id);
        if (row == null || !await CanAccess(row, AttachmentAccess.Read))
        {
            return NotFound();
        }

        // the content of the row the rule allowed, once it allows it
        var files = HttpContext.RequestServices.GetRequiredService<IAttachmentFileService<Attachment, int>>();
        row.Bytes = await files.GetBytes(row, HttpContext.RequestAborted);
        return this.File(row, inline);
    }
    /// <summary>
    /// Stores a file no owner links, once <see cref="CanAccess"/> allows <see cref="AttachmentAccess.Create"/>; <c>403</c>
    /// for a refusal.
    /// </summary>
    [HttpPost]
    public virtual async Task<ActionResult<SaveResult<AttachmentDto>>> Save(IFormFile file)
    {
        var item = file.ToNamedFile().ToAttachment();
        if (!await CanAccess(item, AttachmentAccess.Create))
        {
            item.Dispose();
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        await service.Save(item);
        var affected = await service.SaveChanges();
        var savedModel = mapper.Map<AttachmentDto>(item);
        return this.SaveResult(savedModel, affected, true);
    }
    /// <summary>
    /// Replaces the content and name of the attachment <paramref name="id"/>'s file, once <see cref="CanAccess"/> allows
    /// <see cref="AttachmentAccess.Replace"/>; <c>404</c> for an id that does not exist or a refusal. The new file is
    /// stored beside the old one, in the same folder, and typed by its new name.
    /// </summary>
    [HttpPut("{id}")]
    public virtual async Task<ActionResult<SaveResult<AttachmentDto>>> Save([FromRoute] int id, IFormFile file)
    {
        // the row written back, so as it is stored
        var item = await WriteReads.Read(() => FetchRow(id));
        if (item == null || !await CanAccess(item, AttachmentAccess.Replace))
        {
            return NotFound();
        }
        // the stored row, with the new content: it keeps its key's folder, and a new file is written beside the old one
        file.ToNamedFile().ToAttachment(item);
        await service.Save(item);
        var affected = await service.SaveChanges();
        if (UnwrittenItems.IsLost(item, affected))
        {
            return NotFound();
        }
        // read again for the answer, with the processors; gone by now: not found, as the row saved may hold what a processor hides
        var savedItem = await FetchRow(id);
        if (savedItem == null)
        {
            return NotFound();
        }
        var savedModel = mapper.Map<AttachmentDto>(savedItem);
        return this.SaveResult(savedModel, affected, false);
    }

    /// <summary>
    /// The stored row of the attachment <paramref name="id"/>, without its content; <see langword="null"/> when none. The
    /// row the rule is asked about is the row served or written. Read through the attachment service's filters; on a
    /// host whose filters do not apply the id (the default global filters left out), a row with another id fails the
    /// request with <see cref="InvalidOperationException"/> instead of standing in for it.
    /// </summary>
    protected Task<Attachment?> FetchRow(int id) => service.FetchRow(id, token: HttpContext.RequestAborted);
}

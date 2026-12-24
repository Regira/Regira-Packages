using Regira.Entities.Attachments.Abstractions;
using Regira.Entities.Attachments.Models;
using Regira.Entities.Mapping.Models;

namespace Regira.Entities.Mapping;

/// <summary>
/// The attachment maps for hand-written entity maps (<c>UseManualMapping()</c>), for the <c>int</c>-keyed types: an
/// owner's own map calls them for its <c>Attachments</c>. A DTO's <c>Uri</c> is set after mapping, not here.
/// </summary>
public static class AttachmentMappingExtensions
{
    public static AttachmentDto ToDto(this Attachment attachment) => new()
    {
        Id = attachment.Id,
        FileName = attachment.FileName,
        ContentType = attachment.ContentType,
        Length = attachment.Length,
        Created = attachment.Created,
        LastModified = attachment.LastModified
    };

    public static EntityAttachmentDto ToDto(this IEntityAttachment<int, int, int, Attachment> link) => new()
    {
        Id = link.Id,
        ObjectId = link.ObjectId,
        AttachmentId = link.AttachmentId,
        ObjectType = link.ObjectType,
        SortOrder = link.SortOrder,
        Attachment = link.Attachment?.ToDto()
    };

    /// <summary>Maps an attachment input to a new <typeparamref name="TEntityAttachment"/>, the owner's link type.</summary>
    public static TEntityAttachment ToEntity<TEntityAttachment>(this EntityAttachmentInputDto input)
        where TEntityAttachment : class, IEntityAttachment<int, int, int, Attachment>, new()
        => new()
        {
            Id = input.Id,
            ObjectId = input.ObjectId,
            AttachmentId = input.AttachmentId,
            NewFileName = input.NewFileName,
            NewBytes = input.NewBytes
        };
}

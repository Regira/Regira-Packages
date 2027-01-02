using Regira.Entities.Attachments.Abstractions;
using Regira.Entities.Attachments.Models;
using Regira.Entities.EFcore.Processing;
using Regira.Entities.Processing.Abstractions;
using Regira.Entities.Models;
using Regira.Entities.Services;

namespace Regira.Entities.EFcore.Attachments;

public class EntityAttachmentProcessor<TEntityAttachment>(IEntityProcessor<Attachment, EntityIncludes> attachmentProcessor) : EntityAttachmentProcessor<TEntityAttachment, int, int, int, Attachment>(attachmentProcessor)
    where TEntityAttachment : class, IEntityAttachment<int, int, int, Attachment>, new();
public class EntityAttachmentProcessor<TEntityAttachment, TKey, TObjectKey, TAttachmentKey, TAttachment>(IEntityProcessor<TAttachment, EntityIncludes> attachmentProcessor, IAttachmentFileService<TAttachment, TAttachmentKey>? fileService)
    : EntityProcessor<TEntityAttachment, EntityIncludes>, IWriteReadProcessor
    where TAttachment : class, IAttachment<TAttachmentKey>, new()
    where TEntityAttachment : class, IEntityAttachment<TKey, TObjectKey, TAttachmentKey, TAttachment>
{
    public EntityAttachmentProcessor(IEntityProcessor<TAttachment, EntityIncludes> attachmentProcessor) : this(attachmentProcessor, null)
    {
    }

    public override Task Process(IList<TEntityAttachment> items, EntityIncludes? includes, CancellationToken token = default)
    {
        var attachments = items.Select(x => x.Attachment!).ToArray();

        // the attachment of a link a write reads: only the key and the content, as the processor injected may be the app's
        if (fileService != null && WriteReads.IsActive<TEntityAttachment>())
        {
            return new AttachmentProcessor<TAttachment, TAttachmentKey>(fileService).Process(attachments, includes, token);
        }

        return attachmentProcessor.Process(attachments, includes, token);
    }
}
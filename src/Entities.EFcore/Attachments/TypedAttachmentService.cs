using Microsoft.EntityFrameworkCore;
using Regira.DAL.Paging;
using Regira.Entities.Attachments.Abstractions;
using Regira.Entities.Attachments.Extensions;
using Regira.Entities.Attachments.Models;
using Regira.Entities.EFcore.Extensions;
using Regira.Entities.Services;
using Regira.Entities.Services.Abstractions;

namespace Regira.Entities.EFcore.Attachments;

public interface ITypedAttachmentService : IEntityReadService<IEntityAttachment<int, int, int, Attachment>, int>
{
    /// <summary>
    /// The links of every listed link type that name the attachment <paramref name="attachmentId"/>: which owners hold
    /// the file (<see cref="IEntityAttachment.ObjectType"/>, <c>ObjectId</c>). Read from the link sets as they are, past
    /// the global filters of the entity services, so the caller decides what the owners mean for the current user.
    /// Not implemented: <see cref="NotSupportedException"/>.
    /// </summary>
    Task<IList<IEntityAttachment<int, int, int, Attachment>>> ListByAttachment(int attachmentId, CancellationToken token = default)
        => throw new NotSupportedException($"{GetType().Name} does not implement {nameof(ListByAttachment)}.");

    /// <summary>
    /// The link <paramref name="id"/> of the link type <paramref name="objectType"/> (<see cref="IEntityAttachment.ObjectType"/>,
    /// such as <c>nameof(Course)</c>); <see langword="null"/> when that link type holds no such link. Link ids are per link
    /// type: each link set numbers its own links, so an id alone can name a link of several types.
    /// </summary>
    async Task<IEntityAttachment<int, int, int, Attachment>?> Details(int id, string objectType, CancellationToken token = default)
        => EntityRowLookup.IsNone(id)
            ? null
            : EntityRowLookup.Requested<IEntityAttachment<int, int, int, Attachment>, int>(id,
                (await List(new { Id = id }, null, token)).Where(x => x.ObjectType == objectType));
}
public class TypedAttachmentService<TContext>(
    TContext dbContext,
    Func<TContext, IList<IAttachmentQuerySetDescriptor>>? querySetFactory = null)
    : ITypedAttachmentService
    where TContext : DbContext
{
    protected readonly TContext DbContext = dbContext;
    private readonly IList<IAttachmentQuerySetDescriptor>? _querySets = querySetFactory?.Invoke(dbContext);

    /// <summary>
    /// Example:
    /// <code>
    /// DbContext
    ///     .Set&lt;EntityAttachment1&gt;().Select(ToEntityAttachment&lt;Entity1&gt;())<br />
    ///     .Concat(DbContext.Set&lt;EntityAttachment2&gt;().Select(ToEntityAttachment&lt;Entity2&gt;()))
    ///     .Concat(...)
    /// </code>
    /// </summary>
    public virtual IQueryable<IEntityAttachment<int, int, int, Attachment>> Query => _querySets?.ConcatAll() ?? throw new NotImplementedException();

    /// <summary>
    /// The link <paramref name="id"/> when one link type holds it; <see langword="null"/> when none does. Link ids are per
    /// link type, so when several link types hold the id it names no one link: <see cref="InvalidOperationException"/>.
    /// <see cref="Details(int, string, CancellationToken)"/> takes the link type too.
    /// </summary>
    public async Task<IEntityAttachment<int, int, int, Attachment>?> Details(int id, CancellationToken token = default)
    {
        if (EntityRowLookup.IsNone(id))
        {
            return null;
        }
        var rows = await List(new { Id = id }, null, token);
        if (rows.Count > 1 && rows.All(x => x.Id == id))
        {
            throw new InvalidOperationException(
                $"Link id {id} is held by more than one link type ({string.Join(", ", rows.Select(x => x.ObjectType).Distinct())}): " +
                "link ids are per link type. Call Details(id, objectType), or list by Id and read each link's ObjectType.");
        }
        return EntityRowLookup.Requested<IEntityAttachment<int, int, int, Attachment>, int>(id, rows);
    }
    /// <inheritdoc cref="ITypedAttachmentService.Details(int, string, CancellationToken)"/>
    public async Task<IEntityAttachment<int, int, int, Attachment>?> Details(int id, string objectType, CancellationToken token = default)
        => EntityRowLookup.IsNone(id)
            ? null
            : EntityRowLookup.Requested<IEntityAttachment<int, int, int, Attachment>, int>(id,
                (await List(new { Id = id }, null, token)).Where(x => x.ObjectType == objectType));
    public async Task<IList<IEntityAttachment<int, int, int, Attachment>>> List(object? so = null, PagingInfo? pagingInfo = null, CancellationToken token = default)
    {
        var query = Filter(so?.ToSearchObject())
            .PageQuery(pagingInfo);
        var items = await query
            .AsNoTrackingWithIdentityResolution()
            .ToListAsync(token);

        return items;
    }
    public Task<long> Count(object? so, CancellationToken token = default)
        => Filter(so?.ToSearchObject()).LongCountAsync(token);

    // the link sets apply no global filter, so the search object's ids are applied here
    private IQueryable<IEntityAttachment<int, int, int, Attachment>> Filter(EntityAttachmentSearchObject? so)
    {
        var query = Query.Filter(so);
        if (so == null)
        {
            return query;
        }
        return query.FilterId<IEntityAttachment<int, int, int, Attachment>, int>(so.Id)
            .FilterIds<IEntityAttachment<int, int, int, Attachment>, int>(so.Ids)
            .FilterExclude<IEntityAttachment<int, int, int, Attachment>, int>(so.Exclude);
    }

    public async Task<IList<IEntityAttachment<int, int, int, Attachment>>> ListByAttachment(int attachmentId, CancellationToken token = default)
        => await Query.Where(x => x.AttachmentId == attachmentId).AsNoTrackingWithIdentityResolution().ToListAsync(token);
}
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Regira.Entities.EFcore.Extensions;
using Regira.Entities.Preppers.Abstractions;
using Regira.Entities.Extensions;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Services;
using Regira.Entities.Services.Abstractions;
using Regira.Entities.Validators;
using Regira.Entities.Validators.Abstractions;

namespace Regira.Entities.EFcore.Services;

public class EntityWriteService<TContext, TEntity>(
    TContext dbContext,
    IEntityReadService<TEntity, int> readService,
    IEnumerable<IEntityPrepper> preppers,
    IEnumerable<IEntityValidator> validators,
    ILoggerFactory? loggerFactory = null)
    : EntityWriteService<TContext, TEntity, int>(dbContext, readService, preppers, validators, loggerFactory)
    where TContext : DbContext
    where TEntity : class, IEntity<int>
{
    /// <summary>
    /// A write service without validators: nothing registered with <c>AddValidator</c> or <c>Validate</c> runs for it.
    /// A subclass passes <c>IEnumerable&lt;IEntityValidator&gt;</c> to the other constructor to run them.
    /// </summary>
    public EntityWriteService(TContext dbContext, IEntityReadService<TEntity, int> readService, IEnumerable<IEntityPrepper> preppers,
        ILoggerFactory? loggerFactory = null)
        : this(dbContext, readService, preppers, [], loggerFactory)
    {
    }
}


/// <summary>
/// Writes <typeparamref name="TEntity"/> through its <typeparamref name="TContext"/>: runs the preppers and the
/// validators, then tracks the change for <see cref="SaveChanges"/>.
/// </summary>
public class EntityWriteService<TContext, TEntity, TKey>(
    TContext dbContext,
    IEntityReadService<TEntity, TKey> readService,
    IEnumerable<IEntityPrepper> preppers,
    IEnumerable<IEntityValidator> validators,
    ILoggerFactory? loggerFactory = null)
    : IEntityWriteService<TEntity, TKey>
    where TContext : DbContext
    where TEntity : class, IEntity<TKey>
{
    /// <summary>
    /// A write service without validators: nothing registered with <c>AddValidator</c> or <c>Validate</c> runs for it.
    /// A subclass passes <c>IEnumerable&lt;IEntityValidator&gt;</c> to the other constructor to run them.
    /// </summary>
    public EntityWriteService(TContext dbContext, IEntityReadService<TEntity, TKey> readService, IEnumerable<IEntityPrepper> preppers,
        ILoggerFactory? loggerFactory = null)
        : this(dbContext, readService, preppers, [], loggerFactory)
    {
    }

    protected ILogger? Logger = loggerFactory?.CreateLogger<EntityWriteService<TContext, TEntity, TKey>>();

    protected TContext DbContext = dbContext;
    public virtual DbSet<TEntity> DbSet => DbContext.Set<TEntity>();

    public virtual async Task Add(TEntity item, CancellationToken token = default)
    {
        UnwrittenItems.Remove(item);
        var guarded = GuardNestedWrites(item);

        using (var marked = CanMarkAndFail(item) ? new ChangeTrackerLog(DbContext) : null)
        {
            await PrepareAndValidate(marked, item, null, EntityWriteOperation.Add, guarded, token);
        }

        Logger?.LogDebug("Adding new {EntityType}", typeof(TEntity).FullName);

        guarded?.BeforeTracking(DbContext);
        DbSet.Add(item);
        guarded?.AfterTracking(DbContext);
    }
    public virtual async Task<TEntity?> Modify(TEntity item, CancellationToken token = default)
    {
        // The write path resolves its row archived-inclusive, decoupled from the public read contract:
        // GET /{id} keeps 404-ing on archived rows while a restore (or any write on an archived row)
        // still finds its original. This stays a FILTERED lookup, never a raw DbSet fetch: it is the
        // regular query pipeline, and ArchivedFilter.Included widens nothing but the archived flag —
        // every IGlobalFilteredQueryBuilder (tenant/owner row security) still runs, and so does every EF
        // query filter the app configured itself (on net10.0 only the named archived filter is ignored;
        // on net8.0 no query filter is ignored at all). See QueryExtensions.FilterArchivable.
        // Without processors: [ServerOwned] restores from this row, so a value one changed for display would be stored.
        var original = await WriteReads.Read(() => readService.Details(item.Id, ArchivedFilter.Included, token));
        // the stored key: a string key the database matched without regard to case (ABC for abc) writes the stored row as it is keyed
        if (original != null)
        {
            item.Id = original.Id;
        }

        // Before the preppers, over the whole graph: a Related() sync attaches each child's graph, which reaches
        // this entity through a back-reference and every sibling through this entity — their fixup, which undoes
        // a foreign-key change, would otherwise run before TrackAsUpdateOf gets to check each of them.
        if (original != null)
        {
            DbContext.DropStaleReferencesInGraph(item, original);
        }
        // after that pass, which may drop a navigation the foreign key moved away from; on every path, found or not
        var guarded = GuardNestedWrites(item);

        // no stored row: nothing is prepared, so no child row stays tracked to fail the next SaveChanges
        if (original == null)
        {
            Logger?.LogDebug("{EntityType} #{Id} not found, nothing modified", typeof(TEntity).FullName, item.Id);
            guarded?.NotFound(DbContext);
            UnwrittenItems.Add(item);
            return null;
        }

        UnwrittenItems.Remove(item);
        Logger?.LogDebug("Modifying {EntityType} #{Id}", typeof(TEntity).FullName, item.Id);

        // The concurrency tokens the client sent, read before any prepper runs: a prepper may overwrite them
        // ([ServerOwned] restores from the stored row), and the check has to compare the client's value.
        var clientTokens = DbContext.CaptureClientTokens(item);
        // a required stamp the client left out refuses the update before a prepper marks anything
        ConcurrencyTokenExtensions.RequireSuppliedStamps(item, clientTokens);

        using (var marked = CanMarkAndFail(item) ? new ChangeTrackerLog(DbContext) : null)
        {
            await PrepareAndValidate(marked, item, original, EntityWriteOperation.Modify, guarded, token);
        }

        guarded?.BeforeTracking(DbContext);
        DbContext.TrackAsUpdateOf(item, original, clientTokens);
        guarded?.AfterTracking(DbContext);

        return original;
    }

    /// <summary>
    /// Keeps the write to <paramref name="item"/> and the navigations declared as written with it: a <c>Related()</c>
    /// collection, an attachment prepper's, a custom prepper that implements <see cref="Preppers.INestedWriteDeclaration"/>,
    /// or a navigation marked <see cref="Regira.Entities.Attributes.WriteNestedAttribute"/>. Runs before the preppers, on
    /// the input as it arrived. Through any other navigation, an untracked object without a key would insert a row of
    /// its own type: the write is refused with an <see cref="EntityInputException{T}"/> keyed to the navigation. An object
    /// with a key names an existing row: a reference keeps its key in the foreign key, an item of a collection is left
    /// out, and the row is not changed. While the preppers and validators run, a reference of <paramref name="item"/>
    /// (or of an object it owns) holds an untracked copy with only that key, so a rule reading <c>item.Category.Id</c>
    /// sees the row the client named, and a prepper that points the reference elsewhere is obeyed; the copy is dropped
    /// before the entity is tracked. Objects the context already tracks are left alone. The whole graph is checked
    /// first: a refused write leaves <paramref name="item"/> as it was, and an accepted one leaves it reduced to what
    /// is written. Override it, returning <c>null</c>, to let a write service of the application's own write a whole graph.
    /// </summary>
    /// <returns>What the write does with the reduced references once the preppers and validators have run.</returns>
    protected virtual GuardedGraph? GuardNestedWrites(TEntity item)
        => NestedGraphGuard.Guard(DbContext, item, preppers.FindMatchingServices(item));

    /// <summary>
    /// Runs <see cref="PrepareItem"/>, then <see cref="ValidateItem"/>, before the entity is tracked;
    /// a <see cref="Modify"/> that found no stored row runs neither. A <c>Related()</c> sync marks child rows
    /// on the way, so a throw from either stage (a prepper's exception or the validators' refusal) takes back every row
    /// <paramref name="marked"/> saw tracked or change state, and stops tracking <paramref name="item"/> itself should the
    /// caller have tracked it. No log (<c>null</c>): neither a prepper nor a validator runs for the item.
    /// </summary>
    private async Task PrepareAndValidate(ChangeTrackerLog? marked, TEntity item, TEntity? original, EntityWriteOperation operation, GuardedGraph? guarded, CancellationToken token)
    {
        try
        {
            await PrepareItem(item, original, token);
            // the key each reduced reference writes is settled before the validators judge it
            guarded?.AfterPreppers();
            await ValidateItem(item, original, operation, token);
        }
        catch when (marked != null)
        {
            marked.Undo(item);
            throw;
        }
    }
    /// <summary>
    /// Whether a validator runs for <paramref name="item"/>, so that the write can be refused.
    /// </summary>
    private bool CanBeRefused(TEntity item) => validators.AnyApplyTo(item.GetType());
    /// <summary>
    /// Whether a prepper or a validator runs for <paramref name="item"/>: a prepper can mark rows and then throw, a validator
    /// can refuse what the preppers marked. Only then do <see cref="Add"/> and <see cref="Modify"/> record what the write
    /// marks, for the throw to take back. A prepper matches as in <see cref="PrepareItem"/>.
    /// </summary>
    private bool CanMarkAndFail(TEntity item) => (_anyPrepper ??= preppers.Any(prepper => prepper.IsMatch(typeof(TEntity)))) || CanBeRefused(item);
    // whether a prepper matches TEntity: fixed for this service instance, so it is worked out once
    private bool? _anyPrepper;
    public virtual Task Save(TEntity item, CancellationToken token = default)
        => item.IsNew() ? Add(item, token) : Modify(item, token);
    public virtual async Task Remove(TEntity item, CancellationToken token = default)
    {
        // a delete rule judges the row as stored: the caller may pass no more than its key, as Remove(new Order { Id = id }) does
        var stored = CanBeRefused(item) ? await WriteReads.Read(() => readService.Details(item.Id, ArchivedFilter.Included, token)) : null;
        await ValidateItem(stored ?? item, null, EntityWriteOperation.Remove, token);
        await RemoveItem(item, token);
    }
    /// <summary>
    /// Marks <paramref name="item"/> for removal, once <see cref="Remove"/> validated it. Override this rather than
    /// <see cref="Remove"/> to mark more rows alongside it, so nothing is marked for a delete the validators reject.
    /// </summary>
    protected virtual Task RemoveItem(TEntity item, CancellationToken token = default)
    {
        // an IArchivable becomes a soft delete at the save, which leaves its dependents as they are: EF must not cascade to them now
        RemoveGuarded(() => DbContext.RemoveWithoutCascade(item, () => DbSet.Remove(item)), item.Id);
        Logger?.LogDebug("Removing {EntityType} #{Id}", typeof(TEntity).FullName, item.Id);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Marks a row Deleted, reporting a required relationship the change tracker cannot sever as the same
    /// constraint conflict the database would have raised.<br />
    /// Marking is already enough to trip it: EF cascades the state change to tracked dependents there and
    /// then, so the failure surfaces here rather than at <see cref="SaveChanges"/> — see that method for the
    /// counterpart on the flush path. <see cref="Remove"/> marks an <see cref="IArchivable"/> without that cascade:
    /// a soft delete severs nothing. Every removal has to go through this, including principals deleted
    /// alongside the entity itself, or one unguarded <c>Remove</c> puts the raw exception back.
    /// </summary>
    protected void RemoveGuarded(Action remove, object? id = null)
    {
        try
        {
            remove();
        }
        catch (InvalidOperationException ex) when (ex.IsSeveredRequiredRelationship())
        {
            Logger?.LogWarning(ex, "A required relationship blocked the removal of {EntityType} #{Id}", typeof(TEntity).FullName, id);
            throw new EntityConstraintException(EntityConstraintException.ClientMessage, ex);
        }
    }

    /// <summary>
    /// Runs the preppers that match <typeparamref name="TEntity"/>, in the order they are registered. When it throws,
    /// <see cref="Add"/> and <see cref="Modify"/> take back what it marked, provided a prepper or a validator runs for the
    /// item: an override on a service with neither keeps no undo log.
    /// </summary>
    public virtual async Task PrepareItem(TEntity item, TEntity? original, CancellationToken token = default)
    {
        var matchingPreppers = preppers.FindMatchingServices(item);
        foreach (var prepper in matchingPreppers)
        {
            Logger?.LogDebug("Preparing {EntityType} #{Id} using {Prepper}", typeof(TEntity).FullName, item.Id, prepper.GetType().FullName);
            await prepper.Prepare(item, original, token);
        }
    }

    /// <summary>
    /// Runs the validators in scope of <paramref name="item"/> and throws an <see cref="EntityInputException{T}"/> of
    /// <typeparamref name="TEntity"/> holding every error they added. <see cref="Add"/> and <see cref="Modify"/> call it
    /// after the preppers — <see cref="Modify"/> only when the stored row was found — and <see cref="Remove"/> before
    /// anything is marked, with the stored row. Not an override point: validators are the one way to refuse a write, and
    /// whether one runs for the item is part of what decides whether <see cref="Add"/> and <see cref="Modify"/> record what a
    /// refusal takes back.<br />
    /// A validator's queries on this write's context track nothing, <c>Find</c> / <c>FindAsync</c> included: a tracked copy
    /// of the row being written would keep the write from tracking its own. Only an explicit <c>AsTracking()</c> opts back in.
    /// </summary>
    public async Task ValidateItem(TEntity item, TEntity? original, EntityWriteOperation operation, CancellationToken token = default)
    {
        var tracker = DbContext.ChangeTracker;
        var tracking = tracker.QueryTrackingBehavior;
        tracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
        try
        {
            await validators.ValidateItem(item, original, operation, token);
        }
        finally
        {
            tracker.QueryTrackingBehavior = tracking;
        }
    }

    /// <summary>
    /// Saves changes to DB, and detaches all entries in ChangeTracker to prevent issues with stale entries in future operations.<br />
    /// A write built on a stale read — a concurrency token the row no longer holds, or a row another writer
    /// removed — surfaces as <see cref="EntityConcurrencyException"/>; a database integrity-constraint violation
    /// as <see cref="EntityConstraintException"/>. Transient faults (deadlocks, timeouts) are not wrapped.<br />
    /// The clear happens on <b>success only</b> — deliberately asymmetric: on failure (including
    /// <see cref="EntityConstraintException"/> and <see cref="EntityConcurrencyException"/>) the tracker keeps its
    /// entries, matching stock EF Core semantics, so a direct caller (seeding, jobs) can fix or remove the
    /// offending entity and retry — or discard the scope. Only a successful save deviates from stock EF Core by clearing.
    /// </summary>
    /// <param name="token"></param>
    /// <returns></returns>
    public virtual async Task<int> SaveChanges(CancellationToken token = default)
    {
#if DEBUG
        Logger?.LogDebug(DbContext.ChangeTracker.DebugView.ShortView);
#endif
        try
        {
            var count = await DbContext.SaveChangesAsync(token);
            DbContext.ChangeTracker.Clear();
            return count;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // EF raises it for any UPDATE/DELETE that matched no row: the row no longer holds the concurrency token
            // the client sent, or another writer removed it. Either way the change was built on a stale read, and
            // the caller's answer is to reload rather than to fix its input — not a constraint violation.
            Logger?.LogWarning(ex, "A concurrent write rejected the change for {EntityType} (conflicting: {ConflictingEntries})",
                typeof(TEntity).FullName, string.Join(", ", ex.Entries.Select(e => e.Metadata.ClrType.Name).Distinct()));
            throw new EntityConcurrencyException(EntityConcurrencyException.ClientMessage, ex);
        }
        catch (DbUpdateException ex) when (ex.IsConstraintViolation())
        {
            Logger?.LogWarning(ex, "Database constraint rejected the change for {EntityType}", typeof(TEntity).FullName);
            // the provider's constraint text stays in the log + InnerException — Message must be safe to
            // render anywhere (dev exception pages, generic exception handlers) without leaking index
            // names or other users' values
            throw new EntityConstraintException(EntityConstraintException.ClientMessage, ex);
        }
        catch (InvalidOperationException ex) when (ex.IsSeveredRequiredRelationship())
        {
            // The change tracker rejected the same integrity rule the database would have, one step earlier:
            // tracked dependents make EF fix up the severed required FK client-side, so the provider is never
            // reached and no DbUpdateException is raised. Same cause, same answer to the caller.
            Logger?.LogWarning(ex, "A required relationship blocked the change for {EntityType}", typeof(TEntity).FullName);
            throw new EntityConstraintException(EntityConstraintException.ClientMessage, ex);
        }
    }
}

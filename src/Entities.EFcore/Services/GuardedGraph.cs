using Microsoft.EntityFrameworkCore;
using Regira.Entities.EFcore.Extensions;

namespace Regira.Entities.EFcore.Services;

/// <summary>
/// What <c>EntityWriteService.GuardNestedWrites</c> leaves to do for one write: drop the key-only copies that stood in
/// for references while the preppers and validators ran, and set the shadow foreign keys once the entity is tracked.
/// Each <c>Add</c> and <c>Modify</c> holds its own.
/// </summary>
public sealed class GuardedGraph
{
    private readonly IReadOnlyList<NestedGraphGuard.KeyOnlyReference> _keyOnly;
    private readonly List<NestedGraphGuard.PendingShadowKey> _shadowKeys;

    internal GuardedGraph(IReadOnlyList<NestedGraphGuard.KeyOnlyReference> keyOnly, IEnumerable<NestedGraphGuard.PendingShadowKey> shadowKeys)
    {
        _keyOnly = keyOnly;
        _shadowKeys = [.. shadowKeys];
    }

    /// <summary>After the preppers, before the validators: settles the key each reduced reference writes.</summary>
    internal void AfterPreppers()
        => NestedGraphGuard.SettleKeyOnlyReferences(_keyOnly);

    /// <summary>After the validators, before the entity is tracked.</summary>
    internal void BeforeTracking(DbContext dbContext)
        => NestedGraphGuard.DropKeyOnlyCopies(dbContext, _keyOnly, _shadowKeys);

    /// <summary>
    /// When no stored row is found: drops the copies whose key the item's foreign key holds, so that a caller adding the
    /// item to the context inserts no copy as a row. A copy that stands for a shadow foreign key stays: nothing else on
    /// the item holds that key, and a later <c>Add</c> reads it from there.
    /// </summary>
    internal void NotFound(DbContext dbContext)
        => NestedGraphGuard.DropKeyOnlyCopies(dbContext, [.. _keyOnly.Where(x => x.ClientValues != null)], _shadowKeys);

    /// <summary>Once the entity is tracked: sets each shadow foreign key on its entry.</summary>
    internal void AfterTracking(DbContext dbContext)
        => NestedGraphGuard.SetShadowKeys(dbContext, _shadowKeys);
}

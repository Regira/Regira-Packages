using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using Regira.Entities.EFcore.Extensions;
using Regira.Entities.Reactors;
using Regira.Entities.Reactors.Abstractions;
using System.Collections.Concurrent;
using System.Reflection;

namespace Regira.Entities.EFcore.Reactors;

/// <summary>
/// A row a save is about to write, captured in <c>SavingChanges</c> — after the primers, before the database is touched.
/// The stored values and the columns an update writes are taken here: both are gone once the change is accepted. The
/// written values are read after the save, when store-generated keys and values are known.
/// </summary>
internal sealed class CapturedChange(EntityEntry entry, EntityChangeKind kind, PropertyValues? stored, IReadOnlySet<IProperty> written,
    IReadOnlySet<IComplexProperty> writtenComplex, IReadOnlyDictionary<IComplexProperty, object?>? storedCollections)
{
    private static readonly IReadOnlySet<IProperty> NoneWritten = new HashSet<IProperty>();
    private static readonly IReadOnlySet<IComplexProperty> NoComplexWritten = new HashSet<IComplexProperty>();

    /// <summary>
    /// Captures the pending <paramref name="entries"/>. An update or delete is reported against the stored row, read
    /// now — in one query per entity type: whatever an entry holds as its originals is what its writer attached.
    /// </summary>
    public static async Task<List<CapturedChange>> CaptureAll(DbContext dbContext, IReadOnlyCollection<EntityEntry> entries, bool async, CancellationToken token)
    {
        var stored = entries.Where(e => e.State != EntityState.Added).ToArray();
        var read = await StoredRowReader.Read(dbContext, stored, async, token);
#if NET10_0_OR_GREATER
        var collections = await StoredCollectionReader.Read(dbContext, stored, async, token);
#else
        IReadOnlyDictionary<EntityEntry, IReadOnlyDictionary<IComplexProperty, object?>> collections = new Dictionary<EntityEntry, IReadOnlyDictionary<IComplexProperty, object?>>();
#endif
        return entries.Select(entry => Capture(entry, read.GetValueOrDefault(entry), collections.GetValueOrDefault(entry))).ToList();
    }

    private static CapturedChange Capture(EntityEntry entry, PropertyValues? stored, IReadOnlyDictionary<IComplexProperty, object?>? storedCollections)
    {
        var kind = entry.State switch
        {
            EntityState.Added => EntityChangeKind.Added,
            EntityState.Deleted => EntityChangeKind.Deleted,
            _ => EntityChangeKind.Modified
        };
        if (kind == EntityChangeKind.Added)
        {
            return new CapturedChange(entry, kind, null, NoneWritten, NoComplexWritten, null);
        }
        // a copy: the entry's own originals are accepted (overwritten) by the save. A row that is no longer stored
        // leaves nothing better than what the entry holds — the save will fail on it anyway.
        if (kind != EntityChangeKind.Modified)
        {
            return new CapturedChange(entry, kind, stored ?? entry.OriginalValues.Clone(), NoneWritten, NoComplexWritten, storedCollections);
        }
        var written = new HashSet<IProperty>();
        var writtenComplex = new HashSet<IComplexProperty>();
        AddWritten(entry, written, writtenComplex);
        return new CapturedChange(entry, kind, stored ?? entry.OriginalValues.Clone(), written, writtenComplex, storedCollections);
    }

    // the columns the update writes: flagged now, after the primers, which is what the save sends. A complex property
    // counts as written when EF flags it, which is how it reports one set from or to null, or a changed collection.
    private static void AddWritten(EntityEntry entry, HashSet<IProperty> written, HashSet<IComplexProperty> writtenComplex)
    {
        written.UnionWith(entry.Properties.Where(p => p.IsModified).Select(p => p.Metadata));
        AddWritten(entry.ComplexProperties, written, writtenComplex);
#if NET10_0_OR_GREATER
        writtenComplex.UnionWith(entry.ComplexCollections.Where(c => c.IsModified).Select(c => c.Metadata));
#endif
    }

    private static void AddWritten(IEnumerable<ComplexPropertyEntry> complexProperties, HashSet<IProperty> written, HashSet<IComplexProperty> writtenComplex)
    {
        foreach (var complexProperty in complexProperties)
        {
            if (complexProperty.IsModified)
            {
                writtenComplex.Add(complexProperty.Metadata);
            }
            written.UnionWith(complexProperty.Properties.Where(p => p.IsModified).Select(p => p.Metadata));
#if NET10_0_OR_GREATER
            writtenComplex.UnionWith(complexProperty.ComplexCollections.Where(c => c.IsModified).Select(c => c.Metadata));
#endif
            AddWritten(complexProperty.ComplexProperties, written, writtenComplex);
        }
    }

    /// <summary>Builds the change a reactor receives. Call it after the save, before the entry is used again.</summary>
    public IEntityChange ToChange()
    {
        var entityType = entry.Metadata.ClrType;
        if (kind == EntityChangeKind.Deleted)
        {
            // the row as it was stored: a stub delete carries nothing but its key
            return EntityChangeFactory.Create(entityType, kind, ToObject(stored!, storedCollections), ToObject(stored!, storedCollections), []);
        }

        var current = entry.CurrentValues;
        if (kind == EntityChangeKind.Added)
        {
            return EntityChangeFactory.Create(entityType, kind, ToObject(current, null), null, []);
        }

        // The committed row is the stored one with what the update wrote: a column it left alone kept its stored value,
        // whatever the entry holds — a soft-deleted stub's empty values were never written.
        var committed = stored!.Clone();
        var changed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in current.Properties)
        {
            if (written.Contains(property) || property.IsStoreGeneratedOnUpdate())
            {
                committed[property] = current[property];
            }
            if (!property.GetValueComparer().Equals(stored[property], committed[property]))
            {
                changed.Add(PathOf(property));
            }
        }
        var original = ToObject(stored, storedCollections);
        var entity = ToObject(committed, storedCollections);
        if (writtenComplex.Count > 0)
        {
            ApplyWrittenComplex(entity, original, ToObject(current, null), changed);
        }
        return EntityChangeFactory.Create(entityType, kind, entity, original, changed);
    }

    private object ToObject(PropertyValues values, IReadOnlyDictionary<IComplexProperty, object?>? collections)
        => ComplexSnapshot.ToObject(entry.Metadata, values, collections);

    /// <summary>
    /// What the member-by-member copy cannot carry: a written complex collection, and a written optional complex
    /// property set from or to <c>null</c>. Both are taken whole from the current values, and reported as changed when
    /// they differ from the stored row.
    /// </summary>
    private void ApplyWrittenComplex(object entity, object original, object current, HashSet<string> changed)
    {
        foreach (var complexProperty in writtenComplex)
        {
            if (!complexProperty.IsCollection && !complexProperty.IsNullable)
            {
                continue;
            }
            if (ComplexSnapshot.Container(entity, complexProperty.DeclaringType) is not { } target
                || ComplexSnapshot.Container(current, complexProperty.DeclaringType) is not { } source)
            {
                continue;
            }

            var committed = ComplexSnapshot.Get(complexProperty, target);
            var value = ComplexSnapshot.Get(complexProperty, source);
            if (complexProperty.IsCollection || (committed == null) != (value == null))
            {
                ComplexSnapshot.Set(complexProperty, target, value);
                committed = value;
            }

            var stored = ComplexSnapshot.Container(original, complexProperty.DeclaringType) is { } storedContainer
                ? ComplexSnapshot.Get(complexProperty, storedContainer)
                : null;
            if (!ComplexSnapshot.AreEqual(complexProperty, stored, committed))
            {
                changed.Add(PathOf(complexProperty));
            }
        }
    }

    // a complex type's member as the dotted path a selector (x => x.Address.City) spells
    private static string PathOf(IPropertyBase property)
        => property.DeclaringType is IComplexType complexType
            ? $"{PathOf(complexType.ComplexProperty)}.{property.Name}"
            : property.Name;
}

/// <summary>Creates an <see cref="EntityChange{TEntity}"/> closed over the entity's runtime type.</summary>
internal static class EntityChangeFactory
{
    private delegate IEntityChange Factory(EntityChangeKind kind, object entity, object? original, IReadOnlyCollection<string> changedProperties);

    private static readonly ConcurrentDictionary<Type, Factory> Factories = new();
    private static readonly MethodInfo CreateTypedMethod = typeof(EntityChangeFactory).GetMethod(nameof(CreateTyped), BindingFlags.NonPublic | BindingFlags.Static)!;

    public static IEntityChange Create(Type entityType, EntityChangeKind kind, object entity, object? original, IReadOnlyCollection<string> changedProperties)
        => Factories.GetOrAdd(entityType, type => CreateTypedMethod.MakeGenericMethod(type).CreateDelegate<Factory>())
            (kind, entity, original, changedProperties);

    private static IEntityChange CreateTyped<TEntity>(EntityChangeKind kind, object entity, object? original, IReadOnlyCollection<string> changedProperties)
        where TEntity : class
        => new EntityChange<TEntity>(kind, (TEntity)entity, (TEntity?)original, changedProperties);
}

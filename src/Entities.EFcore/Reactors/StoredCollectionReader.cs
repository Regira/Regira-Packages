#if NET10_0_OR_GREATER
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Regira.Entities.EFcore.Reactors;

/// <summary>
/// Reads the stored complex collections of the entries a save updates or deletes. EF's <c>GetDatabaseValues</c> leaves a
/// complex collection out, so <see cref="StoredRowReader"/>'s values carry none; this reads them in one keyed query per
/// entity type, past query filters and tracking nothing: those on the entity, and those inside its complex properties of
/// a class type (a JSON document's nested list, say). An owned or shared-type entity, a collection without a CLR
/// property and one inside a complex value type are not read: their stored rows report the collection as the entry's
/// originals hold it.
/// The keys reach the query as captured values, which EF turns into parameters, so a save compiles no new query: one
/// shape per entity type for a single key, and one per padded batch size for a composite key.
/// </summary>
internal static class StoredCollectionReader
{
    // a single key goes into one IN list; a composite key into an OR of equalities, kept short and padded to a power of
    // two (1, 2, 4, … 32) so a few query shapes serve every batch
    private const int SingleKeyBatchSize = 500;
    private const int CompositeKeyBatchSize = 32;

    private delegate Task<List<object?[]>> Runner(DbContext dbContext, EntityEntry[] entries, IProperty[] keyProperties,
        IComplexProperty[] collections, bool async, CancellationToken token);

    private static readonly MethodInfo PropertyMethod = typeof(EF).GetMethod(nameof(EF.Property))!;
    private static readonly MethodInfo RunMethod = typeof(StoredCollectionReader).GetMethod(nameof(Run), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>The stored value of each complex collection, per entry whose row was found.</summary>
    public static async Task<IReadOnlyDictionary<EntityEntry, IReadOnlyDictionary<IComplexProperty, object?>>> Read(DbContext dbContext,
        IReadOnlyCollection<EntityEntry> entries, bool async, CancellationToken token)
    {
        var stored = new Dictionary<EntityEntry, IReadOnlyDictionary<IComplexProperty, object?>>(ReferenceEqualityComparer.Instance);
        foreach (var group in entries.GroupBy(e => e.Metadata))
        {
            var entityType = group.Key;
            var collections = CollectionsOf(entityType);
            if (collections.Length == 0 || entityType.IsOwned() || entityType.HasSharedClrType || entityType.FindPrimaryKey() is not { } key)
            {
                continue;
            }

            var keyProperties = key.Properties.ToArray();
            var run = RunMethod.MakeGenericMethod(entityType.ClrType).CreateDelegate<Runner>();
            var rows = await run(dbContext, group.ToArray(), keyProperties, collections, async, token);

            var byKey = new Dictionary<object?[], EntityEntry>(KeyComparer.Instance);
            foreach (var entry in group)
            {
                byKey.TryAdd(keyProperties.Select(p => entry.CurrentValues[p]).ToArray(), entry);
            }
            foreach (var row in rows)
            {
                if (byKey.TryGetValue(row[..keyProperties.Length], out var entry))
                {
                    stored[entry] = collections.Select((c, i) => (c, row[keyProperties.Length + i]))
                        .ToDictionary(x => x.c, x => x.Item2);
                }
            }
        }
        return stored;
    }

    /// <summary>
    /// The complex collections of an entity type that a snapshot can carry: those with a CLR property, on the entity or
    /// inside its complex properties of a class type.
    /// </summary>
    private static IComplexProperty[] CollectionsOf(IEntityType entityType) => CollectionsIn(entityType).ToArray();

    private static IEnumerable<IComplexProperty> CollectionsIn(ITypeBase type)
    {
        foreach (var complexProperty in type.GetComplexProperties().Where(c => c.PropertyInfo != null))
        {
            if (complexProperty.IsCollection)
            {
                yield return complexProperty;
            }
            else if (!complexProperty.ClrType.IsValueType)
            {
                foreach (var nested in CollectionsIn(complexProperty.ComplexType))
                {
                    yield return nested;
                }
            }
        }
    }

    // e.Labels, or e.Customs.Notes for a collection inside a complex property
    private static Expression PathOf(ParameterExpression entity, IComplexProperty complexProperty)
        => Expression.Property(complexProperty.DeclaringType is IComplexType complexType ? PathOf(entity, complexType.ComplexProperty) : entity,
            complexProperty.PropertyInfo!);

    private static async Task<List<object?[]>> Run<TEntity>(DbContext dbContext, EntityEntry[] entries, IProperty[] keyProperties,
        IComplexProperty[] collections, bool async, CancellationToken token)
        where TEntity : class
    {
        var rows = new List<object?[]>();
        var entity = Expression.Parameter(typeof(TEntity), "e");
        var projection = Expression.Lambda<Func<TEntity, object?[]>>(Expression.NewArrayInit(typeof(object),
            keyProperties.Select(p => (Expression)Expression.Convert(KeyOf(entity, p), typeof(object)))
                .Concat(collections.Select(c => (Expression)Expression.Convert(PathOf(entity, c), typeof(object))))), entity);

        var batchSize = keyProperties.Length == 1 ? SingleKeyBatchSize : CompositeKeyBatchSize;
        foreach (var batch in entries.Chunk(batchSize))
        {
            var query = dbContext.Set<TEntity>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(Predicate<TEntity>(entity, keyProperties, batch))
                .Select(projection);
            rows.AddRange(async ? await query.ToListAsync(token) : query.ToList());
        }
        return rows;
    }

    // e => keys.Contains(EF.Property<TKey>(e, "Id")), or for a composite key (e.A == a1 && e.B == b1) || ...
    // Each value is read from a StrongBox, as a lambda reads a captured variable: EF parameterizes it, where a constant
    // would be part of the query's cache key and compile a new query for every set of keys.
    private static Expression<Func<TEntity, bool>> Predicate<TEntity>(ParameterExpression entity, IProperty[] keyProperties, EntityEntry[] entries)
    {
        if (keyProperties.Length == 1)
        {
            var key = keyProperties[0];
            var keys = Array.CreateInstance(key.ClrType, entries.Length);
            for (var i = 0; i < entries.Length; i++)
            {
                keys.SetValue(entries[i].CurrentValues[key], i);
            }
            var contains = Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [key.ClrType], Captured(keys, keys.GetType()), KeyOf(entity, key));
            return Expression.Lambda<Func<TEntity, bool>>(contains, entity);
        }

        // repeat the last entry up to the padded size: a repeated condition matches the same row once
        var padded = entries.Concat(Enumerable.Repeat(entries[^1], (int)BitOperations.RoundUpToPowerOf2((uint)entries.Length) - entries.Length));
        var any = padded
            .Select(entry => keyProperties
                .Select(p => (Expression)Expression.Equal(KeyOf(entity, p), Captured(entry.CurrentValues[p], p.ClrType)))
                .Aggregate(Expression.AndAlso))
            .Aggregate(Expression.OrElse);
        return Expression.Lambda<Func<TEntity, bool>>(any, entity);
    }

    private static Expression Captured(object? value, Type type)
    {
        var boxType = typeof(StrongBox<>).MakeGenericType(type);
        var box = Activator.CreateInstance(boxType, value)!;
        return Expression.Field(Expression.Constant(box, boxType), nameof(StrongBox<object>.Value));
    }

    private static Expression KeyOf(ParameterExpression entity, IProperty key)
        => Expression.Call(PropertyMethod.MakeGenericMethod(key.ClrType), entity, Expression.Constant(key.Name));

    private sealed class KeyComparer : IEqualityComparer<object?[]>
    {
        public static readonly KeyComparer Instance = new();

        public bool Equals(object?[]? x, object?[]? y) => x != null && y != null && x.SequenceEqual(y);

        public int GetHashCode(object?[] key)
        {
            var hash = new HashCode();
            foreach (var value in key)
            {
                hash.Add(value);
            }
            return hash.ToHashCode();
        }
    }
}
#endif

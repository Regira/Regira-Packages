using Regira.DAL.Paging;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Services.Abstractions;

namespace Regira.Entities.Services;

/// <summary>
/// One row by its key, with the rule that the row answered is the row asked for. The id of a search object is applied by
/// a global filter that <c>UseDefaults()</c> registers (<c>AddDefaultGlobalQueryFilters()</c>), not by the query itself:
/// on a host that leaves it out, or whose query builder for the entity ignores <c>Id</c>, a lookup by id would answer
/// another row whenever more than the requested row is in scope. Such an answer fails the request with
/// <see cref="InvalidOperationException"/>; it is never returned and never read as "not found".
/// </summary>
public static class EntityRowLookup
{
    /// <summary>
    /// The row <paramref name="id"/>, without related data, through the service's filters, so an app's row scope still
    /// applies. <see langword="null"/> for the default key or a row out of scope or missing. <paramref name="archived"/>
    /// <see langword="null"/> applies the configured default archived filter.
    /// </summary>
    public static async Task<TEntity?> FetchRow<TEntity, TKey>(this IEntityReadService<TEntity, TKey> service, TKey id,
        ArchivedFilter? archived = null, CancellationToken token = default)
        where TEntity : class, IEntity<TKey>
    {
        // the default key is none: an id filter skips it, and every row in scope would stand in for it
        if (IsNone(id))
        {
            return null;
        }
        // two rows: one more than a working id filter can answer, so a missing filter shows whichever row comes first
        var rows = await service.List(new { Id = id, Archived = archived }, new PagingInfo { PageSize = 2 }, token);
        return Requested<TEntity, TKey>(id, rows);
    }

    /// <summary>
    /// The row <paramref name="id"/> with the related data <paramref name="includes"/> names, plus what the entity's
    /// <c>Includes()</c> loads without a flag. As <c>FetchRow</c> without includes otherwise: through the service's
    /// <c>List</c>, so its filters and processors run, and an override of <c>Details</c> does not.
    /// </summary>
    public static async Task<TEntity?> FetchRow<TEntity, TKey, TSearchObject, TSortBy, TIncludes>(
        this IEntityReadService<TEntity, TKey, TSearchObject, TSortBy, TIncludes> service, TKey id, TIncludes includes,
        ArchivedFilter? archived = null, CancellationToken token = default)
        where TEntity : class, IEntity<TKey>
        where TSearchObject : class, ISearchObject<TKey>, new()
        where TSortBy : struct, Enum
        where TIncludes : struct, Enum
    {
        if (IsNone(id))
        {
            return null;
        }
        var so = SearchObjectCoercion.Coerce<TSearchObject>(new { Id = id, Archived = archived });
        var rows = await service.List([so], [], includes, new PagingInfo { PageSize = 2 }, token);
        return Requested<TEntity, TKey>(id, rows);
    }

    /// <summary>
    /// The row <paramref name="id"/> among <paramref name="rows"/>, the answer of a lookup by that id;
    /// <see langword="null"/> when there is none. A row whose key is not <paramref name="id"/> (see <see cref="SameKey{TKey}"/>),
    /// or a second row with that key, fails with <see cref="InvalidOperationException"/>. The same instance answered twice
    /// (identity resolution) is one row.
    /// </summary>
    public static TEntity? Requested<TEntity, TKey>(TKey id, IEnumerable<TEntity> rows)
        where TEntity : class, IEntity<TKey>
    {
        TEntity? requested = null;
        foreach (var row in rows)
        {
            if (!SameKey(row.Id, id))
            {
                throw new InvalidOperationException(
                    $"Looking up {typeof(TEntity).Name} by id {Quote(id)} answered a row with another id: the id filter is not applied. " +
                    "Register the default global filters (UseEntities(o => o.UseDefaults()), or AddDefaultGlobalQueryFilters()), " +
                    "or have the entity's query builder apply SearchObject.Id.");
            }
            if (requested != null && !ReferenceEquals(requested, row))
            {
                throw new InvalidOperationException(
                    $"Looking up {typeof(TEntity).Name} by id {Quote(id)} answered more than one row with that id: a lookup by id needs " +
                    "a query that answers each row once (a filter that joins another table repeats a row unless it applies Distinct()).");
            }
            requested = row;
        }
        return requested;
    }

    /// <summary>
    /// Whether a stored key is the key asked for, as the database compares them. A <see cref="string"/> key matches
    /// ignoring case and trailing spaces, as a case-insensitive collation that ignores trailing spaces does: the database
    /// answers the row <c>abc</c> to a lookup of <c>ABC</c>, and that is the row asked for. A match an accent-insensitive
    /// collation makes (<c>cafe</c> for a stored <c>café</c>) is not one. Every other key type compares by its own equality.
    /// Without an id filter the list by id answers any row in scope, and this cannot tell the database's match from it:
    /// the only row in scope is then taken for a requested key that differs from it only in case or trailing spaces.
    /// </summary>
    public static bool SameKey<TKey>(TKey stored, TKey requested)
        => stored is string storedText && requested is string requestedText
            ? string.Equals(storedText.TrimEnd(' '), requestedText.TrimEnd(' '), StringComparison.OrdinalIgnoreCase)
            : EqualityComparer<TKey>.Default.Equals(stored, requested);

    // the id as sent, quoted, without line breaks or other control characters a log would print as they are
    private static string Quote<TKey>(TKey id)
    {
        var text = $"{id}";
        var clean = new string(text.Take(100).Select(c => char.IsControl(c) ? '?' : c).ToArray());
        return $"'{clean}{(text.Length > 100 ? "…" : "")}'";
    }

    /// <summary>Whether <paramref name="id"/> is the key type's default, which names no row.</summary>
    public static bool IsNone<TKey>(TKey? id) => id is null || EqualityComparer<TKey>.Default.Equals(id, default!);
}

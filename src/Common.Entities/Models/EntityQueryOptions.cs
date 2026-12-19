namespace Regira.Entities.Models;

/// <summary>
/// Runtime carrier for the query-pipeline behavior configured at <c>UseEntities()</c>.
/// Registered as a singleton and resolved by the query builders.
/// </summary>
public class EntityQueryOptions
{
    /// <summary>The default of <see cref="MaxSortValues"/>.</summary>
    public const int DefaultMaxSortValues = 16;

    /// <summary>The key of the error that refuses too many sort values: the query-string parameter they bind from.</summary>
    public const string SortByKey = "sortBy";

    /// <summary>
    /// Which rows of an <c>IArchivable</c> entity a query returns when the search object leaves
    /// <see cref="Models.Abstractions.ISearchObject.Archived"/> null. Defaults to
    /// <see cref="ArchivedFilter.Excluded"/> (archived rows invisible).
    /// </summary>
    public ArchivedFilter DefaultArchivedFilter { get; set; }

    /// <summary>
    /// The most sort values one list or search may carry. Each value adds an ordering call to the query, and EF Core
    /// translates a query recursively, so a long list overflows the stack, which ends the process. Defaults to
    /// <see cref="DefaultMaxSortValues"/>, sized for a default thread stack; a host that lowers the thread stack size
    /// lowers this limit with it. <c>0</c> takes no sort value from a request while the default order still applies; a
    /// value below 0 throws <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    public int MaxSortValues
    {
        get => _maxSortValues;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _maxSortValues = value;
        }
    }
    private int _maxSortValues = DefaultMaxSortValues;

    /// <summary>
    /// Refuses more than <see cref="MaxSortValues"/> sort values with the 400 of a refused input: an
    /// <see cref="EntityInputException{T}"/> with one error keyed <c>sortBy</c>, whose args carry <c>max</c>.
    /// </summary>
    /// <param name="count">The number of sort values; <c>null</c> is none.</param>
    public void ThrowIfTooManySortValues<TEntity>(int? count)
    {
        if (count > MaxSortValues)
        {
            throw new EntityInputException<TEntity>("The sort is not valid.")
            {
                Errors = [new EntityInputError(SortByKey, $"A request takes at most {MaxSortValues} sort values.", new Dictionary<string, object?> { ["max"] = MaxSortValues })]
            };
        }
    }
}

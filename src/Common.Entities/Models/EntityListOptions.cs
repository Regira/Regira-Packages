namespace Regira.Entities.Models;

/// <summary>
/// Runtime carrier for the list/paging options configured at <c>UseEntities()</c>.
/// Registered as a singleton and resolved by the List/Search endpoints to apply a default and a maximum
/// page size to what a request asks for. Both values are optional.
/// </summary>
public class EntityListOptions
{
    /// <summary>
    /// The most rows a List or Search request may ask for when no <see cref="MaxPageSize"/> is configured: 1,000. It
    /// bounds request input only; a service called from the application's own code returns what it is asked for.
    /// </summary>
    public const int DefaultMaxPageSize = 1000;

    /// <summary>Default page size applied when the caller omits paging (<c>PageSize</c> is <c>null</c>). <c>null</c> = no default (an omitted request is then bounded only by the maximum).</summary>
    public int? DefaultPageSize { get; set; }
    /// <summary>
    /// Upper limit a requested page size is clamped to, and the size a <c>pageSize &lt;= 0</c> opt-out falls back to.
    /// <c>null</c> means <see cref="DefaultMaxPageSize"/>; set <see cref="int.MaxValue"/> to let a request ask for every
    /// row. A value of 0 or below throws <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    public int? MaxPageSize
    {
        get;
        set => field = CheckMaxPageSize(value);
    }

    /// <summary>Returns <paramref name="maxPageSize"/>; throws <see cref="ArgumentOutOfRangeException"/> for 0 or below.</summary>
    public static int? CheckMaxPageSize(int? maxPageSize) => maxPageSize is <= 0
        ? throw new ArgumentOutOfRangeException(nameof(MaxPageSize), maxPageSize,
            "The maximum page size must be positive: leave it null for the default (1,000), or set int.MaxValue to let a request ask for every row.")
        : maxPageSize;
}

/// <summary>
/// Per-entity override of the global <see cref="EntityListOptions"/>, configured via
/// <c>SetPageSize(...)</c> on the entity service builder. When registered, it fully defines that
/// entity's paging, with no fallback to the global options: a <c>null</c> <see cref="EntityListOptions.DefaultPageSize"/>
/// gives a request that names no page size the maximum, and a <c>null</c> <see cref="EntityListOptions.MaxPageSize"/> is
/// <see cref="EntityListOptions.DefaultMaxPageSize"/>.
/// </summary>
/// <typeparam name="TEntity">The entity this override applies to.</typeparam>
public class EntityListOptions<TEntity> : EntityListOptions where TEntity : class;

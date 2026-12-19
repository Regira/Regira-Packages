using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.DependencyInjection.Attachments.Abstractions;
using Regira.Entities.DependencyInjection.ServiceCollections;
using Regira.Entities.DependencyInjection.Validation;
using Regira.Entities.Mapping.Abstractions;
using Regira.Entities.Models;

namespace Regira.Entities.DependencyInjection.ServiceCollections.Models;

public class EntityServiceCollectionOptions(IServiceCollection services)
{
    public IServiceCollection Services => services;
    public Func<IServiceCollection, IEntityMapConfigurator>? EntityMapConfiguratorFactory { get; set; }
    /// <summary>
    /// Optional registrar that wires up an <see cref="Regira.Entities.Attachments.Abstractions.IAttachmentUriResolver{TEntityAttachment}"/>
    /// for attachment DTOs. Set via the web-side <c>UseAttachmentUris()</c> extension. When <c>null</c>, attachment
    /// DTOs get a <c>null</c> Uri (no ASP.NET Core dependency required).
    /// </summary>
    public IAttachmentUriResolverRegistrar? AttachmentUriRegistrar { get; set; }

    private int? _defaultPageSize;
    private int? _maxPageSize;

    /// <summary>
    /// Default page size applied by the List/Search endpoints when the caller omits paging.
    /// <c>null</c> = no default (an omitted request is bounded only by <see cref="MaxPageSize"/>).
    /// </summary>
    public int? DefaultPageSize
    {
        get => _defaultPageSize;
        set { _defaultPageSize = value; PageSizeConfigured = true; }
    }
    /// <summary>
    /// Maximum page size enforced by the List/Search endpoints. Any requested page size larger than this is clamped down.
    /// <c>null</c> means <see cref="EntityListOptions.DefaultMaxPageSize"/> (1,000); <see cref="int.MaxValue"/> lets a
    /// request ask for every row; 0 or below throws <see cref="ArgumentOutOfRangeException"/>. It bounds what a request
    /// asks, not what the application's own service calls return.
    /// </summary>
    public int? MaxPageSize
    {
        get => _maxPageSize;
        set { _maxPageSize = EntityListOptions.CheckMaxPageSize(value); PageSizeConfigured = true; }
    }
    /// <summary>
    /// Whether paging defaults were explicitly configured on this options instance (via <see cref="DefaultPageSize"/>,
    /// <see cref="MaxPageSize"/> or <see cref="SetPageSize"/>). Used so that across multiple <c>UseEntities()</c> calls
    /// the last explicit configuration wins and a call that never touches paging does not clobber an earlier one.
    /// </summary>
    public bool PageSizeConfigured { get; private set; }
    /// <summary>
    /// Sets the default and maximum page sizes for the List/Search endpoints. See <see cref="DefaultPageSize"/> and <see cref="MaxPageSize"/>.
    /// Calling it with no arguments (both <c>null</c>) takes away the default: an omitted or <c>0</c> page size then
    /// returns up to <see cref="EntityListOptions.DefaultMaxPageSize"/> rows.
    /// </summary>
    /// <param name="pageSize">The default page size (applied when the caller omits paging).</param>
    /// <param name="maxPageSize">The maximum page size — also the size a <c>pageSize &lt;= 0</c> opt-out falls back to.</param>
    /// <returns>The current <see cref="EntityServiceCollectionOptions"/> instance.</returns>
    public EntityServiceCollectionOptions SetPageSize(int? pageSize = null, int? maxPageSize = null)
    {
        DefaultPageSize = pageSize;
        MaxPageSize = maxPageSize;
        return this;
    }

    private ArchivedFilter _defaultArchivedFilter;

    /// <summary>
    /// Which rows of an <c>IArchivable</c> entity a query returns when the search object leaves
    /// <c>Archived</c> null. Default (<see cref="ArchivedFilter.Excluded"/>) hides archived rows.
    /// </summary>
    public ArchivedFilter DefaultArchivedFilter
    {
        get => _defaultArchivedFilter;
        set { _defaultArchivedFilter = value; ArchivedFilterConfigured = true; }
    }
    private int _maxSortValues = EntityQueryOptions.DefaultMaxSortValues;

    /// <summary>
    /// The most <c>sortBy</c> values one list or search may carry; more answer 400 (error key <c>sortBy</c>, the limit
    /// as <c>max</c>), and the entity service and the mediator throw <see cref="EntityInputException"/> to a direct
    /// caller. Each value adds an ordering call to the query, and a long list overflows the stack that translates it,
    /// which ends the process. Defaults to <see cref="EntityQueryOptions.DefaultMaxSortValues"/>, sized for a default
    /// thread stack; a host that lowers the thread stack size lowers this limit with it. <c>0</c> takes no sort value
    /// from a request (any value answers 400) while the default order still applies; a value below 0 throws
    /// <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    public int MaxSortValues
    {
        get => _maxSortValues;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _maxSortValues = value;
            SortLimitConfigured = true;
        }
    }
    /// <summary>Whether <see cref="DefaultArchivedFilter"/> was set on this options instance.</summary>
    public bool ArchivedFilterConfigured { get; private set; }
    /// <summary>Whether <see cref="MaxSortValues"/> was set on this options instance.</summary>
    public bool SortLimitConfigured { get; private set; }
    /// <summary>
    /// Whether query behavior was explicitly configured on this options instance. Across multiple
    /// <c>UseEntities()</c> calls each setting keeps the last value a call set (<see cref="ArchivedFilterConfigured"/>,
    /// <see cref="SortLimitConfigured"/>): a call changes only what it sets, and an untouched call changes nothing.
    /// </summary>
    public bool QueryBehaviorConfigured => ArchivedFilterConfigured || SortLimitConfigured;

    private RefetchAfterSave _refetchAfterSave;

    /// <summary>Whether the web save endpoints re-fetch the entity after <c>SaveChanges()</c>. Default re-fetches.</summary>
    public RefetchAfterSave RefetchAfterSave
    {
        get => _refetchAfterSave;
        set { _refetchAfterSave = value; ReadBehaviorConfigured = true; }
    }
    /// <summary>Whether read behavior was explicitly configured (same last-explicit-wins semantics as paging).</summary>
    public bool ReadBehaviorConfigured { get; private set; }

    /// <summary>Startup-validation settings; configure via <see cref="ConfigureValidation"/>.</summary>
    public EntityValidationOptions Validation { get; } = new();
    /// <summary>Whether <see cref="ConfigureValidation"/> was called (same last-explicit-wins semantics as paging).</summary>
    public bool ValidationConfigured { get; private set; }
    /// <summary>
    /// Configures the startup validation of entity registrations (arity mismatches, unwired
    /// interceptors, ignored search inputs). Runs in Development by default; set
    /// <c>v.Enabled = true</c> to opt in for Production or <c>false</c> to disable.
    /// </summary>
    public EntityServiceCollectionOptions ConfigureValidation(Action<EntityValidationOptions> configure)
    {
        configure(Validation);
        ValidationConfigured = true;
        return this;
    }

    /// <summary>
    /// The DbContext plumbing that <c>UseEntities&lt;TContext&gt;()</c> wires into the context's options
    /// automatically, so <c>AddDbContext</c> only needs the provider. <c>UseDefaults()</c> enables
    /// <see cref="Models.DbContextWiring.All"/>; without <c>UseDefaults()</c> pick the pieces matching your
    /// manual registrations via <see cref="WireDbContext"/>.<br />
    /// The standalone <c>AddAutoTruncateInterceptors()</c> / <c>AddUtcDateTimeConvention()</c> extensions
    /// (<c>Regira.DAL.EFcore</c>) compose safely — wiring is idempotent, so double configuration cannot occur.
    /// </summary>
    public DbContextWiring DbContextWiring { get; set; }

    /// <summary>
    /// Selects the DbContext plumbing that <c>UseEntities&lt;TContext&gt;()</c> wires into the context's
    /// options automatically (see <see cref="DbContextWiring"/>). Defaults to everything; combine flags for
    /// à-la-carte wiring, e.g. <c>WireDbContext(DbContextWiring.PrimerInterceptors)</c> for a setup that only
    /// registers primers, or <c>WireDbContext(DbContextWiring.None)</c> (after <c>UseDefaults()</c>) to wire
    /// the DbContext options yourself.
    /// </summary>
    /// <param name="wiring"></param>
    /// <returns>The current <see cref="EntityServiceCollectionOptions"/> instance.</returns>
    public EntityServiceCollectionOptions WireDbContext(DbContextWiring wiring = DbContextWiring.All)
    {
        DbContextWiring = wiring;
        return this;
    }

    /// <summary>
    /// Selects the default DbContext plumbing (<see cref="Models.DbContextWiring.All"/>): the
    /// primer/normalizer/auto-truncate/reactor SaveChanges interceptors, the UTC date convention, the archived
    /// query filter and the concurrency-token convention — shorthand for <see cref="WireDbContext"/> with <see cref="Models.DbContextWiring.All"/>.
    /// <c>UseEntities&lt;TContext&gt;()</c> wires the selection into the context's options automatically
    /// (assignability match — abstract-base registrations cover derived provider-specific contexts, in any
    /// registration order). Called by <c>UseDefaults()</c>; call it directly in setups that skip
    /// <c>UseDefaults()</c> but want the full default wiring.
    /// </summary>
    /// <returns>The current <see cref="EntityServiceCollectionOptions"/> instance.</returns>
    public EntityServiceCollectionOptions AddDefaultInterceptors()
        => WireDbContext();

    /// <summary>
    /// Enables (default) or disables UTC handling of entity <see cref="DateTime"/> values, process-wide
    /// (sets <see cref="Regira.Utilities.DateTimeDefaults.UseUtc"/>): timestamp primers write <see cref="DateTime.UtcNow"/>
    /// and normalize client-supplied values, query filters normalize input dates to UTC, and the UTC date
    /// convention's converter follows the same policy (it passes values through unchanged when UTC is disabled).<br />
    /// When disabled, timestamps use <see cref="DateTime.Now"/> and <see cref="DateTime"/> values are used exactly as given.
    /// </summary>
    /// <param name="enabled"></param>
    /// <returns>The current <see cref="EntityServiceCollectionOptions"/> instance.</returns>
    public EntityServiceCollectionOptions UseUtc(bool enabled = true)
    {
        Utilities.DateTimeDefaults.UseUtc = enabled;
        return this;
    }

    /// <summary>
    /// Replaces the default <c>EntityRepository</c> with the app's own repository for every <c>For&lt;&gt;()</c>
    /// registration that names no repository of its own (<c>e.HasRepository&lt;T&gt;()</c> still wins).
    /// <para>
    /// Pass each type unbound, e.g. <c>typeof(AppRepository&lt;&gt;), typeof(AppRepository&lt;,&gt;)</c>. A type is
    /// matched to a registration by its number of type parameters, mirroring the <c>EntityRepository</c> it derives
    /// from: 1 for <c>For&lt;TEntity&gt;()</c> (int key), 2 for <c>For&lt;TEntity, TKey&gt;()</c>, 3 for
    /// <c>For&lt;TEntity, TKey, TSearchObject&gt;()</c>, 4 for <c>For&lt;TEntity, TSearchObject, TSortBy, TIncludes&gt;()</c>
    /// and 5 for <c>For&lt;TEntity, TKey, TSearchObject, TSortBy, TIncludes&gt;()</c>. A registration whose shape has no
    /// type keeps the default, which startup validation reports.
    /// </para>
    /// Applies to the <c>For&lt;&gt;()</c> calls that follow it, across every <c>UseEntities()</c> call on this service collection.
    /// </summary>
    /// <param name="repositoryTypes">Open generic repository types, at most one per number of type parameters.</param>
    /// <returns>The current <see cref="EntityServiceCollectionOptions"/> instance.</returns>
    public EntityServiceCollectionOptions UseRepository(params Type[] repositoryTypes)
    {
        var registry = EntityRepositoryRegistry.For(Services);
        foreach (var repositoryType in repositoryTypes)
        {
            registry.Use(repositoryType);
        }
        return this;
    }

    // See extension methods for implementations
}
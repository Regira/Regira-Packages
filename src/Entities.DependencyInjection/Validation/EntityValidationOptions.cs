namespace Regira.Entities.DependencyInjection.Validation;

/// <summary>
/// Controls the startup validation of entity registrations (arity mismatches, unwired interceptors,
/// ignored search inputs). Configure via <c>UseEntities(o =&gt; o.ConfigureValidation(v =&gt; ...))</c>.
/// </summary>
public class EntityValidationOptions
{
    private readonly HashSet<Type> _ignoredSearch = [];

    /// <summary>
    /// <c>null</c> (default) = run in the Development environment only; <c>true</c> = always run
    /// (opt-in for Production); <c>false</c> = never run.
    /// </summary>
    public bool? Enabled { get; set; }
    /// <summary>
    /// Whether error-severity issues stop the host with an aggregated exception (default) or are only logged.
    /// Warnings are always logged and never throw.
    /// </summary>
    public bool ThrowOnError { get; set; } = true;
    /// <summary>
    /// Silences the warning for an entity served as its own DTO or input DTO, or through a DTO that derives from it (an
    /// <c>EntityControllerBase&lt;TEntity&gt;</c> subclass, a controller whose <c>TDto</c> or <c>TInputDto</c> is the entity,
    /// or <c>UseDtos&lt;TEntity, TEntity&gt;()</c> on the mapped endpoints), for an app that means it: a prototype, an
    /// internal tool. It silences every such surface of the app. Default <c>false</c>.
    /// </summary>
    public bool AllowEntityAsDto { get; set; }

    /// <summary>
    /// Silences the warning that <c>?q=</c> is ignored for <typeparamref name="TEntity"/>, for an entity that means it: one
    /// that offers no text search, or whose own <c>IEntityService</c> or <c>IEntityRepository</c> applies <c>Q</c>. Name the
    /// type its <c>For&lt;&gt;()</c> registration has; every other entity still warns. It changes no request: where nothing
    /// applies <c>Q</c>, a <c>q</c> parameter returns unfiltered results.
    /// </summary>
    public EntityValidationOptions AllowIgnoredSearch<TEntity>()
    {
        _ignoredSearch.Add(typeof(TEntity));
        return this;
    }

    internal bool AllowsIgnoredSearch(Type entityType) => _ignoredSearch.Contains(entityType);
}

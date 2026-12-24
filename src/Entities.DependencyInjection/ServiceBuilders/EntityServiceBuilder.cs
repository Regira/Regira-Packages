using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.Attributes;
using Regira.Entities.DependencyInjection.Mapping;
using Regira.Entities.DependencyInjection.Normalizers;
using Regira.Entities.DependencyInjection.Preppers;
using Regira.Entities.DependencyInjection.Primers;
using Regira.Entities.DependencyInjection.Processors;
using Regira.Entities.DependencyInjection.QueryBuilders;
using Regira.Entities.DependencyInjection.Reactors;
using Regira.Entities.DependencyInjection.ServiceBuilders.Abstractions;
using Regira.Entities.DependencyInjection.ServiceCollections;
using Regira.Entities.DependencyInjection.ServiceCollections.Models;
using Regira.Entities.DependencyInjection.Validation;
using Regira.Entities.DependencyInjection.Validators;
using Regira.Entities.Normalizing.Abstractions;
using Regira.Entities.EFcore.Preppers;
using Regira.Entities.Preppers;
using Regira.Entities.Preppers.Abstractions;
using Regira.Entities.EFcore.Primers;
using Regira.Entities.EFcore.Primers.Abstractions;
using Regira.Entities.EFcore.Processing;
using Regira.Entities.Processing.Abstractions;
using Regira.Entities.EFcore.QueryBuilders;
using Regira.Entities.QueryBuilders.Abstractions;
using Regira.Entities.EFcore.Services;
using Regira.Entities.Mapping.Abstractions;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Reactors;
using Regira.Entities.Reactors.Abstractions;
using Regira.Entities.Services.Abstractions;
using Regira.Entities.Validators.Abstractions;
using System.Linq.Expressions;

namespace Regira.Entities.DependencyInjection.ServiceBuilders;

public class EntityServiceBuilder<TContext, TEntity, TKey>(EntityServiceCollectionOptions options)
    : EntityServiceCollection<TContext>(options),
        IEntityServiceBuilder<TContext, TEntity, TKey>
    where TContext : DbContext
    where TEntity : class, IEntity<TKey>
{
    public bool HasEntityService() => HasService<IEntityService<TEntity, TKey>>();
    public bool HasService<TService>() => Services.Any(s => s.ServiceType == typeof(TService));

    // The service families a Use*/Has* call registers an implementation under
    private protected static readonly Type[] EntityServiceFamily = [typeof(IEntityService<>), typeof(IEntityService<,>), typeof(IEntityService<,,>), typeof(IEntityService<,,,>), typeof(IEntityService<,,,,>)];
    private protected static readonly Type[] RepositoryFamily = [typeof(IEntityRepository<>), typeof(IEntityRepository<,>), typeof(IEntityRepository<,,>), typeof(IEntityRepository<,,,>), typeof(IEntityRepository<,,,,>)];
    private protected static readonly Type[] ManagerFamily = [typeof(IEntityManager<>), typeof(IEntityManager<,>), typeof(IEntityManager<,,>), typeof(IEntityManager<,,,>), typeof(IEntityManager<,,,,>)];
    private protected static readonly Type[] ReadServiceFamily = [typeof(IEntityReadService<,>), typeof(IEntityReadService<,,>), typeof(IEntityReadService<,,,,>)];
    private protected static readonly Type[] WriteServiceFamily = [typeof(IEntityWriteService<,>)];

    /// <summary>
    /// Registers <paramref name="implementation"/> under every interface of <paramref name="families"/> it implements
    /// for <typeparamref name="TEntity"/>, read from the type as <see cref="EntityRepositoryRegistry.ServiceTypesOf"/>
    /// reads the defaults, so every builder shape — and a call chained after a base-builder method — registers the
    /// same set. A <paramref name="factory"/> serves every one of them, and the implementation type itself.
    /// </summary>
    private protected void RegisterAs(Type implementation, Func<IServiceProvider, object>? factory, params Type[][] families)
    {
        var serviceTypes = new[] { implementation }.Concat(implementation.GetInterfaces())
            .Where(t => t is { IsInterface: true, IsGenericType: true }
                        && t.GetGenericArguments()[0] == typeof(TEntity)
                        && families.Any(family => family.Contains(t.GetGenericTypeDefinition())))
            .Distinct();
        foreach (var serviceType in serviceTypes)
        {
            Services.Add(factory == null
                ? ServiceDescriptor.Transient(serviceType, implementation)
                : ServiceDescriptor.Transient(serviceType, factory));
        }
        if (factory != null)
        {
            Services.Add(ServiceDescriptor.Transient(implementation, factory));
        }
    }

    // Build
    [Obsolete("Nothing calls it: For<>() registers the defaults. Will be removed in v7.")]
    public virtual void Build()
    {
        // Query Builder
        if (!HasService<IQueryBuilder<TEntity, TKey, SearchObject<TKey>, EntitySortBy, EntityIncludes>>())
        {
            AddDefaultQueryBuilder();
        }
        // Read Service
        if (!HasService<IEntityReadService<TEntity, TKey, SearchObject<TKey>>>())
        {
            UseReadService<EntityReadService<TContext, TEntity, TKey, SearchObject<TKey>>>();
        }
        // Write Service
        if (!HasService<IEntityWriteService<TEntity, TKey>>())
        {
            UseWriteService<EntityWriteService<TContext, TEntity, TKey>>();
        }
        // Entity Repository
        if (!HasService<IEntityRepository<TEntity, TKey>>())
        {
            HasRepositoryInner<EntityRepository<TEntity, TKey>>();
        }
        // Entity Service
        if (!HasService<IEntityService<TEntity, TKey>>())
        {
            UseEntityService<EntityRepository<TEntity, TKey>>();
        }
    }


    // Entity mapping
    public MappedEntityServiceBuilder<TContext, TEntity, TKey, TDto, TInputDto> UseMapping<TDto, TInputDto>(Action<IEntityMapConfigurator>? mapAction = null)
    {
        if (Options.EntityMapConfiguratorFactory == null)
        {
            throw new InvalidOperationException("Missing mapping configuration. Configure a mapper first, e.g. UseEntities(o => o.UseMapsterMapping()), o.UseAutoMapper() or o.UseManualMapping(), before configuring entity mappings.");
        }

        var mapConfig = Options.EntityMapConfiguratorFactory.Invoke(Options.Services);
        mapConfig.Configure<TEntity, TDto>();
        mapConfig.Configure<TInputDto, TEntity>();
        mapAction?.Invoke(mapConfig);
        Services.AddSingleton(new EntityMappingRegistration(typeof(TEntity), typeof(TDto), typeof(TInputDto)));

        return new MappedEntityServiceBuilder<TContext, TEntity, TKey, TDto, TInputDto>(Options);
    }
    public MappedEntityServiceBuilder<TContext, TEntity, TKey> UseMapping(Type dto, Type inputDto, Action<IEntityMapConfigurator>? mapAction = null)
    {
        if (Options.EntityMapConfiguratorFactory == null)
        {
            throw new InvalidOperationException("Missing mapping configuration. Configure a mapper first, e.g. UseEntities(o => o.UseMapsterMapping()), o.UseAutoMapper() or o.UseManualMapping(), before configuring entity mappings.");
        }

        var mapConfig = Options.EntityMapConfiguratorFactory.Invoke(Options.Services);
        mapConfig.Configure(typeof(TEntity), dto);
        mapConfig.Configure(inputDto, typeof(TEntity));
        mapAction?.Invoke(mapConfig);
        Services.AddSingleton(new EntityMappingRegistration(typeof(TEntity), dto, inputDto));

        return new MappedEntityServiceBuilder<TContext, TEntity, TKey>(Options);
    }
    /// <summary>
    /// Maps the entity with the app's own code, under <c>UseEntities(o => o.UseManualMapping())</c>. A delegate can be a
    /// lambda, a static method or a method a source generator wrote.
    /// </summary>
    /// <param name="toDto">The entity to its output DTO, nested DTOs included.</param>
    /// <param name="toEntity">
    /// The input DTO to a new entity. A member it leaves out is saved as its default on every update, unless it is
    /// <c>[ServerOwned]</c>; without the <c>Id</c>, <c>POST save</c> inserts where it should update.
    /// </param>
    /// <param name="toInput">
    /// The entity to its input DTO, which a <c>PATCH</c> merges the sent members into. Needed when an input member is
    /// named differently from its entity member: without it, a <c>PATCH</c> that leaves that member out clears it.
    /// </param>
    /// <exception cref="InvalidOperationException">The mapper is not the one of <c>UseManualMapping()</c>.</exception>
    public MappedEntityServiceBuilder<TContext, TEntity, TKey, TDto, TInputDto> UseMapping<TDto, TInputDto>(
        Func<TEntity, TDto> toDto, Func<TInputDto, TEntity> toEntity, Func<TEntity, TInputDto>? toInput = null)
    {
        var maps = Options.GetManualMaps();
        maps.Add(toDto);
        maps.Add(toEntity);
        if (toInput != null)
        {
            Services.AddSingleton(new EntityInputMap<TEntity, TInputDto>(toInput));
            Services.AddSingleton(new EntityInputMapRegistration(typeof(TEntity), typeof(TInputDto)));
        }
        return UseMapping<TDto, TInputDto>();
    }
    public EntityServiceBuilder<TContext, TEntity, TKey> AddMapping<TSource, TTarget>()
    {
        if (Options.EntityMapConfiguratorFactory == null)
        {
            throw new InvalidOperationException("Missing mapping configuration. Configure a mapper first, e.g. UseEntities(o => o.UseMapsterMapping()), o.UseAutoMapper() or o.UseManualMapping(), before configuring entity mappings.");
        }

        var mapConfig = Options.EntityMapConfiguratorFactory.Invoke(Options.Services);
        mapConfig.Configure<TSource, TTarget>();

        return this;
    }
    /// <summary>
    /// Adds one more map to <c>UseManualMapping()</c>, for a pair the app maps through <see cref="IEntityMapper"/> itself.
    /// A nested pair needs none: the entity's own map writes it out.
    /// </summary>
    /// <exception cref="InvalidOperationException">The mapper is not the one of <c>UseManualMapping()</c>.</exception>
    public EntityServiceBuilder<TContext, TEntity, TKey> AddMapping<TSource, TTarget>(Func<TSource, TTarget> map)
    {
        Options.GetManualMaps().Add(map);
        return this;
    }
    public EntityServiceBuilder<TContext, TEntity, TKey> AddMapping(Type sourceType, Type targetType)
    {
        if (Options.EntityMapConfiguratorFactory == null)
        {
            throw new InvalidOperationException("Missing mapping configuration. Configure a mapper first, e.g. UseEntities(o => o.UseMapsterMapping()), o.UseAutoMapper() or o.UseManualMapping(), before configuring entity mappings.");
        }

        var mapConfig = Options.EntityMapConfiguratorFactory.Invoke(Options.Services);
        mapConfig.Configure(sourceType, targetType);

        return this;
    }

    // Entity service
    /// <summary>
    /// Adds the repository this <c>For&lt;&gt;()</c> shape gets by default — <see cref="EntityRepository{TEntity, TKey}"/>,
    /// or the app's own type of the same shape set with <c>UseEntities(o =&gt; o.UseRepository(...))</c> — as implementation for:
    /// <list type="bullet">
    ///     <item><see cref="IEntityService{TEntity}"/></item>
    ///     <item><see cref="IEntityService{TEntity, TKey}"/></item>
    /// </list>
    /// </summary>
    /// <returns></returns>
    public EntityServiceBuilder<TContext, TEntity, TKey> AddDefaultService()
    {
        RegisterDefaultService(typeof(EntityRepository<TEntity, TKey>));
        return this;
    }
    /// <summary>
    /// Registers, under the entity-service interfaces, the repository that serves a registration whose default is
    /// <paramref name="defaultRepositoryType"/>: the app's type of that shape set with <c>UseRepository()</c> when it can
    /// serve the entity, else the default. Neither checks nor records anything: a registration the configuration makes
    /// afterwards may replace it, and <c>For&lt;&gt;()</c>'s own default registration does both for what is left.
    /// </summary>
    private protected void RegisterDefaultService(Type defaultRepositoryType)
        => RegisterAs(EntityRepositoryRegistry.For(Services).ResolveOrDefault(defaultRepositoryType), null, EntityServiceFamily);
    /// <summary>
    /// Adds <typeparamref name="TService"/> implementation for
    /// <list type="bullet">
    ///     <item><see cref="IEntityService{TEntity, TKey}"/></item>
    /// </list>
    /// </summary>
    /// <typeparam name="TService"></typeparam>
    /// <returns></returns>
    public EntityServiceBuilder<TContext, TEntity, TKey> UseEntityService<TService>()
        where TService : class, IEntityService<TEntity, TKey>, IEntityService<TEntity, TKey, SearchObject<TKey>>
    {
        RegisterAs(typeof(TService), null, EntityServiceFamily);
        return this;
    }
    /// <summary>
    /// Adds an implementation for
    /// <list type="bullet">
    ///     <item><see cref="IEntityService{TEntity, TKey}"/></item>
    /// </list>
    /// </summary>
    /// <returns></returns>
    public EntityServiceBuilder<TContext, TEntity, TKey> UseEntityService<TService>(Func<IServiceProvider, TService> factory)
        where TService : class, IEntityService<TEntity, TKey, SearchObject<TKey>>
    {
        RegisterAs(typeof(TService), p => factory(p), EntityServiceFamily);
        return this;
    }

    // Read Service
    public EntityServiceBuilder<TContext, TEntity, TKey> UseReadService<TService>()
        where TService : class, IEntityReadService<TEntity, TKey, SearchObject<TKey>>
    {
        RegisterAs(typeof(TService), null, ReadServiceFamily);
        return this;
    }
    // Write Service
    public EntityServiceBuilder<TContext, TEntity, TKey> UseWriteService<TService>()
        where TService : class, IEntityWriteService<TEntity, TKey>
    {
        RegisterAs(typeof(TService), null, WriteServiceFamily);
        return this;
    }

    // Entity Repository
    protected internal EntityServiceBuilder<TContext, TEntity, TKey> HasRepositoryInner<TService>()
        where TService : class, IEntityRepository<TEntity, TKey>, IEntityRepository<TEntity, TKey, SearchObject<TKey>>
    {
        RegisterAs(typeof(TService), null, RepositoryFamily);
        return this;
    }
    protected internal EntityServiceBuilder<TContext, TEntity, TKey> HasRepositoryInner<TImplementation>(Func<IServiceProvider, TImplementation> factory)
        where TImplementation : class, IEntityRepository<TEntity, TKey>, IEntityRepository<TEntity, TKey, SearchObject<TKey>>
    {
        RegisterAs(typeof(TImplementation), p => factory(p), RepositoryFamily);
        return this;
    }
    /// <summary>
    /// Adds <typeparamref name="TService"/> implementation for
    /// <list type="bullet">
    ///     <item><see cref="IEntityRepository{TEntity}"/></item>
    ///     <item><see cref="IEntityRepository{TEntity, TKey}"/></item>
    /// </list>
    /// </summary>
    /// <typeparam name="TService"></typeparam>
    /// <returns></returns>
    public EntityServiceBuilder<TContext, TEntity, TKey> HasRepository<TService>()
        where TService : class, IEntityRepository<TEntity, TKey, SearchObject<TKey>>
    {
        RegisterAs(typeof(TService), null, RepositoryFamily, EntityServiceFamily);
        return this;
    }
    /// <summary>
    /// Adds implementation for
    /// <list type="bullet">
    ///     <item><see cref="IEntityRepository{TEntity}"/></item>
    ///     <item><see cref="IEntityRepository{TEntity, TKey}"/></item>
    /// </list>
    /// </summary>
    /// <param name="factory"></param>
    /// <returns></returns>
    /// 
    public EntityServiceBuilder<TContext, TEntity, TKey> HasRepository<TImplementation>(Func<IServiceProvider, TImplementation> factory)
        where TImplementation : class, IEntityRepository<TEntity, TKey>, IEntityRepository<TEntity, TKey, SearchObject<TKey>>
    {
        RegisterAs(typeof(TImplementation), p => factory(p), RepositoryFamily, EntityServiceFamily);
        return this;
    }

    // Entity Manager
    /// <summary>
    /// Adds <typeparamref name="TService"/> implementation for
    /// <list type="bullet">
    ///     <item><see cref="IEntityManager{TEntity}"/></item>
    ///     <item><see cref="IEntityManager{TEntity, TKey}"/></item>
    /// </list>
    /// </summary>
    /// <typeparam name="TService"></typeparam>
    /// <returns></returns>
    public EntityServiceBuilder<TContext, TEntity, TKey> HasManager<TService>()
        where TService : class, IEntityManager<TEntity, TKey>, IEntityManager<TEntity, TKey, SearchObject<TKey>>
    {
        RegisterAs(typeof(TService), null, ManagerFamily, EntityServiceFamily);
        return this;
    }
    /// <summary>
    /// Adds implementation for
    /// <list type="bullet">
    ///     <item><see cref="IEntityManager{TEntity}"/></item>
    ///     <item><see cref="IEntityManager{TEntity, TKey}"/></item>
    /// </list>
    /// </summary>
    /// <param name="factory"></param>
    /// <returns></returns>
    public EntityServiceBuilder<TContext, TEntity, TKey> HasManager<TImplementation>(Func<IServiceProvider, TImplementation> factory)
        where TImplementation : class, IEntityManager<TEntity, TKey>, IEntityManager<TEntity, TKey, SearchObject<TKey>>
    {
        RegisterAs(typeof(TImplementation), p => factory(p), ManagerFamily, EntityServiceFamily);
        return this;
    }

    /* Reading */

    // Query Builders
    public EntityServiceBuilder<TContext, TEntity, TKey> AddDefaultQueryBuilder()
    {
        Services.AddDefaultQueryBuilder<TEntity, TKey>();
        Services.UseQueryBuilder<TEntity, TKey, QueryBuilder<TEntity, TKey>>();
        return this;
    }
    public EntityServiceBuilder<TContext, TEntity, TKey> UseQueryBuilder<TImplementation>()
        where TImplementation : class, IQueryBuilder<TEntity, TKey, SearchObject<TKey>, EntitySortBy, EntityIncludes>
    {
        Services.UseQueryBuilder<TEntity, TKey, SearchObject<TKey>, EntitySortBy, EntityIncludes, TImplementation>();
        return this;
    }
    public EntityServiceBuilder<TContext, TEntity, TKey> UseQueryBuilder<TImplementation>(Func<IServiceProvider, TImplementation> factory)
        where TImplementation : class, IQueryBuilder<TEntity, TKey, SearchObject<TKey>, EntitySortBy, EntityIncludes>
    {
        Services.UseQueryBuilder<TEntity, TKey, SearchObject<TKey>, EntitySortBy, EntityIncludes, TImplementation>(factory);
        return this;
    }

    // Query Filters
    public EntityServiceBuilder<TContext, TEntity, TKey> AddFilter<TImplementation>()
        where TImplementation : class, IFilteredQueryBuilder<TEntity, TKey, SearchObject<TKey>>
    {
        Services.AddFilter<TEntity, TKey, SearchObject<TKey>, TImplementation>();
        return this;
    }
    public EntityServiceBuilder<TContext, TEntity, TKey> AddFilter<TImplementation>(Func<IServiceProvider, TImplementation> factory)
        where TImplementation : class, IFilteredQueryBuilder<TEntity, TKey, SearchObject<TKey>>
    {
        Services.AddFilter<TEntity, TKey, SearchObject<TKey>, TImplementation>(factory);
        return this;
    }
    public EntityServiceBuilder<TContext, TEntity, TKey> Filter(Func<IQueryable<TEntity>, SearchObject<TKey>?, IQueryable<TEntity>> filterFunc)
    {
        AddFilter(_ => new EntityQueryFilter<TEntity, TKey, SearchObject<TKey>>(filterFunc));
        return this;
    }

    // Default SortBy
    public EntityServiceBuilder<TContext, TEntity, TKey> SortBy(Func<IQueryable<TEntity>, IQueryable<TEntity>> sortBy)
    {
        Services.AddTransient<ISortedQueryBuilder<TEntity, TKey>>(_ => new SortedQueryBuilder<TEntity, TKey>(sortBy));
        return this;
    }

    // Default Includes
    public EntityServiceBuilder<TContext, TEntity, TKey> Includes(Func<IQueryable<TEntity>, EntityIncludes?, IQueryable<TEntity>> addIncludes)
    {
        Services.AddTransient<IIncludableQueryBuilder<TEntity, TKey>>(_ => new IncludableQueryBuilder<TEntity, TKey>(addIncludes));
        return this;
    }

    // Paging defaults (per-entity override of the global EntityListOptions)
    /// <summary>
    /// Overrides the global default/max page size for this entity at the HTTP boundary. When called it
    /// fully defines this entity's paging: <paramref name="defaultPageSize"/> applies when the caller omits
    /// paging, <paramref name="maxPageSize"/> is the cap (and what a <c>pageSize &lt;= 0</c> opt-out falls back
    /// to); a <c>null</c> default means none, and a <c>null</c> maximum means
    /// <see cref="EntityListOptions.DefaultMaxPageSize"/>. Calling <c>SetPageSize()</c> with no arguments takes away the
    /// default, so a request without a page size gets up to that many rows; pass <c>maxPageSize: int.MaxValue</c> to let
    /// a request ask for every row. A maximum of 0 or below throws <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    public EntityServiceBuilder<TContext, TEntity, TKey> SetPageSize(int? defaultPageSize = null, int? maxPageSize = null)
    {
        Services.AddSingleton(new EntityListOptions<TEntity> { DefaultPageSize = defaultPageSize, MaxPageSize = maxPageSize });
        return this;
    }

    // Read behavior (per-entity override of the global EntityReadOptions)
    /// <summary>
    /// Overrides the read-path behavior for this entity: whether the save endpoints re-fetch the entity via
    /// <c>Details(id)</c> for the response. When called it fully defines this entity's read behavior (no
    /// fallback to the global options).
    /// </summary>
    public EntityServiceBuilder<TContext, TEntity, TKey> SetReadBehavior(RefetchAfterSave refetchAfterSave = RefetchAfterSave.Always)
    {
        Services.AddSingleton(new EntityReadOptions<TEntity> { RefetchAfterSave = refetchAfterSave });
        return this;
    }

    // EntityNormalizers
    public EntityServiceBuilder<TContext, TEntity, TKey> AddNormalizer<TNormalizer>()
        where TNormalizer : class, IEntityNormalizer<TEntity>
    {
        Services.AddNormalizer<TEntity, TNormalizer>();
        return this;
    }

    // Entity Processor
    public EntityServiceBuilder<TContext, TEntity, TKey> AddProcessor<TImplementation>()
        where TImplementation : class, IEntityProcessor<TEntity, EntityIncludes>
    {
        Services.AddProcessor<TEntity, EntityIncludes, TImplementation>();
        return this;
    }
    public EntityServiceBuilder<TContext, TEntity, TKey> AddProcessor<TImplementation>(Func<IServiceProvider, TImplementation> factory)
        where TImplementation : class, IEntityProcessor<TEntity, EntityIncludes>
    {
        Services.AddProcessor<TEntity, EntityIncludes, TImplementation>(factory);
        return this;
    }
    public EntityServiceBuilder<TContext, TEntity, TKey> Process(Func<IList<TEntity>, EntityIncludes?, Task> process)
    {
        return AddProcessor(_ => new EntityProcessor<TEntity, EntityIncludes>(process));
    }
    public EntityServiceBuilder<TContext, TEntity, TKey> Process(Action<TEntity, EntityIncludes?> process)
    {
        return AddProcessor(_ => new EntityProcessor<TEntity, EntityIncludes>((items, includes) =>
        {
            foreach (var item in items)
            {
                process(item, includes);
            }
            return Task.CompletedTask;
        }));
    }

    /* Writing */

    // Primers
    public EntityServiceBuilder<TContext, TEntity, TKey> AddPrimer<TPrimer>()
        where TPrimer : class, IEntityPrimer<TEntity>
    {
        Services.AddPrimer<TEntity, TPrimer>();
        return this;
    }
    public EntityServiceBuilder<TContext, TEntity, TKey> AddPrimer(Func<IServiceProvider, IEntityPrimer> factory)
    {
        Services.AddPrimer(factory);
        return this;
    }
    public EntityServiceBuilder<TContext, TEntity, TKey> Prime(Action<TEntity> primeFunc)
    {
        Services.AddPrimer(_ => new EntityPrimer<TEntity>((item, _) =>
        {
            primeFunc(item);
            return Task.CompletedTask;
        }));
        return this;
    }
    public EntityServiceBuilder<TContext, TEntity, TKey> Prime(Func<TEntity, EntityEntry, TContext, Task> primeFunc)
    {
        Services.AddPrimer(p => new EntityPrimer<TEntity>((item, entry)
            => primeFunc(item, entry, p.GetRequiredService<TContext>())));
        return this;
    }

    // Reactors
    /// <summary>
    /// Registers a reactor class for this entity: it runs once a save that changed a <typeparamref name="TEntity"/> row
    /// is committed, in a DI scope of its own. It reacts to this entity only, also when it is written against an
    /// interface or base type — register such a reactor with <c>options.AddReactor&lt;TReactor&gt;()</c> to reach every
    /// entity it covers.
    /// </summary>
    public EntityServiceBuilder<TContext, TEntity, TKey> AddReactor<TReactor>()
        where TReactor : class, IEntityReactor<TEntity>
    {
        Services.AddReactor<TEntity, TReactor>();
        return this;
    }
    /// <summary>
    /// Reacts to every committed change of this entity. <paramref name="reactFunc"/> receives the change and the
    /// reaction's own scoped <see cref="IServiceProvider"/>.
    /// </summary>
    public EntityServiceBuilder<TContext, TEntity, TKey> React(Func<IEntityChange<TEntity>, IServiceProvider, CancellationToken, Task> reactFunc)
    {
        Services.AddReactor<TEntity>(p => new EntityReactor<TEntity>((change, token) => reactFunc(change, p, token)));
        return this;
    }
    /// <summary>
    /// Reacts to the committed changes of this entity that <paramref name="canReact"/> selects, e.g.
    /// <c>change =&gt; change.HasChanged(x =&gt; x.Status)</c>. <paramref name="reactFunc"/> receives the change and the
    /// reaction's own scoped <see cref="IServiceProvider"/>.
    /// </summary>
    public EntityServiceBuilder<TContext, TEntity, TKey> React(Func<IEntityChange<TEntity>, bool> canReact,
        Func<IEntityChange<TEntity>, IServiceProvider, CancellationToken, Task> reactFunc)
    {
        Services.AddReactor<TEntity>(p => new EntityReactor<TEntity>((change, token) => reactFunc(change, p, token), canReact));
        return this;
    }
    /// <summary>
    /// Reacts when a committed save brought <paramref name="property"/> to <paramref name="value"/> — an inserted row
    /// holding it, or a stored row that held another value (<see cref="EntityChangeExtensions.ChangedTo{TEntity,TProp}"/>).
    /// <paramref name="reactFunc"/> receives the change and the reaction's own scoped <see cref="IServiceProvider"/>.
    /// </summary>
    /// <param name="property">The property, e.g. <c>x =&gt; x.Status</c>.</param>
    /// <param name="value">The value it must have been changed to.</param>
    /// <param name="reactFunc">Reacts to the change.</param>
    public EntityServiceBuilder<TContext, TEntity, TKey> React<TProp>(Expression<Func<TEntity, TProp>> property, TProp value,
        Func<IEntityChange<TEntity>, IServiceProvider, CancellationToken, Task> reactFunc)
    {
        // resolved here: an invalid selector must fail at registration, not on every commit
        MemberPath.Of(property);
        return React(change => change.ChangedTo(property, value), reactFunc);
    }
    /// <summary>
    /// Reacts to the committed changes of this entity <b>together</b>: <paramref name="reactFunc"/> is called once per
    /// commit with every change — never an empty list, in the order they were saved — and the reaction's own scoped
    /// <see cref="IServiceProvider"/>. The form for one query, one save or one message where <c>React</c> makes one per row.
    /// </summary>
    public EntityServiceBuilder<TContext, TEntity, TKey> ReactMany(Func<IReadOnlyList<IEntityChange<TEntity>>, IServiceProvider, CancellationToken, Task> reactFunc)
    {
        Services.AddReactor<TEntity>(p => new EntityBatchReactor<TEntity>((changes, token) => reactFunc(changes, p, token)));
        return this;
    }
    /// <summary>
    /// Reacts together to the committed changes of this entity that <paramref name="canReact"/> selects:
    /// <paramref name="reactFunc"/> is called once per commit with those changes — not at all when it selects none — and
    /// the reaction's own scoped <see cref="IServiceProvider"/>.
    /// </summary>
    public EntityServiceBuilder<TContext, TEntity, TKey> ReactMany(Func<IEntityChange<TEntity>, bool> canReact,
        Func<IReadOnlyList<IEntityChange<TEntity>>, IServiceProvider, CancellationToken, Task> reactFunc)
    {
        Services.AddReactor<TEntity>(p => new EntityBatchReactor<TEntity>((changes, token) => reactFunc(changes, p, token), canReact));
        return this;
    }

    // Preppers
    public EntityServiceBuilder<TContext, TEntity, TKey> AddPrepper<TPrepper>()
        where TPrepper : class, IEntityPrepper<TEntity>
    {
        Services.AddPrepper<TEntity, TPrepper>();
        return this;
    }
    public EntityServiceBuilder<TContext, TEntity, TKey> Prepare(Action<TEntity> prepareFunc)
    {
        Services.AddPrepper(prepareFunc);
        return this;
    }
    public EntityServiceBuilder<TContext, TEntity, TKey> Prepare(Func<TEntity, TContext, Task> prepareFunc)
    {
        Services.AddPrepper(prepareFunc);
        return this;
    }

    // Validators
    /// <summary>
    /// Registers a validator class. It runs after every prepper on <c>Add</c> and <c>Modify</c>, and on <c>Remove</c>;
    /// the errors of every validator in scope reach the client as one 400.
    /// <para>
    /// A validator scoped to an interface or base type (<c>IEntityValidator&lt;IHasTenantId&gt;</c>) is accepted here when
    /// <typeparamref name="TEntity"/> is in its scope, and then checks <b>every</b> entity in that scope, not only this one —
    /// register such a validator once, with <c>options.AddValidator&lt;TValidator&gt;()</c>. A class registered more than
    /// once runs once.
    /// </para>
    /// </summary>
    public EntityServiceBuilder<TContext, TEntity, TKey> AddValidator<TValidator>()
        where TValidator : class, IEntityValidator<TEntity>
    {
        Services.AddValidator<TValidator>();
        return this;
    }
    /// <summary>
    /// Checks every write of this entity: <paramref name="validate"/> receives the context and rejects the write with
    /// <c>ctx.AddError(key, message)</c>. It runs after every prepper on <c>Add</c> and <c>Modify</c>, and on <c>Remove</c>
    /// (<c>ctx.Operation</c> tells them apart).
    /// </summary>
    public EntityServiceBuilder<TContext, TEntity, TKey> Validate(Action<IEntityValidatorContext<TEntity>> validate)
    {
        Services.AddValidator(validate);
        return this;
    }
    /// <inheritdoc cref="Validate(Action{IEntityValidatorContext{TEntity}})"/>
    /// <remarks>An <c>async</c> delegate binds here, and the write awaits it.</remarks>
    public EntityServiceBuilder<TContext, TEntity, TKey> Validate(Func<IEntityValidatorContext<TEntity>, Task> validate)
    {
        Services.AddValidator<TEntity>(validate);
        return this;
    }
    /// <summary>
    /// Checks every write of this entity against the request's <typeparamref name="TContext"/> — e.g. that a referenced row
    /// exists. <paramref name="validate"/> rejects the write with <c>ctx.AddError(key, message)</c>. Global filters
    /// (tenant, owner) do not apply to the context, while on net10.0 its archived filter does, so an archived row is not
    /// found there; check a row-secured reference through <c>IEntityReadService&lt;TEntity, TKey&gt;</c> in a validator
    /// class instead. <paramref name="validate"/> receives the write's cancellation token, to pass to its queries.
    /// </summary>
    public EntityServiceBuilder<TContext, TEntity, TKey> Validate(Func<IEntityValidatorContext<TEntity>, TContext, CancellationToken, Task> validate)
    {
        Services.AddValidator(validate);
        return this;
    }

    // Server-owned fields
    /// <summary>
    /// Declares <paramref name="selector"/> as owned by the server: minted on create when
    /// <paramref name="mintOnCreate"/> is supplied and the property is still unset, restored from the stored
    /// row on update — so a PUT/PATCH that omits it cannot null it or overwrite it. The fluent counterpart of
    /// <see cref="ServerOwnedAttribute"/>, which protects without minting.
    /// <para>
    /// Enforced as a <b>prepper</b>: it guards the <c>IEntityService</c> write path and leaves a
    /// domain/workflow service's raw <c>DbContext</c> write alone. Preppers run in registration order, so a
    /// <c>Prepare()</c> registered after this call can still set the field deliberately.
    /// </para>
    /// </summary>
    /// <param name="selector">The property to protect, e.g. <c>x =&gt; x.Code</c>. Scalars and FKs only.</param>
    /// <param name="mintOnCreate">Mints the value on create when the property is unset. Omit to protect only.</param>
    public EntityServiceBuilder<TContext, TEntity, TKey> ServerOwned<TProp>(Expression<Func<TEntity, TProp>> selector, Func<TEntity, TProp>? mintOnCreate = null)
    {
        // built here, not in the factory: an invalid selector must fail at registration, not at the first write
        var prepper = new ServerOwnedPrepper<TEntity, TProp>(selector, mintOnCreate);
        Services.AddPrepper(_ => prepper);
        return this;
    }

    // Related
    /// <summary>
    /// Registers a <see cref="RelatedCollectionPrepper{TContext,TEntity,TRelated,TKey,TRelatedKey}"/> that automatically
    /// synchronises <paramref name="navigationExpression"/> with the incoming child collection before
    /// <c>SaveChanges()</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>For owned child collections.</b> Use this when the child entities belong exclusively to the
    /// parent (e.g. order lines, invoice line items, join-table rows). Child entities registered with
    /// <c>Related()</c> do <b>not</b> need their own <c>.For&lt;TRelated&gt;()</c> registration.
    /// </para>
    /// <para>
    /// <b>Adding a <c>.For&lt;TRelated&gt;()</c> as well is allowed, but conditional.</b> The two registrations
    /// never conflict in DI — <c>Related()</c> registers only a save-time prepper for <i>this</i> parent, nothing
    /// for <typeparamref name="TRelated"/>. The hazard is at save time, and it depends entirely on what the
    /// parent's input DTO carries:
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    /// <b>Collection absent (<c>null</c>) on the parent DTO — safe.</b> The sync short-circuits and touches no
    /// rows, so the child's own service is the only writer. Combine freely: give the child its own registration
    /// for dedicated read/PATCH endpoints, and keep the collection off the parent's <c>TInputDto</c>.
    /// </description></item>
    /// <item><description>
    /// <b>Collection present on the parent DTO — the parent wins.</b> Its next save re-diffs the collection and
    /// silently reverts (or deletes) rows written through the standalone service. Note an <b>empty list is not
    /// the same as <c>null</c></b>: <c>[]</c> deletes every existing row, while <c>null</c> is a no-op. This
    /// holds even when the navigation was never eager-loaded — the prepper falls back to loading the rows from
    /// the store, so there is no "I didn't include it, so it can't be deleted" safety net.
    /// </description></item>
    /// </list>
    /// <para>
    /// <b>Key-type caveat on deletes.</b> The diff only deletes originals when <i>every</i> incoming item has a
    /// non-null <c>Id</c>. With <c>int</c>/<c>Guid</c> keys that always holds. With a reference key type (e.g.
    /// <c>string</c>), a single new child carrying a null <c>Id</c> silently suppresses <b>all</b> deletions in
    /// that save — so a payload mixing additions and removals may add without removing. An empty list still
    /// deletes everything, since there is no incoming item to trip the check.
    /// </para>
    /// <para>
    /// So the rule is not "never both" — it is <b>one writer per save path</b>. If the parent must send the
    /// collection, don't also write those rows through the child's service; either drop the <c>.For&lt;&gt;()</c>
    /// or drop the <c>Related()</c> and load the navigation with <c>Include()</c> in the query builder.
    /// Startup validation warns about the dual registration because it cannot see your DTO shape.
    /// </para>
    /// </remarks>
    public EntityServiceBuilder<TContext, TEntity, TKey> Related<TRelated, TRelatedKey>(
        Expression<Func<TEntity, ICollection<TRelated>?>> navigationExpression,
        Action<TEntity>? prepareFunc = null,
        Action<RelatedEntityBuilder<TContext, TRelated, TRelatedKey>>? configure = null)
        where TRelated : class, IEntity<TRelatedKey>
    {
        EntityRegistrationLog.TrackRelated(Services, typeof(TContext), typeof(TEntity), typeof(TRelated));
        Services.AddPrepper(p =>
        {
            if (configure != null)
            {
                var relatedBuilder = new RelatedEntityBuilder<TContext, TRelated, TRelatedKey>();
                configure(relatedBuilder);
                var nestedPreppers = relatedBuilder.PrepperFactories.Select(prepperFactory => prepperFactory(p));
                return new RelatedCollectionPrepper<TContext, TEntity, TRelated, TKey, TRelatedKey>(p.GetRequiredService<TContext>(), navigationExpression, NestedPreppers.WithServerOwned(nestedPreppers));
            }
            else
            {
                return new RelatedCollectionPrepper<TContext, TEntity, TRelated, TKey, TRelatedKey>(p.GetRequiredService<TContext>(), navigationExpression, NestedPreppers.WithServerOwned<TRelated>());
            }
        });
        if (prepareFunc != null)
        {
            Prepare(prepareFunc);
        }

        return this;
    }
    /// <summary>
    /// Single-type-argument shortcut for <see cref="Related{TRelated,TRelatedKey}" /> for related entities with an
    /// <see cref="int"/> key. The related key is independent of the parent <typeparamref name="TKey"/>, so a
    /// <c>Guid</c>-keyed parent uses it too.
    /// </summary>
    /// <inheritdoc cref="Related{TRelated,TRelatedKey}" />
    public EntityServiceBuilder<TContext, TEntity, TKey> Related<TRelated>(
        Expression<Func<TEntity, ICollection<TRelated>?>> navigationExpression,
        Action<TEntity>? prepareFunc = null,
        Action<RelatedEntityBuilder<TContext, TRelated, int>>? configure = null)
        where TRelated : class, IEntity<int>
        => Related<TRelated, int>(navigationExpression, prepareFunc, configure);
    /// <summary>
    /// Configures the owned child without a parent prepare function — <c>Related(x =&gt; x.Lines, r =&gt; r.ServerOwned(x =&gt; x.UnitPrice))</c>.
    /// Without this overload the second lambda binds to <c>prepareFunc</c>, typed as the parent.
    /// </summary>
    /// <inheritdoc cref="Related{TRelated,TRelatedKey}" />
    public EntityServiceBuilder<TContext, TEntity, TKey> Related<TRelated>(
        Expression<Func<TEntity, ICollection<TRelated>?>> navigationExpression,
        Action<RelatedEntityBuilder<TContext, TRelated, int>> configure)
        where TRelated : class, IEntity<int>
        => Related<TRelated, int>(navigationExpression, null, configure);
}
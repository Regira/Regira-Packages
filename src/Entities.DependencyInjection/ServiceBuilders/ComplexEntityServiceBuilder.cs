using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.DependencyInjection.Processors;
using Regira.Entities.DependencyInjection.QueryBuilders;
using Regira.Entities.Normalizing.Abstractions;
using Regira.Entities.EFcore.Processing;
using Regira.Entities.Processing.Abstractions;
using Regira.Entities.EFcore.QueryBuilders;
using Regira.Entities.QueryBuilders.Abstractions;
using Regira.Entities.EFcore.Services;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Reactors.Abstractions;
using Regira.Entities.Services;
using Regira.Entities.Services.Abstractions;
using Regira.Entities.Validators.Abstractions;

using System.Linq.Expressions;

namespace Regira.Entities.DependencyInjection.ServiceBuilders;

public class ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes>(
    EntitySearchObjectServiceBuilder<TContext, TEntity, TKey, TSearchObject> builder)
    : EntitySearchObjectServiceBuilder<TContext, TEntity, TKey, TSearchObject>(builder.Options)
    where TContext : DbContext
    where TEntity : class, IEntity<TKey>
    where TSearchObject : class, ISearchObject<TKey>, new()
    where TSortBy : struct, Enum
    where TIncludes : struct, Enum
{
    // Entity service
    /// <inheritdoc cref="EntityServiceBuilder{TContext, TEntity, TKey}.AddDefaultService()"/>
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> AddDefaultService()
    {
        RegisterDefaultService(typeof(EntityRepository<TEntity, TKey, TSearchObject, TSortBy, TIncludes>));
        return this;
    }

    /// <summary>
    /// Adds <typeparamref name="TService"/> implementation for
    /// <list type="bullet">
    ///     <item><see cref="IEntityService{TEntity, TKey, TSearchObject, TSortBy, TIncludes}"/></item>
    /// </list>
    /// </summary>
    /// <typeparam name="TService"></typeparam>
    /// <returns></returns>
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> UseEntityService<TService>()
        where TService : class, IEntityService<TEntity, TKey, TSearchObject, TSortBy, TIncludes>
    {
        RegisterAs(typeof(TService), null, EntityServiceFamily);
        return this;
    }
    /// <summary>
    /// Adds an implementation for
    /// <list type="bullet">
    ///     <item><see cref="IEntityService{TEntity, TKey, TSearchObject, TSortBy, TIncludes}"/></item>
    /// </list>
    /// </summary>
    /// <returns></returns>
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> UseEntityService<TImplementation>(Func<IServiceProvider, TImplementation> factory)
        where TImplementation : class, IEntityService<TEntity, TKey, TSearchObject, TSortBy, TIncludes>
    {
        RegisterAs(typeof(TImplementation), p => factory(p), EntityServiceFamily);
        return this;
    }

    // Entity Repository
    protected internal new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> HasRepositoryInner<TService>()
        where TService : class, IEntityRepository<TEntity, TKey, TSearchObject, TSortBy, TIncludes>, IEntityRepository<TEntity, TKey>
    {
        RegisterAs(typeof(TService), null, RepositoryFamily);
        return this;
    }
    protected internal new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> HasRepositoryInner<TImplementation>(Func<IServiceProvider, TImplementation> factory)
        where TImplementation : class, IEntityRepository<TEntity, TKey, TSearchObject, TSortBy, TIncludes>, IEntityRepository<TEntity, TKey>
    {
        RegisterAs(typeof(TImplementation), p => factory(p), RepositoryFamily);
        return this;
    }
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> HasRepository<TService>()
        where TService : class, IEntityRepository<TEntity, TKey, TSearchObject, TSortBy, TIncludes>, IEntityRepository<TEntity, TKey>
    {
        RegisterAs(typeof(TService), null, RepositoryFamily, EntityServiceFamily);
        return this;
    }
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> HasRepository<TImplementation>(Func<IServiceProvider, TImplementation> factory)
        where TImplementation : class, IEntityRepository<TEntity, TKey, TSearchObject, TSortBy, TIncludes>, IEntityRepository<TEntity, TKey>
    {
        RegisterAs(typeof(TImplementation), p => factory(p), RepositoryFamily, EntityServiceFamily);
        return this;
    }

    // Entity Manager
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> HasManager<TService>()
        where TService : class, IEntityManager<TEntity, TKey, TSearchObject, TSortBy, TIncludes>
    {
        RegisterAs(typeof(TService), null, ManagerFamily, EntityServiceFamily);
        return this;
    }
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> HasManager<TImplementation>(Func<IServiceProvider, TImplementation> factory)
        where TImplementation : class, IEntityManager<TEntity, TKey, TSearchObject, TSortBy, TIncludes>
    {
        RegisterAs(typeof(TImplementation), p => factory(p), ManagerFamily, EntityServiceFamily);
        return this;
    }

    // EntityNormalizers
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> AddNormalizer<TNormalizer>()
        where TNormalizer : class, IEntityNormalizer<TEntity>
    {
        base.AddNormalizer<TNormalizer>();
        return this;
    }

    // Read Service
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> UseReadService<TService>()
        where TService : class, IEntityReadService<TEntity, TKey, TSearchObject, TSortBy, TIncludes>
    {
        RegisterAs(typeof(TService), null, ReadServiceFamily);
        return this;
    }

    /* Reading */

    // Query Builders
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> AddDefaultQueryBuilder()
    {
        Services.AddDefaultQueryBuilder<TEntity, TKey, TSearchObject, TSortBy, TIncludes>();
        return this;
    }
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> UseQueryBuilder<TImplementation>()
        where TImplementation : class, IQueryBuilder<TEntity, TKey, TSearchObject, TSortBy, TIncludes>
    {
        Services.UseQueryBuilder<TEntity, TKey, TSearchObject, TSortBy, TIncludes, TImplementation>();
        return this;
    }
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> UseQueryBuilder<TQueryBuilder>(Func<IServiceProvider, TQueryBuilder> factory)
        where TQueryBuilder : class, IQueryBuilder<TEntity, TKey, TSearchObject, TSortBy, TIncludes>
    {
        Services.UseQueryBuilder<TEntity, TKey, TSearchObject, TSortBy, TIncludes, TQueryBuilder>(factory);
        return this;
    }

    // Query Filters
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> AddFilter<TImplementation>()
        where TImplementation : class, IFilteredQueryBuilder<TEntity, TKey, TSearchObject>
    {
        Services.AddFilter<TEntity, TKey, TSearchObject, TImplementation>();
        return this;
    }
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> AddFilter<TImplementation>(Func<IServiceProvider, TImplementation> factory)
        where TImplementation : class, IFilteredQueryBuilder<TEntity, TKey, TSearchObject>
    {
        Services.AddFilter<TEntity, TKey, TSearchObject, TImplementation>(factory);
        return this;
    }
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> Filter(Func<IQueryable<TEntity>, TSearchObject?, IQueryable<TEntity>> filterFunc)
    {
        AddFilter(_ => new EntityQueryFilter<TEntity, TKey, TSearchObject>(filterFunc));
        return this;
    }

    // SortBy
    public ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> AddSortBy<TImplementation>()
        where TImplementation : class, ISortedQueryBuilder<TEntity, TKey, TSortBy>
    {
        Services.AddTransient<ISortedQueryBuilder<TEntity, TKey, TSortBy>, TImplementation>();
        return this;
    }
    public ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> AddSortBy<TImplementation>(Func<IServiceProvider, TImplementation> factory)
        where TImplementation : class, ISortedQueryBuilder<TEntity, TKey, TSortBy>
    {
        Services.AddTransient<ISortedQueryBuilder<TEntity, TKey, TSortBy>>(factory);
        return this;
    }
    public ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> SortBy(Func<IQueryable<TEntity>, TSortBy?, IQueryable<TEntity>> sortByFunc)
    {
        Services.AddTransient<ISortedQueryBuilder<TEntity, TKey, TSortBy>>(_ => new SortedQueryBuilder<TEntity, TKey, TSortBy>(sortByFunc));
        return this;
    }

    // Includes
    public ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> AddIncludes<TImplementation>()
        where TImplementation : class, IIncludableQueryBuilder<TEntity, TKey, TIncludes>
    {
        Services.AddTransient<IIncludableQueryBuilder<TEntity, TKey, TIncludes>, TImplementation>();
        return this;
    }
    public ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> AddIncludes<TImplementation>(Func<IServiceProvider, TImplementation> factory)
        where TImplementation : class, IIncludableQueryBuilder<TEntity, TKey, TIncludes>
    {
        Services.AddTransient<IIncludableQueryBuilder<TEntity, TKey, TIncludes>>(factory);
        return this;
    }
    public ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> Includes(Func<IQueryable<TEntity>, TIncludes?, IQueryable<TEntity>> addIncludes)
    {
        Services.AddTransient<IIncludableQueryBuilder<TEntity, TKey, TIncludes>>(_ => new IncludableQueryBuilder<TEntity, TKey, TIncludes>(addIncludes));
        return this;
    }

    // Read behavior
    /// <summary>
    /// Overrides the read-path behavior for this entity, naming the related data the save endpoints re-fetch for the
    /// response: <paramref name="includes"/>, plus what <c>Includes()</c> loads without a flag. Processors run on that row
    /// and receive these flags; <c>0</c> re-fetches it without flagged includes.
    /// <para>
    /// The row is read through the service's <c>List</c>, so an override of <c>Details</c> does not run for it. A service
    /// without <typeparamref name="TIncludes"/> is asked for <c>Details</c> instead.
    /// </para>
    /// When called it fully defines this entity's read behavior, as the overload without includes does: the last call counts.
    /// </summary>
    /// <exception cref="ArgumentException"><see cref="RefetchAfterSave.Never"/>, which re-fetches nothing to include in.</exception>
    public ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> SetReadBehavior(RefetchAfterSave refetchAfterSave, TIncludes includes)
    {
        if (refetchAfterSave == RefetchAfterSave.Never)
        {
            throw new ArgumentException($"{nameof(RefetchAfterSave)}.{nameof(RefetchAfterSave.Never)} re-fetches nothing, so it takes no includes.", nameof(refetchAfterSave));
        }

        Services.AddSingleton(new EntityReadOptions<TEntity>
        {
            RefetchAfterSave = refetchAfterSave,
            // archived-inclusive, as the re-fetch via Details: a row that stays or becomes archived is answered too
            Refetch = (service, item, token) => service is IEntityReadService<TEntity, TKey, TSearchObject, TSortBy, TIncludes> readService
                ? readService.FetchRow(item.Id, includes, ArchivedFilter.Included, token)
                : ((IEntityReadService<TEntity, TKey>)service).Details(item.Id, ArchivedFilter.Included, token)
        });
        return this;
    }

    // Server-owned fields
    /// <inheritdoc cref="EntityServiceBuilder{TContext,TEntity,TKey}.ServerOwned{TProp}" />
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> ServerOwned<TProp>(Expression<Func<TEntity, TProp>> selector, Func<TEntity, TProp>? mintOnCreate = null)
    {
        base.ServerOwned(selector, mintOnCreate);
        return this;
    }

    // Validators
    /// <inheritdoc cref="EntityServiceBuilder{TContext,TEntity,TKey}.AddValidator{TValidator}" />
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> AddValidator<TValidator>()
        where TValidator : class, IEntityValidator<TEntity>
    {
        base.AddValidator<TValidator>();
        return this;
    }
    /// <inheritdoc cref="EntityServiceBuilder{TContext,TEntity,TKey}.Validate(Action{IEntityValidatorContext{TEntity}})" />
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> Validate(Action<IEntityValidatorContext<TEntity>> validate)
    {
        base.Validate(validate);
        return this;
    }
    /// <inheritdoc cref="EntityServiceBuilder{TContext,TEntity,TKey}.Validate(Func{IEntityValidatorContext{TEntity},Task})" />
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> Validate(Func<IEntityValidatorContext<TEntity>, Task> validate)
    {
        base.Validate(validate);
        return this;
    }
    /// <inheritdoc cref="EntityServiceBuilder{TContext,TEntity,TKey}.Validate(Func{IEntityValidatorContext{TEntity},TContext,CancellationToken,Task})" />
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> Validate(Func<IEntityValidatorContext<TEntity>, TContext, CancellationToken, Task> validate)
    {
        base.Validate(validate);
        return this;
    }

    // Reactors
    /// <inheritdoc cref="EntityServiceBuilder{TContext,TEntity,TKey}.AddReactor{TReactor}" />
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> AddReactor<TReactor>()
        where TReactor : class, IEntityReactor<TEntity>
    {
        base.AddReactor<TReactor>();
        return this;
    }
    /// <inheritdoc cref="EntityServiceBuilder{TContext,TEntity,TKey}.React(Func{IEntityChange{TEntity},IServiceProvider,CancellationToken,Task})" />
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> React(Func<IEntityChange<TEntity>, IServiceProvider, CancellationToken, Task> reactFunc)
    {
        base.React(reactFunc);
        return this;
    }
    /// <inheritdoc cref="EntityServiceBuilder{TContext,TEntity,TKey}.React(Func{IEntityChange{TEntity},bool},Func{IEntityChange{TEntity},IServiceProvider,CancellationToken,Task})" />
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> React(Func<IEntityChange<TEntity>, bool> canReact,
        Func<IEntityChange<TEntity>, IServiceProvider, CancellationToken, Task> reactFunc)
    {
        base.React(canReact, reactFunc);
        return this;
    }
    /// <inheritdoc cref="EntityServiceBuilder{TContext,TEntity,TKey}.React{TProp}(Expression{Func{TEntity,TProp}},TProp,Func{IEntityChange{TEntity},IServiceProvider,CancellationToken,Task})" />
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> React<TProp>(Expression<Func<TEntity, TProp>> property, TProp value,
        Func<IEntityChange<TEntity>, IServiceProvider, CancellationToken, Task> reactFunc)
    {
        base.React(property, value, reactFunc);
        return this;
    }
    /// <inheritdoc cref="EntityServiceBuilder{TContext,TEntity,TKey}.ReactMany(Func{IReadOnlyList{IEntityChange{TEntity}},IServiceProvider,CancellationToken,Task})" />
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> ReactMany(Func<IReadOnlyList<IEntityChange<TEntity>>, IServiceProvider, CancellationToken, Task> reactFunc)
    {
        base.ReactMany(reactFunc);
        return this;
    }
    /// <inheritdoc cref="EntityServiceBuilder{TContext,TEntity,TKey}.ReactMany(Func{IEntityChange{TEntity},bool},Func{IReadOnlyList{IEntityChange{TEntity}},IServiceProvider,CancellationToken,Task})" />
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> ReactMany(Func<IEntityChange<TEntity>, bool> canReact,
        Func<IReadOnlyList<IEntityChange<TEntity>>, IServiceProvider, CancellationToken, Task> reactFunc)
    {
        base.ReactMany(canReact, reactFunc);
        return this;
    }

    // Related
    /// <inheritdoc cref="EntityServiceBuilder{TContext,TEntity,TKey}.Related{TRelated}(Expression{Func{TEntity,ICollection{TRelated}}},Action{TEntity},Action{RelatedEntityBuilder{TContext,TRelated,int}})" />
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> Related<TRelated>(
        Expression<Func<TEntity, ICollection<TRelated>?>> navigationExpression,
        Action<TEntity>? prepareFunc = null,
        Action<RelatedEntityBuilder<TContext, TRelated, int>>? configure = null)
        where TRelated : class, IEntity<int>
    {
        Related<TRelated, int>(navigationExpression, prepareFunc, configure);

        return this;
    }
    /// <inheritdoc cref="EntityServiceBuilder{TContext,TEntity,TKey}.Related{TRelated}(Expression{Func{TEntity,ICollection{TRelated}}},Action{RelatedEntityBuilder{TContext,TRelated,int}})" />
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> Related<TRelated>(
        Expression<Func<TEntity, ICollection<TRelated>?>> navigationExpression,
        Action<RelatedEntityBuilder<TContext, TRelated, int>> configure)
        where TRelated : class, IEntity<int>
    {
        Related<TRelated, int>(navigationExpression, null, configure);

        return this;
    }

    // Entity Processor
    public ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> Process(Func<IList<TEntity>, TIncludes?, Task> process)
    {
        Services.AddProcessor<TEntity, TIncludes, EntityProcessor<TEntity, TIncludes>>(_ => new EntityProcessor<TEntity, TIncludes>(process));
        return this;
    }
    public ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> Process(Action<TEntity, TIncludes?> process)
    {
        Services.AddProcessor<TEntity, TIncludes, EntityProcessor<TEntity, TIncludes>>(_ => new EntityProcessor<TEntity, TIncludes>((items, includes) =>
        {
            foreach (var item in items)
            {
                process(item, includes);
            }
            return Task.CompletedTask;
        }));

        return this;
    }
    public new ComplexEntityServiceBuilder<TContext, TEntity, TKey, TSearchObject, TSortBy, TIncludes> AddProcessor<TImplementation>()
        where TImplementation : class, IEntityProcessor<TEntity, TIncludes>
    {
        Services.AddTransient<IEntityProcessor<TEntity, TIncludes>, TImplementation>();
        return this;
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Regira.Entities.DependencyInjection.Licensing;
using Regira.Entities.DependencyInjection.ServiceCollections;
using Regira.Entities.DependencyInjection.ServiceCollections.Abstractions;
using Regira.Entities.DependencyInjection.ServiceCollections.Models;
using Regira.Entities.DependencyInjection.Validation;
using Regira.Entities.Models;

namespace Regira.Entities.DependencyInjection.Extensions;

public static class ServiceCollectionExtensions
{
    public static EntityServiceCollectionOptions UseEntities(this IServiceCollection services, Action<EntityServiceCollectionOptions>? configure = null)
    {
        var options = new EntityServiceCollectionOptions(services);
        configure?.Invoke(options);
        services.TryAddSingleton(services);
        // For<>() counts each registered entity type; the tally and the license line are logged at host start
        services.RegisterLicenseStartupLogger();
        services.RegisterLastConfigured(options.PageSizeConfigured, new EntityListOptions { DefaultPageSize = options.DefaultPageSize, MaxPageSize = options.MaxPageSize });
        services.RegisterQueryOptions(options);
        services.RegisterLastConfigured(options.ReadBehaviorConfigured, new EntityReadOptions { RefetchAfterSave = options.RefetchAfterSave });
        services.RegisterStartupValidation(options);
        services.RegisterEntityMediator();
        return options;
    }

    public static EntityServiceCollection<TContext> UseEntities<TContext>(this IServiceCollection services, Action<EntityServiceCollectionOptions>? configure = null)
        where TContext : DbContext
    {
        var options = services.UseEntities(configure);
        services.WireDbContextDefaults<TContext>(options);
        return new EntityServiceCollection<TContext>(options);
    }

    /// <summary>
    /// Registers the entity operations — the sender the controllers, jobs and a consumer's own endpoints send requests
    /// through. They live in Regira.Entities.Mediator, which references this package, so they are bound late, as the
    /// controller validator is: every host that calls <c>UseEntities()</c> gets them without another call, and the call
    /// no-ops where that package is absent.
    /// </summary>
    private static void RegisterEntityMediator(this IServiceCollection services)
    {
        var registration = Type.GetType(
            "Regira.Entities.Mediator.DependencyInjection.EntityMediatorServiceCollectionExtensions, Regira.Entities.Mediator", throwOnError: false);
        registration?.GetMethod("AddEntityMediator", [typeof(IServiceCollection)])?.Invoke(null, [services]);
    }

    /// <summary>
    /// Records the selected DbContext plumbing for <typeparamref name="TContext"/>
    /// (see <see cref="EntityServiceCollectionOptions.DbContextWiring"/> — everything with <c>UseDefaults()</c>,
    /// à la carte via <c>WireDbContext(...)</c>) and registers the open-generic
    /// <see cref="EntityDbContextOptionsConfiguration{TContext}"/> that applies it at options-build time,
    /// so the app's <c>AddDbContext</c> only needs the provider. The assignability match in
    /// <see cref="DbContextWiringRegistry"/> also covers concrete contexts registered through an abstract base
    /// (<c>UseEntities&lt;AppContextBase&gt;()</c> + <c>AddDbContext&lt;SqlServerAppContext&gt;()</c>),
    /// independent of call order. Wiring is idempotent, so repeated <c>UseEntities()</c> calls
    /// (or standalone DAL extensions) never double-configure.
    /// </summary>
    private static void WireDbContextDefaults<TContext>(this IServiceCollection services, EntityServiceCollectionOptions options)
        where TContext : DbContext
    {
        DbContextWiringRegistry.For(services).Add(typeof(TContext), options.DbContextWiring);
        services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(IDbContextOptionsConfiguration<>), typeof(EntityDbContextOptionsConfiguration<>)));
    }

    /// <summary>
    /// Registers the per-collection <see cref="EntityLicenseValidator"/> as a singleton and the
    /// <see cref="EntityLicenseStartupLogger"/> hosted service so the registration tally and the license line are
    /// logged exactly once at host start. <c>TryAdd*</c> keeps repeated <c>UseEntities()</c> calls from double-logging.
    /// </summary>
    private static void RegisterLicenseStartupLogger(this IServiceCollection services)
    {
        services.TryAddSingleton(EntityLicenseValidator.For(services));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, EntityLicenseStartupLogger>());
    }

    /// <summary>
    /// Registers an app-wide options instance — paging (<see cref="EntityListOptions"/>), query and read behavior,
    /// validation. Across multiple <c>UseEntities()</c> calls the last call that explicitly configured it wins (so a
    /// later <c>SetPageSize()</c> opt-out is not swallowed by an earlier registration); a call that never touched it
    /// only seeds a default when none exists yet, and never overwrites an existing one.
    /// </summary>
    /// <summary>
    /// Registers the one <see cref="EntityQueryOptions"/>: this call sets only what it configured, on top of what earlier
    /// calls registered, so a call that sets the sort limit keeps an earlier archived default and the reverse.
    /// </summary>
    private static void RegisterQueryOptions(this IServiceCollection services, EntityServiceCollectionOptions options)
    {
        var earlier = services.LastOrDefault(d => d.ServiceType == typeof(EntityQueryOptions) && !d.IsKeyedService)?.ImplementationInstance as EntityQueryOptions;
        if (!options.QueryBehaviorConfigured)
        {
            services.TryAddSingleton(new EntityQueryOptions());
            return;
        }
        var queryOptions = new EntityQueryOptions
        {
            DefaultArchivedFilter = options.ArchivedFilterConfigured ? options.DefaultArchivedFilter : earlier?.DefaultArchivedFilter ?? default,
            MaxSortValues = options.SortLimitConfigured ? options.MaxSortValues : earlier?.MaxSortValues ?? EntityQueryOptions.DefaultMaxSortValues
        };
        services.RemoveAll<EntityQueryOptions>();
        services.AddSingleton(queryOptions);
    }

    private static void RegisterLastConfigured<TOptions>(this IServiceCollection services, bool configured, TOptions instance)
        where TOptions : class
    {
        if (configured)
        {
            services.RemoveAll<TOptions>();
            services.AddSingleton(instance);
        }
        else
        {
            services.TryAddSingleton(instance);
        }
    }

    /// <summary>
    /// Registers the startup validation of entity registrations: the hosted service, the built-in
    /// validators (interceptor wiring, ignored <c>?q=</c> input, competing write authorities, out-of-scope
    /// global filters, missing archived query filter, archivable reference data behind a required FK,
    /// attachments owners whose input DTO cannot carry the collection, unenforceable <c>[ServerOwned]</c>
    /// declarations, attachment navigations not mapped to the link's <c>ObjectId</c>, concurrency tokens a client cannot
    /// round-trip, entity validators no entity is in scope of, write paths that cannot run their entity's
    /// validators, entities a <c>UseRepository()</c> type of their shape is missing for) and the <see cref="EntityValidationOptions"/>.
    /// Runs in Development by default; see <see cref="EntityServiceCollectionOptions.ConfigureValidation"/>.
    /// </summary>
    private static void RegisterStartupValidation(this IServiceCollection services, EntityServiceCollectionOptions options)
    {
        EntityRegistrationLog.For(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, EntityValidationStartupService>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, InterceptorWiringValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, QSearchValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, WriteAuthorityValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, GlobalFilterScopeValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, IdFilterValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, ArchivedQueryFilterValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, ArchivableReferenceDataValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, AttachmentsInputDtoValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, AttachmentForeignKeyValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, ServerOwnedValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, ConcurrencyTokenValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, EntityValidatorWiringValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, RepositoryShapeValidator>());

        // The web checks live in Regira.Entities.Web (they need MVC and routing types), which this project cannot
        // reference — bind them late so validation is enabled by UseEntities() itself rather than by an unrelated
        // JSON-options call: the controller and mapped-endpoint checks, and the DTO shapes they bind, without which
        // the DTO checks (concurrency token, attachments collection) see only UseMapping registrations. No-ops for
        // apps that don't reference the web package.
        Type.GetType("Regira.Entities.Web.Validation.EntityControllerValidationExtensions, Regira.Entities.Web", throwOnError: false)?
            .GetMethod("ValidateEntityControllers", [typeof(IServiceCollection)])?
            .Invoke(null, [services]);

        services.RegisterLastConfigured(options.ValidationConfigured, options.Validation);
    }

    public static IServiceCollection GetServices<TContext>(this IEntityServiceCollection<TContext> entityServiceCollection)
        where TContext : DbContext
    {
        return entityServiceCollection.Services;
    }
}
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Regira.Entities.DependencyInjection.ServiceCollections.Models;
using Regira.Entities.DependencyInjection.Validation;
using Regira.Entities.Mapping.Abstractions;

namespace Regira.Entities.DependencyInjection.Mapping;

public static class ServiceCollectionMappingExtensions
{
    public class MappingConfigurator(EntityServiceCollectionOptions options)
    {
        public void SetMapConfigurator(Func<IServiceCollection, IEntityMapConfigurator> factory)
        {
            options.EntityMapConfiguratorFactory = factory;
        }
        public void SetMapper(Func<IServiceProvider, IEntityMapper> factory)
        {
            options.Services.AddTransient(factory);
        }
        public void SetMapper<TEntityMapper>()
            where TEntityMapper : class, IEntityMapper
        {
            options.Services.AddTransient<IEntityMapper, TEntityMapper>();
        }
    }

    public static EntityServiceCollectionOptions AddMapping(this EntityServiceCollectionOptions options, Action<MappingConfigurator> configure)
    {
        configure.Invoke(new MappingConfigurator(options));

        return options;
    }
    public static EntityServiceCollectionOptions AddMapping<TEntityMapper>(this EntityServiceCollectionOptions options,
        Func<IServiceCollection, IEntityMapConfigurator> configFactory)
        where TEntityMapper : class, IEntityMapper
        => AddMapping(options, c =>
        {
            c.SetMapConfigurator(configFactory);
            c.SetMapper<TEntityMapper>();
        });

    /// <summary>
    /// Maps with the app's own code and no mapping engine: each entity passes its maps to
    /// <c>e.UseMapping&lt;TDto, TInputDto&gt;(toDto, toEntity)</c>, and nothing maps by convention. Startup validation
    /// reports a declared DTO pair without a map. The <c>int</c>-keyed attachment DTOs are mapped by the library.
    /// Several <c>UseEntities()</c> calls share one set of maps.
    /// </summary>
    public static EntityServiceCollectionOptions UseManualMapping(this EntityServiceCollectionOptions options)
    {
        var maps = (EntityMapRegistry?)options.Services
            .FirstOrDefault(d => d.ServiceType == typeof(EntityMapRegistry))?.ImplementationInstance;
        if (maps == null)
        {
            maps = new EntityMapRegistry();
            options.Services.AddSingleton(maps);
            options.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, ManualMappingValidator>());
        }

        return options.AddMapping<ManualEntityMapper>(_ => maps);
    }

    internal static EntityMapRegistry GetManualMaps(this EntityServiceCollectionOptions options)
        => options.EntityMapConfiguratorFactory?.Invoke(options.Services) as EntityMapRegistry
           ?? throw new InvalidOperationException(
               "A map passed to UseMapping(toDto, toEntity) or AddMapping(map) needs UseEntities(o => o.UseManualMapping()), called before the entity is configured. " +
               "A mapping engine takes its rules in its own configuration, e.g. o.UseMapsterMapping(config => ...).");


    // AfterMappers
    public static EntityServiceCollectionOptions AddAfterMapper<TAfterMapper>(this EntityServiceCollectionOptions options)
        where TAfterMapper : class, IEntityAfterMapper
    {
        options.Services.AddTransient<IEntityAfterMapper, TAfterMapper>();
        return options;
    }
    public static EntityServiceCollectionOptions AfterMap<TSource, TTarget>(this EntityServiceCollectionOptions options, Action<TSource, TTarget> afterMapAction)
    {
        options.Services.AddTransient<IEntityAfterMapper>(p => new EntityAfterMapper<TSource, TTarget>(afterMapAction));
        return options;
    }
    public static EntityServiceCollectionOptions AfterMap<TSource, TTarget>(this EntityServiceCollectionOptions options, Func<IServiceProvider, Action<TSource, TTarget>> afterMapAction)
    {
        options.Services.AddTransient<IEntityAfterMapper>(p => new EntityAfterMapper<TSource, TTarget>(afterMapAction(p)));
        return options;
    }
}
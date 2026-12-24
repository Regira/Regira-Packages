#if NETCOREAPP3_1_OR_GREATER
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Regira.Entities.DependencyInjection.ServiceCollections.Models;
using Regira.Entities.DependencyInjection.Validation;
using Regira.Entities.Web.Endpoints;

namespace Regira.Entities.Web.Validation;

public static class EntityControllerValidationExtensions
{
    /// <summary>
    /// Registers the startup check that every <c>EntityControllerBase&lt;...&gt;</c> subclass has matching
    /// <c>For&lt;&gt;()</c> registrations (see <see cref="ControllerRegistrationValidator"/>), and hands the
    /// controllers' DTOs to the checks that judge DTOs (<see cref="ControllerDtoShapeSource"/>) — and the same for the
    /// mapped entity endpoints (<c>MapEntityEndpoints()</c>): what they mapped, their DTOs and attachment downloads without
    /// <c>UseAttachmentUris()</c>. It also warns for a handler override registered for a type list neither surface sends
    /// (<see cref="EntityRequestHandlerValidator"/>), for an entity served as its own DTO (<see cref="EntityAsDtoValidator"/>),
    /// for an <c>AttachmentControllerBase</c> subclass that supplies no access rule, so it refuses every request (<see cref="AttachmentAccessValidator"/>),
    /// and for an input DTO member a <c>PATCH</c> clears when the client leaves it out (<see cref="PatchInputDtoValidator"/>).
    /// Also registered automatically by <c>UseEntities()</c>.
    /// Runs in Development by default.
    /// </summary>
    public static EntityServiceCollectionOptions ValidateEntityControllers(this EntityServiceCollectionOptions options)
    {
        options.Services.ValidateEntityControllers();
        return options;
    }

    /// <inheritdoc cref="ValidateEntityControllers(EntityServiceCollectionOptions)"/>
    public static IServiceCollection ValidateEntityControllers(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, ControllerRegistrationValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityDtoShapeSource, ControllerDtoShapeSource>());
        // what MapEntityEndpoints() maps is recorded here, at startup, for the checks below
        services.TryAddSingleton<EntityEndpointRegistry>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, EntityEndpointValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityDtoShapeSource, EntityEndpointDtoShapeSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, EntityRequestHandlerValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, EntityAsDtoValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, AttachmentAccessValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityRegistrationValidator, PatchInputDtoValidator>());
        return services;
    }
}
#endif

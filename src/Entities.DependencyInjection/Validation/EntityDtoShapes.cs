using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.DependencyInjection.Mapping;

namespace Regira.Entities.DependencyInjection.Validation;

/// <summary>
/// The DTO shapes the write path binds, per entity, as the DTO checks judge them: the entity's last
/// <c>UseMapping&lt;TDto, TInputDto&gt;()</c> registration when it has one (UseMapping appends a registration per call
/// and DI resolves the last), otherwise every distinct shape an <see cref="IEntityDtoShapeSource"/> declares — the
/// entity controllers' generic arguments. An entity with neither is its own input DTO: an empty list. A source that
/// throws fails the check reading the shapes, which the validation run reports.
/// </summary>
internal sealed class EntityDtoShapes
{
    private readonly EntityMappingRegistration[] _mappings;
    private readonly EntityMappingRegistration[] _declared;
    private readonly EntityMappingRegistration[] _declaredAttachments;

    public EntityDtoShapes(EntityValidationContext context)
    {
        _mappings = context.Services
            .Where(d => d.ServiceType == typeof(EntityMappingRegistration))
            .Select(d => d.ImplementationInstance)
            .OfType<EntityMappingRegistration>()
            .ToArray();
        var sources = context.Provider.GetServices<IEntityDtoShapeSource>().ToArray();
        _declared = sources.SelectMany(source => source.GetDtoShapes()).ToArray();
        _declaredAttachments = sources.SelectMany(source => source.GetAttachmentDtoShapes()).ToArray();
    }

    /// <summary>Every shape a request can map: each entity's last registration and every declared shape beside it, attachment routes included.</summary>
    public IEnumerable<EntityMappingRegistration> All
        => _mappings.GroupBy(m => m.EntityType).Select(g => g.Last()).Concat(_declared).Concat(_declaredAttachments).Distinct();

    public IReadOnlyList<EntityMappingRegistration> For(Type entityType)
    {
        var mapping = _mappings.LastOrDefault(m => m.EntityType == entityType);
        return mapping != null
            ? [mapping]
            : _declared.Where(s => s.EntityType == entityType).Distinct().ToArray();
    }
}

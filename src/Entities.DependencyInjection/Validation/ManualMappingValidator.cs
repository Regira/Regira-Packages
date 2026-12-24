using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.DependencyInjection.Mapping;
using Regira.Entities.Mapping.Abstractions;
using Regira.Entities.Mapping.Models;

namespace Regira.Entities.DependencyInjection.Validation;

/// <summary>
/// Reports every DTO pair the app declares (a <c>UseMapping</c> call, an entity controller, a mapped endpoint) that
/// <c>UseManualMapping()</c> has no map for: the first request would throw. It also reports maps that never run because a
/// later registration put another mapper in place. Registered by <c>UseManualMapping()</c>.
/// </summary>
internal sealed class ManualMappingValidator(EntityMapRegistry maps) : IEntityRegistrationValidator
{
    public IEnumerable<EntityValidationIssue> Validate(EntityValidationContext context)
    {
        // the last registered mapper runs, for every entity. A decorator replaces the registration, so it is not a second mapper
        var mappers = context.Services.Where(d => d.ServiceType == typeof(IEntityMapper) && !d.IsKeyedService).ToArray();
        if (mappers.LastOrDefault()?.ImplementationType != typeof(ManualEntityMapper))
        {
            if (maps.HasMaps && mappers.Any(d => d.ImplementationType == typeof(ManualEntityMapper)))
            {
                yield return new EntityValidationIssue(EntityValidationSeverity.Error,
                    "The maps passed under UseManualMapping() never run: another mapper is registered after it, and an app has one mapper for all its entities. " +
                    "ACTION: call UseManualMapping() in every UseEntities() and pass maps for every entity with DTOs, or keep the other mapper only.");
            }
            yield break;
        }

        var shapes = new EntityDtoShapes(context);
        var missing = shapes.Registered.Where(shape => !IsUnmappedDefault(shape))
            .Concat(shapes.Served)
            .SelectMany(shape => new[] { (Source: shape.EntityType, Target: shape.DtoType), (Source: shape.InputDtoType, Target: shape.EntityType) })
            .Distinct()
            // the mapper passes a source on that already is the target type
            .Where(pair => !pair.Target.IsAssignableFrom(pair.Source) && maps.Find(pair.Source, pair.Target) == null)
            .Select(pair => $"{pair.Source.Name} → {pair.Target.Name}")
            .ToArray();
        if (missing.Length > 0)
        {
            yield return new EntityValidationIssue(EntityValidationSeverity.Error,
                $"UseManualMapping() has no map for: {string.Join(", ", missing)}. Nothing maps by convention, so a request that needs one fails. " +
                "ACTION: pass both maps to e.UseMapping<TDto, TInputDto>(toDto, toEntity) in the entity's For<>() registration, " +
                "or a single one to e.AddMapping<TSource, TTarget>(map); an attachment link takes its maps in e.HasAttachments(x => x.Attachments, a => a.UseMapping(toDto, toEntity)).");
        }
    }

    // HasAttachments() registers the default DTOs for every link type, one the library cannot map included; such a pair
    // is needed only where a controller serves it
    private static bool IsUnmappedDefault(EntityMappingRegistration shape)
        => shape.DtoType == typeof(EntityAttachmentDto) && shape.InputDtoType == typeof(EntityAttachmentInputDto) && !EntityMapRegistry.IsLink(shape.EntityType);
}

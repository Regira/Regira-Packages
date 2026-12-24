using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.DependencyInjection.Mapping;
using Regira.Entities.Mapping.Abstractions;

namespace Regira.Entities.DependencyInjection.Validation;

/// <summary>
/// Reports every DTO pair the app declares (a <c>UseMapping</c> call, an entity controller, a mapped endpoint) that
/// <c>UseManualMapping()</c> has no map for: the first request would throw. Registered by <c>UseManualMapping()</c>.
/// </summary>
internal sealed class ManualMappingValidator(EntityMapRegistry maps) : IEntityRegistrationValidator
{
    public IEnumerable<EntityValidationIssue> Validate(EntityValidationContext context)
    {
        // another UseEntities() call can have put its own engine in place: the last registered mapper runs
        if (context.Provider.GetService<IEntityMapper>() is not ManualEntityMapper)
        {
            yield break;
        }

        var missing = new EntityDtoShapes(context).All
            .SelectMany(shape => new[] { (Source: shape.EntityType, Target: shape.DtoType), (Source: shape.InputDtoType, Target: shape.EntityType) })
            .Distinct()
            .Where(pair => pair.Source != pair.Target && maps.Find(pair.Source, pair.Target) == null)
            .Select(pair => $"{pair.Source.Name} → {pair.Target.Name}")
            .ToArray();
        if (missing.Length > 0)
        {
            yield return new EntityValidationIssue(EntityValidationSeverity.Error,
                $"UseManualMapping() has no map for: {string.Join(", ", missing)}. Nothing maps by convention, so a request that needs one fails. " +
                "ACTION: pass both maps to e.UseMapping<TDto, TInputDto>(toDto, toEntity) in the entity's For<>() registration, " +
                "or a single one to e.AddMapping<TSource, TTarget>(map).");
        }
    }
}

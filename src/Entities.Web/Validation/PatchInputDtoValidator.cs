#if NETCOREAPP3_1_OR_GREATER
using System.Reflection;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.DependencyInjection.Mapping;
using Regira.Entities.DependencyInjection.Validation;
using Regira.Entities.Web.Endpoints;

namespace Regira.Entities.Web.Validation;

/// <summary>
/// Warns for an input DTO member a <c>PATCH</c> cannot carry over. The merge starts from the stored entity's JSON and is
/// read back as the input DTO by member name, without the mapper: an input member the entity does not have by that name,
/// or hides with <c>[JsonIgnore]</c>, is empty unless the client sends it, and what it maps to is cleared with a 200.
/// Judged for every surface that serves <c>PATCH</c>, whichever mapper runs; an entity with its own entity-to-input map
/// (the <c>toInput</c> of <c>UseMapping</c>) is left out, and so is a collection of objects: a related collection that is
/// <c>null</c> reads as "not sent", and its rows stay. Only the entity's own members are compared: the merge is one level deep.
/// </summary>
internal sealed class PatchInputDtoValidator(ApplicationPartManager? partManager = null, EntityEndpointRegistry? registry = null) : IEntityRegistrationValidator
{
    public IEnumerable<EntityValidationIssue> Validate(EntityValidationContext context)
    {
        var mapped = context.Provider.GetServices<EntityInputMapRegistration>().Select(m => (m.EntityType, m.InputDtoType)).ToHashSet();
        var lost = PatchedShapes()
            .Distinct()
            .Where(shape => !shape.EntityType.IsAssignableFrom(shape.InputDtoType) && !mapped.Contains(shape))
            .SelectMany(shape => LostMembers(shape.EntityType, shape.InputDtoType)
                .Select(member => $"{shape.InputDtoType.Name}.{member} ({shape.EntityType.Name})"))
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (lost.Length > 0)
        {
            yield return new EntityValidationIssue(EntityValidationSeverity.Warning,
                $"A PATCH that leaves these input members out clears what they map to: {string.Join(", ", lost)}. " +
                "PATCH merges into the stored entity's JSON and reads the result back as the input DTO by member name, without the mapper, " +
                "and the entity has no member of that name in its JSON. " +
                "ACTION: give the input member the entity member's name; under UseManualMapping(), pass the entity-to-input map as the third argument of " +
                "e.UseMapping<TDto, TInputDto>(toDto, toEntity, toInput); or, on mapped endpoints, leave PATCH out with e.Endpoints(o => o.Exclude(EntityEndpoint.Patch)). " +
                "A member that maps to a related entity takes its foreign key with it, unless the input also carries that key under the entity's name. " +
                "This warning can be ignored for a member that maps to nothing stored.");
        }
    }

    private IEnumerable<(Type EntityType, Type InputDtoType)> PatchedShapes()
    {
        if (partManager != null)
        {
            var feature = new ControllerFeature();
            partManager.PopulateFeature(feature);
            foreach (var controller in feature.Controllers)
            {
                if (ControllerDtoShapeSource.Shape(controller.AsType()) is { } shape)
                {
                    yield return (shape.EntityType, shape.InputDtoType);
                }
            }
        }
        foreach (var entity in registry?.Entities ?? [])
        {
            if (entity.ServesPatch)
            {
                yield return (entity.EntityType, entity.InputDtoType);
            }
        }
    }

    private static IEnumerable<string> LostMembers(Type entityType, Type inputDtoType)
    {
        var stored = JsonMembers(entityType).Where(p => p.GetMethod?.IsPublic == true).Select(JsonName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return JsonMembers(inputDtoType)
            .Where(p => IsRead(p, inputDtoType) && !IsObjectCollection(p.PropertyType) && !stored.Contains(JsonName(p)))
            .Select(p => p.Name);
    }

    private static IEnumerable<PropertyInfo> JsonMembers(Type type)
        => type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(p => p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition != JsonIgnoreCondition.Always);

    private static string JsonName(PropertyInfo property)
        => property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? property.Name;

    // not a string, a byte[] or a list of values: those are columns
    private static bool IsObjectCollection(Type type)
        => type != typeof(string) && new[] { type }.Concat(type.GetInterfaces())
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            .Select(i => i.GetGenericArguments()[0])
            .Any(item => item.IsClass && item != typeof(string));

    // what a client can send: a member with a public setter, or one a constructor takes
    private static bool IsRead(PropertyInfo property, Type type)
        => property.SetMethod?.IsPublic == true
           || type.GetConstructors().Any(c => c.GetParameters().Any(p => string.Equals(p.Name, property.Name, StringComparison.OrdinalIgnoreCase)));
}
#endif

#if NETCOREAPP3_1_OR_GREATER
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.DependencyInjection.Validation;
using Regira.Entities.Web.Endpoints;

namespace Regira.Entities.Web.Validation;

/// <summary>
/// Warns for an entity served as its own DTO or input DTO: an <c>EntityControllerBase&lt;TEntity&gt;</c> or
/// <c>EntityControllerBase&lt;TEntity, TKey&gt;</c> subclass, any entity controller whose <c>TDto</c> or <c>TInputDto</c>
/// is the entity or derives from it, and mapped endpoints configured with <c>UseDtos&lt;TEntity, TEntity&gt;()</c>. Such a
/// surface returns every column of the entity and of what it includes, and a write sets every column a client sends. A warning, never an error: an app that means
/// it silences it with <see cref="EntityValidationOptions.AllowEntityAsDto"/>. Registered with the controller checks.
/// </summary>
internal sealed class EntityAsDtoValidator(ApplicationPartManager? partManager = null, EntityEndpointRegistry? registry = null) : IEntityRegistrationValidator
{
    public IEnumerable<EntityValidationIssue> Validate(EntityValidationContext context)
    {
        if (context.Provider.GetService<EntityValidationOptions>()?.AllowEntityAsDto == true)
        {
            yield break;
        }

        var surfaces = new List<string>();
        if (partManager != null)
        {
            var feature = new ControllerFeature();
            partManager.PopulateFeature(feature);
            foreach (var controller in feature.Controllers.OrderBy(c => c.Name, StringComparer.Ordinal))
            {
                if (ControllerDtoShapeSource.Shape(controller.AsType()) is { } shape
                    && Describe(shape.EntityType, shape.DtoType, shape.InputDtoType) is { } exposure)
                {
                    surfaces.Add($"{controller.Name} ({exposure})");
                }
            }
        }
        foreach (var mapped in (registry?.Entities ?? []).OrderBy(m => m.EntityType.Name, StringComparer.Ordinal))
        {
            if (Describe(mapped.EntityType, mapped.DtoType, mapped.InputDtoType) is { } exposure)
            {
                surfaces.Add($"the mapped endpoints of {mapped.EntityType.Name} ({exposure})");
            }
        }

        if (surfaces.Count > 0)
        {
            yield return new EntityValidationIssue(EntityValidationSeverity.Warning,
                $"An entity is its own DTO on: {string.Join(", ", surfaces)}. As the output DTO it returns every column of the " +
                "entity and of every related entity it includes; as the input DTO a POST, PUT, PATCH or POST save sets every " +
                "column the client sends, and [ServerOwned] covers updates only (e.ServerOwned(x => x.Column, mintOnCreate) " +
                "covers create too). ACTION: declare an output and an input DTO (EntityControllerBase<TEntity, TDto, TInputDto>, " +
                "or e.UseMapping<TDto, TInputDto>() for mapped endpoints). An app that means it (a prototype, an internal tool) silences " +
                "this with UseEntities(o => o.ConfigureValidation(v => v.AllowEntityAsDto = true)). " +
                "See web-endpoints → Entity-typed controller bases.");
        }
    }

    /// <summary>
    /// Which side carries the entity's columns: a DTO that is the entity, or derives from it (<c>class TagDto : Tag</c>),
    /// carries every one of them.
    /// </summary>
    private static string? Describe(Type entityType, Type dtoType, Type inputDtoType)
        => dtoType == entityType && inputDtoType == entityType
            ? "output and input DTO are the entity"
            : (Side(entityType, dtoType, "output DTO"), Side(entityType, inputDtoType, "input DTO")) switch
            {
                (null, null) => null,
                ({ } output, null) => output,
                (null, { } input) => input,
                ({ } output, { } input) => $"{output}, {input}"
            };

    private static string? Side(Type entityType, Type dtoType, string side)
        => dtoType == entityType ? $"{side} is the entity"
            : entityType.IsAssignableFrom(dtoType) ? $"{side} {dtoType.Name} derives from the entity"
            : null;
}
#endif

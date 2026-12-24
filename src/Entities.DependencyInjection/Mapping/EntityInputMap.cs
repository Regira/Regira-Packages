namespace Regira.Entities.DependencyInjection.Mapping;

/// <summary>
/// The stored entity as its input DTO, which a <c>PATCH</c> merges the sent members into. Without one the merge starts
/// from the entity's own JSON, so an input member named differently from its entity member starts empty.
/// </summary>
internal sealed record EntityInputMap<TEntity, TInputDto>(Func<TEntity, TInputDto> Map);

/// <summary>The entity and input DTO an <see cref="EntityInputMap{TEntity,TInputDto}"/> is registered for, for the startup checks.</summary>
internal sealed record EntityInputMapRegistration(Type EntityType, Type InputDtoType);

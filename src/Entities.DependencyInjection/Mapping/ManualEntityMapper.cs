using System.Collections;
using Regira.Entities.Mapping.Abstractions;

namespace Regira.Entities.DependencyInjection.Mapping;

/// <summary>
/// The <see cref="IEntityMapper"/> of <c>UseManualMapping()</c>: it runs the maps the app wrote and copies nothing by
/// convention. A list maps item by item, and an entity served as its own DTO passes through as it is.
/// </summary>
internal sealed class ManualEntityMapper(EntityMapRegistry maps, IEnumerable<IEntityAfterMapper>? afterMappers = null) : EntityMapperBase(afterMappers)
{
    public override TTarget MapEntity<TTarget>(object source)
    {
        if (source is null)
        {
            return default!;
        }

        if (TryMap(source, typeof(TTarget), out var target))
        {
            return (TTarget)target!;
        }

        if (source is IEnumerable items && ItemType(typeof(TTarget)) is { } itemType)
        {
            return (TTarget)MapItems(items, itemType, typeof(TTarget).IsArray);
        }

        throw NoMap(source.GetType(), typeof(TTarget));
    }

    public override void MapEntity<TSource, TTarget>(TSource source, TTarget target)
        => throw new NotSupportedException(
            $"UseManualMapping() maps to a new object, not onto an existing {typeof(TTarget).Name}: call Map<{typeof(TTarget).Name}>(source), or copy the members yourself.");

    private bool TryMap(object source, Type targetType, out object? target)
    {
        if (maps.Find(source.GetType(), targetType) is { } map)
        {
            target = map(source);
            return true;
        }
        target = source;
        return targetType.IsInstanceOfType(source);
    }

    private object MapItems(IEnumerable items, Type itemType, bool asArray)
    {
        var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(itemType))!;
        foreach (var item in items)
        {
            object? mapped = null;
            if (item != null && !TryMap(item, itemType, out mapped))
            {
                throw NoMap(item.GetType(), itemType);
            }
            list.Add(mapped);
        }
        if (!asArray)
        {
            return list;
        }
        var array = Array.CreateInstance(itemType, list.Count);
        list.CopyTo(array, 0);
        return array;
    }

    // the item type of an array, a List<T> or an interface List<T> implements
    private static Type? ItemType(Type type)
    {
        if (type.IsSZArray)
        {
            return type.GetElementType();
        }
        return type.IsGenericType && type.GetGenericArguments() is [var item] && type.IsAssignableFrom(typeof(List<>).MakeGenericType(item)) ? item : null;
    }

    private static InvalidOperationException NoMap(Type sourceType, Type targetType)
        => new($"No map from {sourceType.Name} to {targetType.Name}. UseManualMapping() maps nothing by convention: pass the map to " +
               "e.UseMapping<TDto, TInputDto>(toDto, toEntity) or e.AddMapping<TSource, TTarget>(map).");
}

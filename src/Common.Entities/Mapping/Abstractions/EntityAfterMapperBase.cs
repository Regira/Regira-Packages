using Regira.Utilities;

namespace Regira.Entities.Mapping.Abstractions;

public abstract class EntityAfterMapperBase<TSource, TTarget> : IEntityAfterMapper<TSource, TTarget>
{
    public abstract void AfterMap(TSource source, TTarget target);
    public bool CanMap(object source)
        => TypeUtility.ImplementsType<TSource>(source.GetType());
    // CanMap() sees the source only: the same source mapped to another target type is not this mapper's
    void IEntityAfterMapper.AfterMap(object source, object target)
    {
        if (target is TTarget typedTarget)
        {
            AfterMap((TSource)source, typedTarget);
        }
    }
}

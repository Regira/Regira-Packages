using System.Collections.Concurrent;
using System.Reflection;
using Regira.Entities.Attachments.Abstractions;
using Regira.Entities.Attachments.Models;
using Regira.Entities.Mapping;
using Regira.Entities.Mapping.Abstractions;
using Regira.Entities.Mapping.Models;

namespace Regira.Entities.DependencyInjection.Mapping;

/// <summary>
/// The hand-written maps of <c>UseManualMapping()</c>, by source and target type. As the map configurator it receives
/// the pairs a call only declares (<c>UseMapping&lt;TDto, TInputDto&gt;()</c>): a declared pair maps nothing by itself,
/// except the attachment pairs, whose members are the library's own. Startup validation reports a pair without a map
/// (<see cref="Validation.ManualMappingValidator"/>).
/// </summary>
internal sealed class EntityMapRegistry : IEntityMapConfigurator
{
    private static readonly MethodInfo ToEntityAttachment = typeof(AttachmentMappingExtensions).GetMethod(nameof(AttachmentMappingExtensions.ToEntity))!;

    private readonly ConcurrentDictionary<(Type Source, Type Target), Func<object, object?>> _maps = new();
    // looked up after the app's own maps, a map for a base type included
    private readonly ConcurrentDictionary<(Type Source, Type Target), Func<object, object?>> _defaults = new();

    public void Add<TSource, TTarget>(Func<TSource, TTarget> map)
        => _maps[(typeof(TSource), typeof(TTarget))] = source => map((TSource)source);

    public void Configure<TSource, TTarget>() => Configure(typeof(TSource), typeof(TTarget));
    public void Configure(Type sourceType, Type targetType)
    {
        var pair = (sourceType, targetType);
        if (pair == (typeof(Attachment), typeof(AttachmentDto)))
        {
            _defaults[pair] = source => ((Attachment)source).ToDto();
        }
        else if (targetType == typeof(EntityAttachmentDto) && IsLink(sourceType))
        {
            _defaults[pair] = source => ((IEntityAttachment<int, int, int, Attachment>)source).ToDto();
        }
        else if (sourceType == typeof(EntityAttachmentInputDto) && IsLink(targetType) && targetType.IsClass && targetType.GetConstructor(Type.EmptyTypes) != null)
        {
            var map = ToEntityAttachment.MakeGenericMethod(targetType).CreateDelegate<Func<EntityAttachmentInputDto, object>>();
            _defaults[pair] = source => map((EntityAttachmentInputDto)source);
        }
    }

    /// <summary>
    /// The map for the source type or else for its nearest base type, so a map written for an entity also serves its
    /// derived types and EF Core's proxies.
    /// </summary>
    public Func<object, object?>? Find(Type sourceType, Type targetType)
        => Find(_maps, sourceType, targetType) ?? Find(_defaults, sourceType, targetType);

    private static Func<object, object?>? Find(ConcurrentDictionary<(Type, Type), Func<object, object?>> maps, Type sourceType, Type targetType)
    {
        for (var type = sourceType; type != null; type = type.BaseType)
        {
            if (maps.TryGetValue((type, targetType), out var map))
            {
                return map;
            }
        }
        return null;
    }

    /// <summary>Whether the app passed a map of its own.</summary>
    public bool HasMaps => !_maps.IsEmpty;

    /// <summary>Whether the library maps the type's default attachment DTOs: the <c>int</c>-keyed link shape.</summary>
    public static bool IsLink(Type type) => typeof(IEntityAttachment<int, int, int, Attachment>).IsAssignableFrom(type);
}

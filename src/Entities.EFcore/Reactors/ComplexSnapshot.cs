using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using System.Collections;

namespace Regira.Entities.EFcore.Reactors;

/// <summary>
/// Builds the entity a reactor receives from a set of values, with the complex values <c>PropertyValues.ToObject()</c>
/// leaves out: the members of a complex property mapped to JSON, which it creates empty, and the stored complex
/// collections that <c>GetDatabaseValues</c> does not read (<c>StoredCollectionReader</c>, EF Core 10 and later).
/// </summary>
internal static class ComplexSnapshot
{
    /// <summary>
    /// The object of <paramref name="values"/>. A complex property <c>ToObject()</c> left <c>null</c> stays <c>null</c>; a
    /// complex value type is left as it built it. <paramref name="collections"/> replaces the complex collections it holds.
    /// </summary>
    public static object ToObject(PropertyValues values, IReadOnlyDictionary<IComplexProperty, object?>? collections)
    {
        var entity = values.ToObject();
        foreach (var property in values.Properties)
        {
            if (property.DeclaringType is IComplexType && Container(entity, property.DeclaringType) is { } container)
            {
                Set(property, container, values[property]);
            }
        }
        if (collections != null)
        {
            foreach (var (collection, value) in collections)
            {
                if (value != null && collection.ClrType.IsInstanceOfType(value))
                {
                    Set(collection, entity, value);
                }
            }
        }
        return entity;
    }

    /// <summary>
    /// The instance that holds the members of <paramref name="type"/> in <paramref name="entity"/>: the entity itself, or
    /// the complex value along the path to it. <c>null</c> when a complex value on the way is <c>null</c>, a value type
    /// (whose copy a write would not reach) or a collection.
    /// </summary>
    public static object? Container(object entity, ITypeBase type)
    {
        if (type is not IComplexType complexType)
        {
            return entity;
        }
        var complexProperty = complexType.ComplexProperty;
        if (complexProperty.IsCollection || complexType.ClrType.IsValueType
            || Container(entity, complexProperty.DeclaringType) is not { } parent)
        {
            return null;
        }
        return Get(complexProperty, parent);
    }

    public static object? Get(IPropertyBase property, object container)
        => property.PropertyInfo?.GetValue(container) ?? property.FieldInfo?.GetValue(container);

    public static void Set(IPropertyBase property, object container, object? value)
    {
        if (value == null && property.ClrType.IsValueType && Nullable.GetUnderlyingType(property.ClrType) == null)
        {
            return;
        }
        if (property.PropertyInfo is { CanWrite: true } propertyInfo)
        {
            propertyInfo.SetValue(container, value);
        }
        else
        {
            property.FieldInfo?.SetValue(container, value);
        }
    }

    /// <summary>Whether two values of <paramref name="complexProperty"/> hold the same members, item by item for a collection.</summary>
    public static bool AreEqual(IComplexProperty complexProperty, object? x, object? y)
    {
        if (x == null || y == null)
        {
            return ReferenceEquals(x, y);
        }
        if (!complexProperty.IsCollection)
        {
            return MembersEqual(complexProperty.ComplexType, x, y);
        }

        var left = ((IEnumerable)x).Cast<object?>().ToList();
        var right = ((IEnumerable)y).Cast<object?>().ToList();
        return left.Count == right.Count
               && left.Zip(right).All(pair => pair.First == null || pair.Second == null
                   ? ReferenceEquals(pair.First, pair.Second)
                   : MembersEqual(complexProperty.ComplexType, pair.First, pair.Second));
    }

    private static bool MembersEqual(IComplexType type, object x, object y)
        => type.GetProperties().All(p => p.PropertyInfo == null && p.FieldInfo == null || p.GetValueComparer().Equals(Get(p, x), Get(p, y)))
           && type.GetComplexProperties().All(c => AreEqual(c, Get(c, x), Get(c, y)));
}

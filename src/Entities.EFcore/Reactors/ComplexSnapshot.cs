using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using System.Collections;
using System.Reflection;

namespace Regira.Entities.EFcore.Reactors;

/// <summary>
/// Builds the entity a reactor receives from a set of values, with the complex values <c>PropertyValues.ToObject()</c>
/// leaves out: the members of a complex property mapped to JSON, which it creates empty, a complex value type, which it
/// builds empty, and the stored complex collections that <c>GetDatabaseValues</c> does not read
/// (<c>StoredCollectionReader</c>, EF Core 10 and later). Every complex collection in the result is a copy of its own,
/// items included, and every member holds the snapshot its value comparer takes (a copy of a primitive collection, a
/// <c>List&lt;string&gt;</c> say): a snapshot shares no mutable value with another snapshot or with the tracked entity.
/// </summary>
internal static class ComplexSnapshot
{
    private static readonly Func<object, object> CloneMembers = typeof(object)
        .GetMethod(nameof(MemberwiseClone), BindingFlags.NonPublic | BindingFlags.Instance)!
        .CreateDelegate<Func<object, object>>();

    /// <summary>
    /// The object of <paramref name="values"/>, an entity of <paramref name="entityType"/>. A complex property
    /// <c>ToObject()</c> left <c>null</c> stays <c>null</c>. <paramref name="collections"/> replaces the complex
    /// collections it holds.
    /// </summary>
    public static object ToObject(IEntityType entityType, PropertyValues values, IReadOnlyDictionary<IComplexProperty, object?>? collections)
    {
        var entity = values.ToObject();
        Fill(entity, entityType, values);
        if (collections != null)
        {
            foreach (var (collection, value) in collections)
            {
                if (value != null && collection.ClrType.IsInstanceOfType(value) && Container(entity, collection.DeclaringType) is { } container)
                {
                    Set(collection, container, CopyCollection(collection, value));
                }
            }
        }
        return entity;
    }

    // writes the members of container as snapshots, and copies its complex collections; a complex value type is filled
    // as a boxed copy and written back as a whole. ToObject() sets an entity's own members, but may hand over the very
    // instance the values hold, so they are snapshotted too.
    private static void Fill(object container, ITypeBase type, PropertyValues values)
    {
        foreach (var property in type.GetProperties())
        {
            Set(property, container, Snapshot(property, values[property]));
        }
        foreach (var complexProperty in type.GetComplexProperties())
        {
            if (Get(complexProperty, container) is not { } value)
            {
                continue;
            }
            if (complexProperty.IsCollection)
            {
                Set(complexProperty, container, CopyCollection(complexProperty, value));
                continue;
            }
            Fill(value, complexProperty.ComplexType, values);
            if (value.GetType().IsValueType)
            {
                Set(complexProperty, container, value);
            }
        }
    }

    /// <summary>
    /// A copy of a complex collection and of each of its items, or the collection itself when its type cannot be
    /// created (no parameterless constructor).
    /// </summary>
    public static object CopyCollection(IComplexProperty collection, object value)
    {
        if (value is Array array)
        {
            var copy = (Array)array.Clone();
            for (var i = 0; i < copy.Length; i++)
            {
                copy.SetValue(CopyItem(collection.ComplexType, copy.GetValue(i)), i);
            }
            return copy;
        }
        if (value is IList list && value.GetType().GetConstructor(Type.EmptyTypes) != null)
        {
            var copy = (IList)Activator.CreateInstance(value.GetType())!;
            foreach (var item in list)
            {
                copy.Add(CopyItem(collection.ComplexType, item));
            }
            return copy;
        }
        return value;
    }

    private static object? CopyItem(IComplexType type, object? item)
    {
        if (item == null)
        {
            return null;
        }
        // a value type arrives boxed, which is a copy already
        var copy = item.GetType().IsValueType ? item : CloneMembers(item);
        foreach (var property in type.GetProperties())
        {
            if (Get(property, copy) is { } value)
            {
                Set(property, copy, Snapshot(property, value));
            }
        }
        foreach (var complexProperty in type.GetComplexProperties())
        {
            if (Get(complexProperty, copy) is { } value)
            {
                Set(complexProperty, copy, complexProperty.IsCollection
                    ? CopyCollection(complexProperty, value)
                    : CopyItem(complexProperty.ComplexType, value));
            }
        }
        return copy;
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

    // the copy EF's change tracking takes of a value: the value itself for an immutable one, a new list for a primitive
    // collection
    private static object? Snapshot(IProperty property, object? value)
        => value == null ? null : property.GetValueComparer().Snapshot(value);

    /// <summary>
    /// The value of <paramref name="property"/> in <paramref name="container"/>, read through the member EF reads it
    /// with: the backing field under the default access mode, so a getter's logic does not run. <c>null</c> for a shadow
    /// property.
    /// </summary>
    public static object? Get(IPropertyBase property, object container)
    {
        if (property.IsShadowProperty())
        {
            return null;
        }
        return property.GetMemberInfo(forMaterialization: false, forSet: false) switch
        {
            PropertyInfo indexer when property.IsIndexerProperty() => indexer.GetValue(container, [property.Name]),
            PropertyInfo propertyInfo => propertyInfo.GetValue(container),
            FieldInfo fieldInfo => fieldInfo.GetValue(container),
            _ => null
        };
    }

    /// <summary>
    /// Writes <paramref name="value"/> to <paramref name="property"/> in <paramref name="container"/> through the member
    /// EF materializes it with: the backing field under the default access mode, so a setter's logic (a guard, a member
    /// it stamps) does not run, as it does not for <c>PropertyValues.ToObject()</c>. A shadow property, and an indexer
    /// property, whose value <c>ToObject()</c> has set, are left alone.
    /// </summary>
    public static void Set(IPropertyBase property, object container, object? value)
    {
        if (property.IsShadowProperty() || property.IsIndexerProperty())
        {
            return;
        }
        if (value == null && property.ClrType.IsValueType && Nullable.GetUnderlyingType(property.ClrType) == null)
        {
            return;
        }
        switch (property.GetMemberInfo(forMaterialization: true, forSet: true))
        {
            case PropertyInfo propertyInfo:
                propertyInfo.SetValue(container, value);
                break;
            case FieldInfo fieldInfo:
                fieldInfo.SetValue(container, value);
                break;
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

using System.Collections;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Regira.Entities.Attributes;
using Regira.Entities.EFcore.Preppers;
using Regira.Entities.EFcore.Services;
using Regira.Entities.Models;

namespace Regira.Entities.EFcore.Extensions;

/// <summary>
/// Keeps a write to the rows it declares. <c>DbSet.Add</c> and <c>Attach</c> track every object the entity reaches,
/// so every navigation that is not declared (a <c>Related()</c> collection, an attachment prepper,
/// <see cref="WriteNestedAttribute"/>) is checked before the write tracks anything:
/// <list type="bullet">
/// <item>an object without a key would be a new row: the write is refused, keyed to the navigation path;</item>
/// <item>an object with a key names an existing row: a reference the entity holds the foreign key of keeps that key,
/// and any other object with a key (an item of a collection) is left out of the write. On the entity itself and its
/// owned objects the reference is replaced with an untracked copy holding only the key, so the preppers and validators
/// see which row it names and a prepper can point it elsewhere; <see cref="DropKeyOnlyCopies"/> drops that
/// copy once they have run. Below a declared navigation, which a <c>Related()</c> sync attaches while the preppers run,
/// the reference is dropped at once.</item>
/// </list>
/// A declared navigation opens that one navigation: its objects are written, and their own navigations are checked
/// with the declarations below it. An owned object is part of its owner and is checked as the owner is. An object the
/// context already tracks was put there by the application, and is left alone. The whole graph is checked before
/// anything is changed, so a refused write leaves the input as it was.
/// </summary>
internal static class NestedGraphGuard
{
    /// <summary>A shadow foreign key to set once its entity is tracked: the input object has nowhere to hold it.</summary>
    internal sealed record PendingShadowKey(object Entity, IReadOnlyList<IProperty> Properties, object?[] Values);

    /// <summary>
    /// A reference replaced with <paramref name="Copy"/>, an untracked object holding only the key it names.
    /// <paramref name="ClientValues"/> is what a foreign key that is a CLR property held before the guard set it.
    /// </summary>
    internal sealed record KeyOnlyReference(object Entity, INavigation Navigation, object Copy, object?[] Values, object?[]? ClientValues);

    private sealed class Run(DbContext dbContext)
    {
        public DbContext DbContext { get; } = dbContext;
        public List<EntityInputError> Errors { get; } = [];
        public List<Action> Changes { get; } = [];
        public List<PendingShadowKey> ShadowKeys { get; } = [];
        public List<KeyOnlyReference> KeyOnly { get; } = [];
        /// <summary>The objects this write saves: walked once each.</summary>
        public HashSet<object> Visited { get; } = new(ReferenceEqualityComparer.Instance);
        /// <summary>The objects below a keyed reference, searched for a new row once for the whole run.</summary>
        public HashSet<object> Seen { get; } = new(ReferenceEqualityComparer.Instance);
    }

    /// <summary>
    /// Checks <paramref name="item"/>'s graph and, when nothing is refused, reduces it to what the write saves.
    /// Returns what is left to do once the preppers and validators have run.
    /// </summary>
    internal static GuardedGraph Guard<TEntity>(DbContext dbContext, TEntity item, IEnumerable<object> preppers)
        where TEntity : class
    {
        var run = new Run(dbContext);
        Walk(run, item, null, null, preppers.OfType<INestedWriteDeclaration>().ToArray(), "", keyOnlyCopies: true);
        if (run.Errors.Count > 0)
        {
            throw new EntityInputException<TEntity>("The input holds rows this write does not save.")
            {
                Item = item,
                Errors = run.Errors
            };
        }
        foreach (var change in run.Changes)
        {
            change();
        }
        return new GuardedGraph(run.KeyOnly, run.ShadowKeys);
    }

    /// <summary>
    /// After the preppers, before the validators: settles the key each reduced reference writes, so the validators judge
    /// that key. A reference that still holds its key-only copy writes the key the copy holds now (a prepper that edited
    /// it pointed the reference there), and a foreign key that is a CLR property gets it. A reference a prepper cleared
    /// gets back the foreign key the input held.
    /// </summary>
    internal static void SettleKeyOnlyReferences(IReadOnlyList<KeyOnlyReference> references)
    {
        foreach (var (entity, navigation, copy, values, clientValues) in references)
        {
            var current = navigation.GetGetter().GetClrValue(entity);
            var foreignKey = navigation.ForeignKey.Properties;
            var heldByGuard = foreignKey.Select((p, i) => p.IsShadowProperty() || Equals(p.GetGetter().GetClrValue(entity), values[i])).All(x => x);
            if (ReferenceEquals(current, copy))
            {
                var principalKey = navigation.ForeignKey.PrincipalKey.Properties;
                for (var i = 0; i < principalKey.Count; i++)
                {
                    var key = principalKey[i].GetGetter().GetClrValue(copy);
                    if (Equals(key, values[i]))
                    {
                        continue;
                    }
                    // a foreign key a prepper set itself is left as it set it
                    if (clientValues != null && heldByGuard)
                    {
                        SetClrValue(foreignKey[i], entity, key);
                    }
                    values[i] = key;
                }
            }
            else if (current == null && clientValues != null && heldByGuard)
            {
                for (var i = 0; i < foreignKey.Count; i++)
                {
                    SetClrValue(foreignKey[i], entity, clientValues[i]);
                }
            }
        }
    }

    /// <summary>
    /// After the validators, before the entity is tracked: a reference that still holds its key-only copy is dropped,
    /// the key <see cref="SettleKeyOnlyReferences"/> settled staying in the foreign key (a shadow one is set once the
    /// entity is tracked). A reference a prepper pointed elsewhere or cleared is left as it is. A copy the context
    /// tracks already (a <c>Related()</c> sync reached it) is left in place.
    /// </summary>
    internal static void DropKeyOnlyCopies(DbContext dbContext, IReadOnlyList<KeyOnlyReference> references, List<PendingShadowKey> shadowKeys)
    {
        foreach (var (entity, navigation, copy, values, clientValues) in references)
        {
            if (!ReferenceEquals(navigation.GetGetter().GetClrValue(entity), copy) || IsTracked(dbContext, copy))
            {
                continue;
            }
            SetClrValue(navigation, entity, null);
            if (clientValues == null)
            {
                shadowKeys.Add(new PendingShadowKey(entity, navigation.ForeignKey.Properties, values));
            }
        }
    }

    /// <summary>Sets each shadow foreign key on its entity's entry; an entity the write left untracked is skipped.</summary>
    internal static void SetShadowKeys(DbContext dbContext, IReadOnlyList<PendingShadowKey>? pending)
    {
        foreach (var (entity, properties, values) in pending ?? [])
        {
            var entry = dbContext.Entry(entity);
            if (entry.State == EntityState.Detached)
            {
                continue;
            }
            for (var i = 0; i < properties.Count; i++)
            {
                entry.Property(properties[i].Name).CurrentValue = values[i];
            }
        }
    }

    private static void Walk(Run run, object node, IEntityType? declaredType, object? owner,
        IReadOnlyCollection<INestedWriteDeclaration> declarations, string path, bool keyOnlyCopies)
    {
        if (!run.Visited.Add(node) || TypeOf(run.DbContext, node, declaredType) is not { } entityType)
        {
            return;
        }

        foreach (var navigation in NavigationsOf(entityType))
        {
            if (navigation.GetGetter().GetClrValue(node) is not { } value)
            {
                continue;
            }
            var key = path + navigation.Name;

            // the navigation from an owned object back to its owner: anything but the owner is no part of the write
            if (navigation is INavigation { ForeignKey.IsOwnership: true, IsOnDependent: true })
            {
                if (!ReferenceEquals(value, owner))
                {
                    run.Changes.Add(() => SetClrValue(navigation, node, null));
                }
                continue;
            }
            // an owned object is part of this one: its navigations are checked as this one's are
            if (navigation.TargetEntityType.IsOwned())
            {
                foreach (var (child, segment) in Items(value, key, navigation.IsCollection))
                {
                    Walk(run, child, navigation.TargetEntityType, node, [], segment + ".", keyOnlyCopies);
                }
                continue;
            }

            var declaration = declarations.FirstOrDefault(d => d.NavigationName == navigation.Name);
            if (declaration != null || IsDeclaredWithAttribute(navigation))
            {
                // a declared navigation opens itself only: what its objects reach is checked with its own declarations
                var itemDeclarations = declaration?.ItemDeclarations.ToArray() ?? [];
                foreach (var (child, segment) in Items(value, key, navigation.IsCollection))
                {
                    Walk(run, child, null, null, itemDeclarations, segment + ".", keyOnlyCopies: false);
                }
                continue;
            }

            if (navigation is INavigation { IsCollection: false, IsOnDependent: true } reference)
            {
                GuardReference(run, node, reference, value, key, keyOnlyCopies);
            }
            else
            {
                GuardOthers(run, node, navigation, value, key);
            }
        }
    }

    /// <summary>A reference the entity holds the foreign key of: an object with a key keeps that key, a new one is refused.</summary>
    private static void GuardReference(Run run, object node, INavigation navigation, object target, string key, bool keyOnlyCopy)
    {
        if (run.Visited.Contains(target) || IsTracked(run.DbContext, target))
        {
            return;
        }
        if (!HasKey(run.DbContext, target))
        {
            run.Errors.Add(NewRow(key));
            return;
        }
        if (FindNewRow(run, target, null, "") is { } below)
        {
            run.Errors.Add(NewRow(key + "." + below));
            return;
        }

        var foreignKey = navigation.ForeignKey;
        var values = foreignKey.PrincipalKey.Properties.Select(p => p.GetGetter().GetClrValue(target)).ToArray();
        // a foreign key that is also this row's primary key: the reference may name the row, never move it
        for (var i = 0; i < foreignKey.Properties.Count; i++)
        {
            var property = foreignKey.Properties[i];
            if (property.IsPrimaryKey() && (property.IsShadowProperty()
                    || property.GetGetter().GetClrValue(node) is var current && !IsUnset(property, current) && !Equals(current, values[i])))
            {
                run.Errors.Add(new EntityInputError(key, $"{key} names another row than the one written."));
                return;
            }
        }

        var isShadow = foreignKey.Properties.Any(p => p.IsShadowProperty());
        var copy = keyOnlyCopy ? KeyOnlyCopy(run.DbContext, target, foreignKey.PrincipalKey, values) : null;
        // with a shadow foreign key and no copy, nothing would show the validators which row the client named
        if (keyOnlyCopy && copy == null && isShadow)
        {
            throw new InvalidOperationException(
                $"{node.GetType().Name}.{navigation.Name} names a row by a key no copy of {target.GetType().Name} can hold, and its foreign key is a shadow property: " +
                "the validators could not see which row it names. Give the key a setter or a backing field EF can find, or map the foreign key as a property. " +
                "(Declaring the navigation as written with the entity would make the client's object a row it writes, not one it names.)");
        }
        if (copy != null)
        {
            var clientValues = isShadow ? null : foreignKey.Properties.Select(p => p.GetGetter().GetClrValue(node)).ToArray();
            run.KeyOnly.Add(new KeyOnlyReference(node, navigation, copy, values, clientValues));
        }
        if (isShadow)
        {
            // nowhere to write the key on the object: it is set on the entry once the entity is tracked
            if (copy == null)
            {
                run.ShadowKeys.Add(new PendingShadowKey(node, foreignKey.Properties, values));
            }
        }
        else
        {
            run.Changes.Add(() =>
            {
                for (var i = 0; i < foreignKey.Properties.Count; i++)
                {
                    SetClrValue(foreignKey.Properties[i], node, values[i]);
                }
            });
        }
        run.Changes.Add(() => SetClrValue(navigation, node, copy));
    }

    /// <summary>
    /// A new, untracked object of <paramref name="target"/>'s entity type holding only <paramref name="values"/> in
    /// <paramref name="principalKey"/>, every other field at its default: no constructor runs, so a type mapped by
    /// constructor binding or a record gets one too, and no code of the entity runs on the client's input. <c>null</c>
    /// when a key property is a shadow property or has neither a setter nor a field.
    /// </summary>
    private static object? KeyOnlyCopy(DbContext dbContext, object target, IKey principalKey, object?[] values)
    {
        if (dbContext.Model.FindRuntimeEntityType(target.GetType())?.ClrType is not { IsAbstract: false } clrType
            || principalKey.Properties.Any(p => p.IsShadowProperty() || (p.PropertyInfo is not { CanWrite: true } && p.FieldInfo == null)))
        {
            return null;
        }
        var copy = global::System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(clrType);
        for (var i = 0; i < principalKey.Properties.Count; i++)
        {
            SetClrValue(principalKey.Properties[i], copy, values[i]);
        }
        return copy;
    }

    /// <summary>
    /// A collection, a many-to-many, or a reference that holds this entity's key: an item without a key is refused,
    /// an item with a key is left out of the write.
    /// </summary>
    private static void GuardOthers(Run run, object node, INavigationBase navigation, object value, string key)
    {
        var items = Items(value, key, navigation.IsCollection)
            .Where(x => !run.Visited.Contains(x.Item) && !IsTracked(run.DbContext, x.Item))
            .ToArray();
        var refused = items.Where(x => !HasKey(run.DbContext, x.Item)).ToArray();
        if (refused.Length > 0)
        {
            run.Errors.AddRange(refused.Select(x => NewRow(x.Path)));
            return;
        }
        if (items.Length == 0)
        {
            return;
        }

        if (!navigation.IsCollection)
        {
            run.Changes.Add(() => SetClrValue(navigation, node, null));
            return;
        }
        var accessor = navigation.GetCollectionAccessor();
        run.Changes.Add(() =>
        {
            foreach (var (item, _) in items)
            {
                accessor?.Remove(node, item);
            }
        });
    }

    /// <summary>
    /// The path, from <paramref name="entity"/>, of the first object without a key below it. Owned objects are searched
    /// as part of their owner.
    /// </summary>
    private static string? FindNewRow(Run run, object entity, IEntityType? declaredType, string path)
    {
        if (!run.Seen.Add(entity) || TypeOf(run.DbContext, entity, declaredType) is not { } entityType)
        {
            return null;
        }
        foreach (var navigation in NavigationsOf(entityType))
        {
            if (navigation is INavigation { ForeignKey.IsOwnership: true, IsOnDependent: true }
                || navigation.GetGetter().GetClrValue(entity) is not { } value)
            {
                continue;
            }
            var owned = navigation.TargetEntityType.IsOwned();
            foreach (var (item, segment) in Items(value, path + navigation.Name, navigation.IsCollection))
            {
                if (!owned && (run.Visited.Contains(item) || IsTracked(run.DbContext, item)))
                {
                    continue;
                }
                if (!owned && !HasKey(run.DbContext, item))
                {
                    return segment;
                }
                if (FindNewRow(run, item, owned ? navigation.TargetEntityType : null, segment + ".") is { } below)
                {
                    return below;
                }
            }
        }
        return null;
    }

    private static EntityInputError NewRow(string key)
        => new(key, $"{key} would add a row this write does not save. "
            + "Send the key of an existing row, or write the row through its own endpoint first.");

    private static IEnumerable<INavigationBase> NavigationsOf(IEntityType entityType)
        => entityType.GetNavigations().Cast<INavigationBase>().Concat(entityType.GetSkipNavigations());

    /// <summary>The model's type for <paramref name="entity"/>; an owned object takes the type its navigation names.</summary>
    private static IEntityType? TypeOf(DbContext dbContext, object entity, IEntityType? declaredType)
        => declaredType is { } owned && owned.IsOwned() ? owned : dbContext.Model.FindRuntimeEntityType(entity.GetType()) ?? declaredType;

    private static bool IsDeclaredWithAttribute(INavigationBase navigation)
        => navigation.PropertyInfo?.GetCustomAttribute<WriteNestedAttribute>(inherit: true) != null;

    private static bool IsTracked(DbContext dbContext, object entity)
        => dbContext.Entry(entity).State != EntityState.Detached;

    /// <summary>
    /// Whether every part of the primary key is set, as EF judges it: a part is unset only when the store generates it
    /// and it holds its sentinel (the CLR default unless configured), or, on a generated numeric key, a negative
    /// placeholder. A part the store does not generate (an enum, a code, a key the application assigns) is always set.
    /// </summary>
    private static bool HasKey(DbContext dbContext, object entity)
    {
        var key = dbContext.Model.FindRuntimeEntityType(entity.GetType())?.FindPrimaryKey();
        if (key == null)
        {
            return false;
        }
        foreach (var property in key.Properties)
        {
            if (property.IsShadowProperty())
            {
                return false;
            }
            var value = property.GetGetter().GetClrValue(entity);
            if (IsUnset(property, value) || (IsGenerated(property) && DbContextExtensions.IsTempKey(value)))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsGenerated(IProperty property)
        => (property.ValueGenerated & ValueGenerated.OnAdd) != 0;

    private static bool IsUnset(IProperty property, object? value)
        => value == null || (IsGenerated(property) && property.GetValueComparer().Equals(value, property.Sentinel));

    /// <summary>Each object a navigation holds, with its path: <c>Lines[2]</c> for an item of a collection.</summary>
    private static IEnumerable<(object Item, string Path)> Items(object value, string path, bool isCollection)
        => isCollection && value is IEnumerable items and not string
            ? items.Cast<object?>()
                .Select((x, i) => (Item: x, Path: $"{path}[{i}]"))
                .Where(x => x.Item != null)
                .Select(x => (x.Item!, x.Path))
                .ToArray()
            : [(value, path)];

    private static void SetClrValue(IPropertyBase property, object entity, object? value)
    {
        switch (property.PropertyInfo)
        {
            case { CanWrite: true } propertyInfo:
                propertyInfo.SetValue(entity, value);
                return;
        }
        property.FieldInfo?.SetValue(entity, value);
    }
}

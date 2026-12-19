using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.EFcore.QueryBuilders;
using Regira.Entities.EFcore.QueryBuilders.GlobalFilterBuilders;
using Regira.Entities.QueryBuilders.Abstractions;

namespace Regira.Entities.DependencyInjection.Validation;

/// <summary>
/// Warns for registered entities that no id filter (<see cref="FilterIdsQueryBuilder{TKey}"/>, one of the default global
/// filters <c>UseDefaults()</c> registers) applies to. A lookup by id rests on it: without it the list by id answers any
/// row in scope, which <c>EntityRowLookup</c> refuses, so a route by id fails whenever more than the requested row is in
/// scope (a database with one row looks fine), except that the only row in scope is taken for a <c>string</c> key that
/// differs from it only in case or trailing spaces. A warning, since an entity whose own query builder, service or repository
/// applies <c>SearchObject.Id</c> needs no global filter for it; this check reads the registrations, not the query.
/// </summary>
internal sealed class IdFilterValidator : IEntityRegistrationValidator
{
    public IEnumerable<EntityValidationIssue> Validate(EntityValidationContext context)
    {
        var entityTypes = context.Registrations.Entities.Select(e => e.EntityType).Distinct().ToArray();
        if (entityTypes.Length == 0)
        {
            yield break;
        }

        var idFilters = context.Provider.GetServices<IGlobalFilteredQueryBuilder>()
            .Select(filter => filter.GetType())
            .Where(IsIdFilter)
            .Distinct()
            .ToArray();
        var uncovered = entityTypes
            .Where(entityType => !idFilters.Any(filterType => GlobalFilterScope.AppliesTo(filterType, entityType)))
            .Select(entityType => entityType.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
        if (uncovered.Count == 0)
        {
            yield break;
        }

        yield return new EntityValidationIssue(EntityValidationSeverity.Warning,
            $"No id filter applies to {string.Join(", ", uncovered)}, so a lookup by id cannot single out a row: GET, PUT, " +
            "PATCH and DELETE {id}, POST save with an id, and the attachment routes fail with an InvalidOperationException " +
            "whenever more than the requested row is in scope, rather than act on another row, except that the only row in scope is taken " +
            "for a string key that differs from it only in case or trailing spaces. ACTION: register the default global filters, UseEntities(o => o.UseDefaults()) " +
            "or o.AddDefaultGlobalQueryFilters() (AddDefaultGlobalQueryFilters<TKey>() for another key type). An entity whose " +
            "own query builder, IEntityService or IEntityRepository applies SearchObject.Id is not affected. See entities.instructions → UseDefaults() — What It Registers.");
    }

    private static bool IsIdFilter(Type filterType)
    {
        for (var type = filterType; type != null; type = type.BaseType)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(FilterIdsQueryBuilder<>))
            {
                return true;
            }
        }
        return false;
    }
}

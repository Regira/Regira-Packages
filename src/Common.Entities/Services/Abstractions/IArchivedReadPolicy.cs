using Regira.Entities.Models;

namespace Regira.Entities.Services.Abstractions;

/// <summary>
/// Reserves the reading of archived rows through the requests an API serves. Registered in the container, it is asked
/// whenever a list, search (count included) or details request names an <see cref="ArchivedFilter"/> other than
/// <see cref="ArchivedFilter.Excluded"/> (<c>?archived=Included</c>, <c>?archived=Only</c>, a search object's
/// <c>Archived</c>); a refusal throws <see cref="EntityForbiddenException"/>, answered with 403, before anything is
/// read. Not registered (default), every caller may ask for archived rows. A request that names no filter gets the
/// configured default (<c>DefaultArchivedFilter</c>) without asking, and a service called from the application's own code
/// is never asked.
/// </summary>
public interface IArchivedReadPolicy
{
    /// <summary>Whether the current caller may read rows of <paramref name="entityType"/> with <paramref name="archived"/>.</summary>
    bool Allows(Type entityType, ArchivedFilter archived);
}

/// <summary>An <see cref="IArchivedReadPolicy"/> from a delegate, for a registration of one line.</summary>
public sealed class ArchivedReadPolicy(Func<Type, ArchivedFilter, bool> allows) : IArchivedReadPolicy
{
    /// <inheritdoc />
    public bool Allows(Type entityType, ArchivedFilter archived) => allows(entityType, archived);
}

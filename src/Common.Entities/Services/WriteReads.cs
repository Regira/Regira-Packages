namespace Regira.Entities.Services;

/// <summary>
/// Marks the reads a write does for itself: the stored original, the merge base of a <c>PATCH</c>, the row a delete rule
/// judges. A processor fills in what an answer shows, so the read service runs none on such a row: a value a processor
/// changed would otherwise be saved, or judged, as if it were stored.
/// </summary>
/// <remarks>
/// The mark flows with the call, so a read goes through every repository and wrapping service an app has on the way.
/// Regira.Entities.EFcore, .Mediator and .Web use it through InternalsVisibleTo, and an app may run them at an older version
/// than this package: keep the name and the signatures.
/// </remarks>
internal static class WriteReads
{
    // the entity type being read: a service of another entity, called on the way, still answers with its processors
    private static readonly AsyncLocal<Type?> Current = new();

    /// <summary>Runs <paramref name="read"/> as a read of a write to <typeparamref name="TEntity"/>.</summary>
    public static async Task<TEntity?> Read<TEntity>(Func<Task<TEntity?>> read)
        where TEntity : class
    {
        // a value set in an async method is gone for its caller when the method returns, on a throw too
        Current.Value = typeof(TEntity);
        return await read();
    }

    /// <summary>Whether the current call reads a <typeparamref name="TEntity"/> for a write.</summary>
    public static bool IsActive<TEntity>() => Current.Value == typeof(TEntity);
}

using System.Runtime.CompilerServices;

namespace Regira.Entities.Services;

/// <summary>
/// The items whose last <c>Modify</c> found no stored row. <c>Save</c> has no result to say so, and a caller that answers
/// a client must not report such a save as done.
/// </summary>
/// <remarks>
/// Regira.Entities.EFcore, .Mediator and .Web use it through InternalsVisibleTo, and an app may run them at an older version
/// than this package: keep the name and the signatures.
/// </remarks>
internal static class UnwrittenItems
{
    // weak keys: an item is forgotten with the request it came from
    private static readonly ConditionalWeakTable<object, object> Items = new();

    public static void Add(object item) => Items.AddOrUpdate(item, item);
    public static void Remove(object item) => Items.Remove(item);

    /// <summary>
    /// Whether the save of <paramref name="item"/> wrote nothing because its row was not found. With
    /// <paramref name="affected"/> rows written it is not reported: they may be the item, inserted by a service that
    /// upserts, or something else the service saved along with it, and the two cannot be told apart here.
    /// </summary>
    public static bool IsLost(object item, int affected) => affected == 0 && Items.TryGetValue(item, out _);
}

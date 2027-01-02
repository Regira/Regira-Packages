namespace Regira.Collections;

public class DisposableCollection<T> : List<T>, IDisposable
    where T : IDisposable
{
    public DisposableCollection()
    {
    }
    public DisposableCollection(int capacity)
        : base(capacity)
    {
    }
    public DisposableCollection(IEnumerable<T> items)
        : base(items)
    {
    }

    public void Dispose()
    {
        foreach (var item in this)
        {
            item.Dispose();
        }
    }
}

public static class DisposableCollectionExtensions
{
    public static void Dispose<T>(this IEnumerable<T> items)
        where T : IDisposable
    {
        new DisposableCollection<T>(items).Dispose();
    }
}
namespace Marketwatch.Services.Notifications;

/// <summary>What changed in the database. The UI uses this to reload only what it is showing.</summary>
public enum DataChangeKind
{
    /// <summary>A crawl finished; listings, crawl history and everything derived from them changed.</summary>
    CrawlCompleted = 0,

    /// <summary>Product groups were re-clustered or edited by the user.</summary>
    Groups = 1,

    /// <summary>Price statistics were recomputed.</summary>
    Statistics = 2,

    /// <summary>Opportunities were re-evaluated.</summary>
    Opportunities = 3,

    /// <summary>A watch was created, changed or removed.</summary>
    Watches = 4,
}

public sealed record DataChange(DataChangeKind Kind, long? WatchId = null);

/// <summary>
/// Announces that stored data changed.
/// <para>
/// The background workers write while nobody is looking; without this the user would sit in front of
/// numbers that quietly went stale and would have to guess when to press refresh. Deliberately a
/// notification of <b>what</b> changed rather than the data itself — the view models reload through
/// their own queries, so no entity ever escapes the service layer.
/// </para>
/// </summary>
public interface IDataChangeNotifier
{
    event EventHandler<DataChange>? Changed;

    void Notify(DataChange change);
}

public sealed class DataChangeNotifier : IDataChangeNotifier
{
    public event EventHandler<DataChange>? Changed;

    public void Notify(DataChange change)
    {
        ArgumentNullException.ThrowIfNull(change);

        // A subscriber that throws must not take down the crawl worker that raised this.
        foreach (Delegate handler in Changed?.GetInvocationList() ?? [])
        {
            try
            {
                ((EventHandler<DataChange>)handler)(this, change);
            }
            catch (Exception)
            {
                // Swallowed on purpose: notification is a courtesy, never a reason to fail a crawl.
            }
        }
    }
}

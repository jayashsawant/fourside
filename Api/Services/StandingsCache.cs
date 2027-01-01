namespace Api.Services;

// Single tournament, single API process. Share one public snapshot across viewers.
// Writes invalidate after commit. Only one viewer rebuilds a cold snapshot.
public sealed class StandingsCache(TimeProvider clock) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private long version;
    private long cachedVersion;
    private TableView? snapshot;
    private DateTimeOffset expires;

    private readonly PublicViews cups = new();
    public Task<TableView> ForCup(Guid cup, Func<Task<TableView>> load) => cups.Get(cup, "standings", load);
    public void Invalidate()
    {
        Interlocked.Increment(ref version);
        cups.Invalidate();
    }

    public async Task<TableView> GetAsync(Func<Task<TableView>> load)
    {
        await gate.WaitAsync();
        try
        {
            var current = Interlocked.Read(ref version);
            if (snapshot != null && cachedVersion == current && clock.GetUtcNow() < expires)
                return snapshot;

            var table = await load();
            // A concurrent commit must not be hidden by an older read.
            if (current == Interlocked.Read(ref version))
            {
                snapshot = table;
                cachedVersion = current;
                expires = clock.GetUtcNow().AddSeconds(10);
            }
            return table;
        }
        finally { gate.Release(); }
    }

    public void Dispose() { cups.Dispose(); gate.Dispose(); }
}

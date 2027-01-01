using Microsoft.Extensions.Caching.Memory;

namespace Api.Services;

// Bound both the cache and concurrent rebuilds. Never share authenticated or personalized results.
public sealed class PublicViews : IDisposable
{
    private readonly MemoryCache entries = new(new MemoryCacheOptions { SizeLimit = 128 });
    private readonly SemaphoreSlim[] gates = Enumerable.Range(0,16).Select(_ => new SemaphoreSlim(1,1)).ToArray();
    private long revision;
    public void Invalidate() => Interlocked.Increment(ref revision);

    public async Task<T> Get<T>(Guid cup,string view,Func<Task<T>> fetch)
    {
        var key = (cup,view,Interlocked.Read(ref revision));
        var gate = gates[(uint)key.GetHashCode() % gates.Length];
        await gate.WaitAsync();
        try
        {
            if (entries.TryGetValue<T>(key,out var item)) return item!;
            T result;
            try { result = await fetch(); }
            catch (Npgsql.NpgsqlException ex) when (ex.IsTransient)
            {
                await Task.Delay(Random.Shared.Next(75,250));
                result = await fetch();
            }
            entries.Set(key,result,new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(3) });
            return result;
        }
        finally { gate.Release(); }
    }
    public void Dispose()
    {
        entries.Dispose();
        foreach (var gate in gates) gate.Dispose();
    }
}

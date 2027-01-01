using System.Threading.RateLimiting;

namespace Api.Services;

// Keep a per-account limit even when many participants share one venue address.
public sealed class AccountLimits : IDisposable
{
    private readonly PartitionedRateLimiter<string> limiter =
        PartitionedRateLimiter.Create<string, string>(key =>
            RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1)
            }));

    public void Check(string operation, string email)
    {
        using var lease = limiter.AttemptAcquire(operation + ":" + email.Trim().Normalize().ToUpperInvariant());
        if (!lease.IsAcquired) throw new RequestError("Too many attempts. Retry in one minute.", 429);
    }

    // Throttle actual deliveries separately and preserve the same public response.
    private readonly Dictionary<(Guid, string), Queue<DateTime>> deliveries = [];
    private DateTime nextCleanup;
    public bool AllowMail(Guid account, string kind)
    {
        lock (deliveries)
        {
            var now = DateTime.UtcNow;
            if (nextCleanup <= now)
            {
                foreach (var entry in deliveries.Where(p => p.Value.Last() <= now.AddDays(-1)).ToArray())
                    deliveries.Remove(entry.Key);
                nextCleanup = now.AddHours(1);
            }
            if (!deliveries.TryGetValue((account, kind), out var times))
                deliveries[(account, kind)] = times = new();
            while (times.TryPeek(out var first) && first <= now.AddDays(-1)) times.Dequeue();
            if (times.Count >= 8 || times.Count(t => t > now.AddHours(-1)) >= 3 || times.LastOrDefault() > now.AddMinutes(-1))
                return false;
            times.Enqueue(now);
            return true;
        }
    }

    public void Dispose() => limiter.Dispose();
}

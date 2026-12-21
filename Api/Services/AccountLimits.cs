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

    public void Dispose() => limiter.Dispose();
}

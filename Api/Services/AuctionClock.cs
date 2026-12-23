using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

// Re-read the persisted deadline after restart and whenever a bid changes it.
public class AuctionClock(IServiceScopeFactory scopes, ILogger<AuctionClock> logger) : BackgroundService
{
    private readonly SemaphoreSlim signal = new(0, 1);
    public void Wake()
    {
        lock (signal)
            if (signal.CurrentCount == 0) signal.Release();
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            // An idle single-instance server can sleep until the next admin action.
            var delay = Timeout.InfiniteTimeSpan;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var open = await db.Lots.IgnoreQueryFilters().AsNoTracking()
                    .Where(l => !l.Archived && l.State == LotState.Open)
                    .OrderBy(l => l.EndsAt).FirstOrDefaultAsync(stop);
                if (open != null)
                {
                    db.CupId = open.CupId;
                    delay = open.EndsAt - DateTime.UtcNow;
                    if (delay <= TimeSpan.Zero)
                    {
                        await scope.ServiceProvider.GetRequiredService<AuctionService>()
                            .Change("expire", new(open.Id, open.Price));
                        continue;
                    }
                }
            }
            catch (RequestError) { continue; }
            catch (Exception error) when (!stop.IsCancellationRequested)
            {
                logger.LogError(error, "Could not check auction deadline");
                delay = TimeSpan.FromSeconds(5);
            }
            await signal.WaitAsync(delay, stop);
        }
    }
}

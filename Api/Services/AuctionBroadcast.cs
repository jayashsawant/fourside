using System.Collections.Concurrent;
using System.Threading.Channels;
using Api.Data;
using Microsoft.AspNetCore.SignalR;

namespace Api.Services;

// Only committed auction changes enter this queue. A burst can skip intermediate
// prices but always schedules a fresh view after the last write for that cup.
public sealed class AuctionBroadcast(IServiceScopeFactory scopes, IHubContext<AuctionHub> hub,
    ILogger<AuctionBroadcast> logger) : BackgroundService
{
    private readonly Channel<Guid> queue = Channel.CreateUnbounded<Guid>(new() { SingleReader = true });
    private readonly ConcurrentDictionary<Guid, byte> pending = new();

    public void Schedule(Guid cup)
    {
        if (pending.TryAdd(cup, 0)) queue.Writer.TryWrite(cup);
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await foreach (var cup in queue.Reader.ReadAllAsync(stop))
        {
            // Remove before reading so a concurrent commit queues another update.
            pending.TryRemove(cup, out _);
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                db.CupId = cup;
                var auction = scope.ServiceProvider.GetRequiredService<AuctionService>();
                var board = await auction.Read(live: true);
                await hub.Clients.Group(cup.ToString()).SendAsync("Changed", board, stop);
            }
            catch (Exception error) when (!stop.IsCancellationRequested)
            {
                logger.LogWarning(error, "Live auction broadcast failed for {CupId}. Requesting resync.", cup);
                try { await hub.Clients.Group(cup.ToString()).SendAsync("Changed", stop); }
                catch (Exception retry) when (!stop.IsCancellationRequested)
                {
                    logger.LogWarning(retry, "Viewers will resync on their next automatic check.");
                }
            }
        }
    }
}

using Api.Services;
using System.Net;
using System.Net.Http.Json;

namespace Tests;

public partial class RegistrationTests
{
    [Fact]
    public async Task LiveBidsAreBoundedAndClosedHistoryIsPaged()
    {
        await AddMember("owner", "Home");
        await AddMember("owner", "Away");
        await AddMember("player", "Sam");
        await Login(client, "Home");
        using var other = factory.CreateClient();
        await Login(other, "Away");
        (await admin.PutAsJsonAsync("/api/admin/auction-settings", new Api.AuctionRules(1500, 100, 50)))
            .EnsureSuccessStatusCode();
        const string root = "/api/auction";
        var player = Assert.Single((await admin.GetFromJsonAsync<Candidate[]>(root + "/players"))!);
        async Task<AuctionView> Live() => (await admin.GetFromJsonAsync<AuctionView>(root + "/live", ScoreJson))!;
        for (int round = 0; round < 11; round++)
        {
            (await admin.PostAsJsonAsync(root + "/start", new StartLot(player.Id))).EnsureSuccessStatusCode();
            var lot = (await Live()).Current!;
            var price = 0;
            if (round == 10)
            {
                for (int i = 0; i < 6; i++)
                {
                    var owner = i % 2 == 0 ? client : other;
                    (await owner.PostAsJsonAsync(root + "/bid", new LotCommand(lot.Id, price))).EnsureSuccessStatusCode();
                    price = 100 + i * 50;
                }
                Assert.Equal(new[] {350, 300, 250, 200}, (await Live()).Current!.Bids.Select(b => b.Amount));
            }
            (await admin.PostAsJsonAsync(root + "/close", new LotCommand(lot.Id, price))).EnsureSuccessStatusCode();
        }
        var last = Assert.Single((await Live()).History);
        Assert.Empty(last.Bids);
        var first = (await client.GetFromJsonAsync<AuctionHistory>(root + "/history", ScoreJson))!;
        var second = (await client.GetFromJsonAsync<AuctionHistory>(root + "/history?page=2", ScoreJson))!;
        Assert.True(first.HasMore);
        Assert.False(second.HasMore);
        Assert.Equal(10, first.Items.Count);
        Assert.Single(second.Items);
        Assert.Equal(11, first.Items.Concat(second.Items).Select(l => l.Id).Distinct().Count());
        Assert.Equal(last.Id, first.Items[0].Id);
        Assert.Equal(6, first.Items[0].Bids.Count);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(root + "/history?page=0")).StatusCode);
    }

    [Fact]
    public async Task StandingsRefreshWhenAnOwnerJoins()
    {
        Assert.Equal(0, (await Table()).GetProperty("rows").GetArrayLength());
        await AddMember("owner", "North");
        Assert.Equal(1, (await Table()).GetProperty("rows").GetArrayLength());
    }
}

public class CacheTests
{
    private class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task CacheSharesReadsAndDiscardsInvalidatedOrExpiredSnapshots()
    {
        var clock = new Clock();
        using var cache = new StandingsCache(clock);
        var count = 0;
        async Task<TableView> Load()
        {
            count++;
            await Task.Yield();
            return StandingsService.Calculate(new FixtureList([], []));
        }
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => cache.GetAsync(Load)));
        Assert.Equal(1, count);
        clock.Now = clock.Now.AddSeconds(11);
        await cache.GetAsync(Load);
        Assert.Equal(2, count);
        cache.Invalidate();
        await cache.GetAsync(async () =>
        {
            cache.Invalidate();
            return await Load();
        });
        await cache.GetAsync(Load);
        Assert.Equal(4, count);
    }
}

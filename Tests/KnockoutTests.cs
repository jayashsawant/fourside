using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Services;

namespace Tests;

public partial class RegistrationTests
{
    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    [InlineData(4, 0)]
    [InlineData(10, 6)]
    public async Task DirectKnockoutAdvancesOnlyWinnersAndByes(int count, int byes)
    {
        const string url = "/api/admin/fixtures/";
        for (int i = 0; i < count; i++) await AddMember("owner", $"Club{i}");
        var input = new ScheduleRequest(DateTimeOffset.UtcNow.AddHours(-4), "Park", 2, 1, 10, "DirectKnockout");
        var preview = await admin.PostAsJsonAsync(url + "preview", input);
        preview.EnsureSuccessStatusCode();
        var plan = (await preview.Content.ReadFromJsonAsync<FixturePlan>())!;
        Assert.Equal(byes, plan.Byes!.Count);
        Assert.Equal((count - byes) / 2, plan.Matches.Count);
        var request = new PublishRequest(input, plan.PreviewKey);
        (await admin.PostAsJsonAsync(url + "publish", request)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(url + "publish", request)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(url + "preview",
            input with { Format = "RoundRobin" })).StatusCode);
        await AddMember("owner", "LateClub");
        var advancing = plan.Byes.Select(t => t.Id).ToList();
        var expected = plan.Matches.SelectMany(m => new[] {m.Home.Id, m.Away.Id}).ToList();
        Assert.Equal(count, advancing.Concat(expected).Distinct().Count());
        for (int round = 0; round < 6; round++)
        {
            var state = await Table();
            Assert.Empty(state.GetProperty("rows").EnumerateArray());
            var games = state.GetProperty("playoffs").Deserialize<FixtureRow[]>(ScoreJson)!;
            var pending = games.Where(g => !g.Completed).ToList();
            Assert.NotEmpty(pending);
            Assert.Equal(expected.Order(), pending.SelectMany(m => new[] {m.Home.Id, m.Away.Id}).Order());
            foreach (var game in pending)
            {
                Assert.Equal(JsonValueKind.Null, (await Table()).GetProperty("nextStage").ValueKind);
                (await Clock(game.Id, "start")).EnsureSuccessStatusCode();
                Assert.Equal(HttpStatusCode.BadRequest, (await Clock(game.Id, "finish")).StatusCode);
                (await Clock(game.Id, "finish", 2, 3)).EnsureSuccessStatusCode();
                advancing.Add(game.Away.Id);
            }
            var table = await Table();
            if (advancing.Count == 1)
            {
                Assert.Equal(count - 1, games.Length);
                Assert.Equal(advancing.Single(), table.GetProperty("champion").GetProperty("id").GetGuid());
                return;
            }
            var slots = table.GetProperty("slots").EnumerateArray()
                .Select(s => s[0].GetProperty("id").GetGuid()).ToArray();
            Assert.Equal(advancing, slots);
            var next = Pairings(table, slots) with { Kickoff = DateTimeOffset.UtcNow.AddHours(-3 + round * 0.5) };
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(PlayoffUrl,
                next with { Seeds = slots.Reverse().ToArray() })).StatusCode);
            (await admin.PostAsJsonAsync(PlayoffUrl, next)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Conflict, (await Clock(pending[0].Id, "reopen")).StatusCode);
            expected = advancing;
            advancing = [];
        }
        Assert.Fail("The draw did not reach a champion.");
    }
}

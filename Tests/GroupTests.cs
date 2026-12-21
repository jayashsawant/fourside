using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Services;

namespace Tests;

public partial class RegistrationTests
{
    [Fact]
    public void GroupWinnersFaceOppositeRunnersUpWithIndependentTables()
    {
        var teams = Enumerable.Range(1, 6).Select(n => new FixtureTeam(Guid.NewGuid(), $"Team {n}")).ToList();
        FixtureRow Result(int pool, int a, int b) => new(Guid.NewGuid(), 1, teams[a], teams[b],
            DateTime.UtcNow, DateTime.UtcNow, "Park", true, Guid.NewGuid(), Started: true,
            HomeGoals: 1, GroupNumber: pool, QualifiersPerGroup: 2);
        var games = new List<FixtureRow>
        {
            Result(1, 0, 1), Result(1, 0, 2), Result(1, 1, 2),
            Result(2, 5, 4), Result(2, 5, 3), Result(2, 4, 3)
        };
        var table = StandingsService.Calculate(new(teams, games));
        Assert.Equal("SemiFinal", table.NextStage);
        Assert.All(table.Groups!, pool => Assert.Equal(new[] { 6, 3, 0 }, pool.Rows.Select(r => r.Points)));
        Assert.Equal(new[] { teams[0], teams[5], teams[1], teams[4] }, table.Slots.Select(s => s.Single()));
        games[0] = games[0] with { Started = false };
        var missing = StandingsService.Calculate(new(teams, games));
        Assert.Null(missing.NextStage);
        Assert.Equal(1, missing.Unscored);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(5, 1)]
    [InlineData(5, 2)]
    public async Task EqualGroupsQualifyAndPlayToAChampion(int groups, int places)
    {
        const string url = "/api/admin/fixtures/";
        for (int i = 0; i < 10; i++) await AddMember("owner", $"Side{i}");
        var input = new ScheduleRequest(DateTimeOffset.UtcNow.AddHours(-6), "Park", 2, 1, 30,
            "Groups", groups, places);
        foreach (var invalid in new[] {input with {GroupCount = 3}, input with {GroupCount = 1},
            input with {GroupCount = 10}, input with {QualifiersPerGroup = 3}})
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(url + "preview", invalid)).StatusCode);
        var preview = await admin.PostAsJsonAsync(url + "preview", input);
        preview.EnsureSuccessStatusCode();
        var plan = (await preview.Content.ReadFromJsonAsync<FixturePlan>())!;
        var size = 10 / groups;
        Assert.Equal(5 * (size - 1), plan.Matches.Count);
        var membership = new Dictionary<Guid, int>();
        foreach (var group in plan.Matches.GroupBy(m => m.GroupNumber!.Value))
        {
            var members = group.SelectMany(m => new[] { m.Home.Id, m.Away.Id }).Distinct().Order().ToArray();
            Assert.Equal(size, members.Length);
            foreach (var member in members) membership.Add(member, group.Key);
            foreach (var a in members)
                foreach (var b in members.Where(t => t.CompareTo(a) > 0))
                    Assert.Single(group, m => m.Home.Id == a && m.Away.Id == b || m.Home.Id == b && m.Away.Id == a);
        }
        Assert.Equal(10, membership.Count);
        var publish = new PublishRequest(input, plan.PreviewKey);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(url + "publish",
            publish with {Schedule = input with {QualifiersPerGroup = 3 - places}})).StatusCode);
        (await admin.PostAsJsonAsync(url + "publish", publish)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(url + "preview",
            input with {Format = "RoundRobin"})).StatusCode);
        await AddMember("owner", "Late");
        Assert.Equal(JsonValueKind.Null, (await Table()).GetProperty("nextStage").ValueKind);
        var games = (await client.GetFromJsonAsync<FixtureList>("/api/public/fixtures"))!.Matches;
        foreach (var game in games)
        {
            (await Clock(game.Id, "start")).EnsureSuccessStatusCode();
            (await Clock(game.Id, "finish")).EnsureSuccessStatusCode();
        }
        var table = await Table();
        var pools = table.GetProperty("groups").EnumerateArray().ToArray();
        Assert.Equal(groups, pools.Length);
        foreach (var pool in pools)
        {
            Assert.Equal(size, pool.GetProperty("rows").GetArrayLength());
            Assert.All(pool.GetProperty("rows").EnumerateArray(), row =>
                Assert.Equal(size - 1, row.GetProperty("points").GetInt32()));
        }
        var used = new HashSet<Guid>();
        int total = 0;
        for (int round = 0; round < 5; round++)
        {
            var slots = table.GetProperty("slots").EnumerateArray().ToArray();
            var ids = slots.Select(slot => slot.EnumerateArray().Select(t => t.GetProperty("id").GetGuid())
                .First(id => used.Add(id))).ToArray();
            used.Clear();
            var next = Pairings(table, ids) with { Kickoff = DateTimeOffset.UtcNow.AddHours(-4 + round * 0.5) };
            if (round == 0)
            {
                Assert.Equal(groups * places, ids.Length);
                Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(PlayoffUrl,
                    next with {Seeds = ids.Skip(1).Append(ids[0]).ToArray()})).StatusCode);
            }
            (await admin.PostAsJsonAsync(PlayoffUrl, next)).EnsureSuccessStatusCode();
            if (round == 0)
                Assert.Equal(HttpStatusCode.Conflict, (await Clock(games[0].Id, "reopen")).StatusCode);
            var knockouts = (await Table()).GetProperty("playoffs").Deserialize<FixtureRow[]>(ScoreJson)!;
            foreach (var match in knockouts.Where(m => !m.Completed))
            {
                if (round == 0) Assert.NotEqual(membership[match.Home.Id], membership[match.Away.Id]);
                (await Clock(match.Id, "start")).EnsureSuccessStatusCode();
                (await Clock(match.Id, "finish", 3, 2)).EnsureSuccessStatusCode();
                total++;
            }
            table = await Table();
            if (table.GetProperty("champion").ValueKind != JsonValueKind.Null) break;
        }
        Assert.Equal(groups * places - 1, total);
        Assert.Equal(JsonValueKind.Object, table.GetProperty("champion").ValueKind);
    }
}

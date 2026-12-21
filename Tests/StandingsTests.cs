using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Data;
using Api.Services;

namespace Tests;

public partial class RegistrationTests
{
    private const string PlayoffUrl = "/api/admin/playoffs";
    private Task<JsonElement> Table() => client.GetFromJsonAsync<JsonElement>("/api/public/standings");
    private async Task<Scoreboard> Board(Guid id) =>
        (await client.GetFromJsonAsync<Scoreboard>("/api/public/scores/" + id, ScoreJson))!;
    private async Task<HttpResponseMessage> Clock(Guid id, string action, int? home = null, int? away = null)
    {
        var board = await Board(id);
        return await admin.PostAsJsonAsync($"/api/scoring/{id}/clock/{action}",
            new ClockCommand(board.Version, home, away));
    }

    private static PlayoffRequest Pairings(JsonElement table, Guid[] seeds) =>
        new(table.GetProperty("version").GetString()!, seeds, DateTimeOffset.UtcNow.AddMinutes(-15), "Pitch", 2, 1);

    [Fact]
    public void LeaguePointsUseOnlyScoredResultsAndResolveSportingTies()
    {
        FixtureTeam a = new(Guid.NewGuid(), "A"), b = new(Guid.NewGuid(), "B"),
            c = new(Guid.NewGuid(), "C"), d = new(Guid.NewGuid(), "D");
        FixtureRow Game(FixtureTeam h, FixtureTeam v, int x, int y) =>
            new(Guid.NewGuid(), 1, h, v, DateTime.UtcNow, DateTime.UtcNow, "Park", true,
                Guid.NewGuid(), true, false, x, y);
        var games = new List<FixtureRow> { Game(a, b, 2, 1), Game(c, d, 1, 0),
            Game(b, d, 1, 1), Game(a, c, 1, 1), Game(a, d, 5, 0) with { Completed = false },
            Game(c, b, 0, 0) with { Started = false } };
        var table = StandingsService.Calculate(new([a, b, c, d], games));
        Assert.Equal(4, table.Played);
        Assert.Equal(1, table.Unscored);
        Assert.Null(table.NextStage);
        Assert.Equal(new[] { a, c, b, d }, table.Rows.Select(r => r.Team));
        Assert.Equal(new[] { 4, 4, 1, 1 }, table.Rows.Select(r => r.Points));
        Assert.Equal(new[] { 1, 1, -1, -1 }, table.Rows.Select(r => r.Difference));
        Assert.Equal(3, table.Rows[0].GoalsFor);
        Assert.Equal(2, table.Rows[0].GoalsAgainst);
        games[0] = Game(a, b, 2, 2);
        games[1] = Game(c, d, 0, 0);
        var drawn = StandingsService.Calculate(new([a, b, c, d], games));
        Assert.Equal(new[] { 1, 1, 3, 3 }, drawn.Rows.Select(r => r.Rank));
        games[0] = Game(a, b, 3, 2);
        games[1] = Game(c, d, 2, 0);
        Assert.Equal(c, StandingsService.Calculate(new([a,b,c,d], games)).Rows[0].Team);
    }

    [Theory]
    [InlineData(3, 2)]
    [InlineData(5, 4)]
    public void TiesAtTheCutoffRequireSelectionAndMissingPairingsBlockPublication(int count, int slots)
    {
        var teams = Enumerable.Range(1, count).Select(i => new FixtureTeam(Guid.NewGuid(), "FC " + i)).ToList();
        var games = FixtureService.RoundRobin(teams).Select(m => new FixtureRow(Guid.NewGuid(), m.Round, m.Home,
            m.Away, DateTime.UtcNow, DateTime.UtcNow, "Park", true, Guid.NewGuid(), Started: true)).ToList();
        var schedule = new FixtureList(teams, games);
        var complete = StandingsService.Calculate(schedule);
        Assert.Equal(slots, complete.Slots.Count);
        Assert.All(complete.Slots, slot => Assert.Equal(count, slot.Count));
        Assert.All(complete.Rows, row => Assert.Equal(1, row.Rank));
        games.RemoveAt(0);
        Assert.Null(StandingsService.Calculate(schedule).NextStage);
    }

    [Fact]
    public async Task TwoTeamsCanPlayFinalAndTiedPlayoffsRequireShootout()
    {
        var game = await PublishMatch();
        var id = game.Id;
        (await Clock(id, "start")).EnsureSuccessStatusCode();
        (await Clock(id, "finish")).EnsureSuccessStatusCode();
        var plan = Pairings(await Table(), [game.Away.Id, game.Home.Id]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(PlayoffUrl, plan)).StatusCode);
        (await Clock(id, "reopen")).EnsureSuccessStatusCode();
        Assert.Equal(0, (await Table()).GetProperty("played").GetInt32());
        (await Clock(id, "finish")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(PlayoffUrl, plan)).StatusCode);
        plan = Pairings(await Table(), plan.Seeds);
        (await admin.PostAsJsonAsync(PlayoffUrl, plan)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(PlayoffUrl, plan)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Clock(id, "reopen")).StatusCode);
        var last = (await Table()).GetProperty("playoffs")[0].Deserialize<FixtureRow>(ScoreJson)!;
        Assert.Equal(Stages.Final, last.Stage);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(
            $"/api/admin/fixtures/{last.Id}/completion", new CompletionRequest(last.Version, true))).StatusCode);
        (await Clock(last.Id, "start")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await Clock(last.Id, "finish")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Clock(last.Id, "finish", 2, 2)).StatusCode);
        (await Clock(last.Id, "finish", 3, 2)).EnsureSuccessStatusCode();
        Assert.Equal(game.Away.Id, (await Table()).GetProperty("champion").GetProperty("id").GetGuid());
        (await Clock(last.Id, "reopen")).EnsureSuccessStatusCode();
        Assert.Null((await Board(last.Id)).HomePenalties);
        Assert.Equal(JsonValueKind.Null, (await Table()).GetProperty("champion").ValueKind);
    }

    [Fact]
    public async Task TopFourPlayCrossedSemifinalsAndOnlyWinnersReachTheFinal()
    {
        foreach (var name in new[] { "Blue", "Green", "Red", "White" }) await AddMember("owner", name);
        var input = new ScheduleRequest(DateTimeOffset.UtcNow.AddHours(-2), "Park", 5, 2, 6);
        var preview = await admin.PostAsJsonAsync("/api/admin/fixtures/preview", input);
        var plan = await preview.Content.ReadFromJsonAsync<FixturePlan>();
        (await admin.PostAsJsonAsync("/api/admin/fixtures/publish",
            new PublishRequest(input, plan!.PreviewKey))).EnsureSuccessStatusCode();
        var schedule = (await client.GetFromJsonAsync<FixtureList>("/api/public/fixtures"))!;
        var teams = schedule.Teams.Select(t => t.Id).ToArray();
        foreach (var match in schedule.Matches)
        {
            (await Clock(match.Id, "start")).EnsureSuccessStatusCode();
            bool first = Array.IndexOf(teams, match.Home.Id) < Array.IndexOf(teams, match.Away.Id);
            var goal = new PlayCommand((await Board(match.Id)).Version, MatchAction.Goal,
                first ? match.Home.Id : match.Away.Id, null);
            (await admin.PostAsJsonAsync($"/api/scoring/{match.Id}/events", goal)).EnsureSuccessStatusCode();
            (await Clock(match.Id, "finish")).EnsureSuccessStatusCode();
        }
        var league = await Table();
        var rounds = Pairings(league, teams);
        var invalid = rounds with { Seeds = teams.Reverse().ToArray() };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(PlayoffUrl, invalid)).StatusCode);
        (await admin.PostAsJsonAsync(PlayoffUrl, rounds)).EnsureSuccessStatusCode();
        var semis = (await Table()).GetProperty("playoffs").Deserialize<FixtureRow[]>(ScoreJson)!;
        Assert.Equal(2, semis.Length);
        Assert.Equal(teams[0], semis[0].Home.Id);
        Assert.Equal(teams[3], semis[0].Away.Id);
        Assert.Equal(teams[1], semis[1].Home.Id);
        Assert.Equal(teams[2], semis[1].Away.Id);
        foreach (var match in semis)
        {
            Assert.Equal(JsonValueKind.Null, (await Table()).GetProperty("nextStage").ValueKind);
            (await Clock(match.Id, "start")).EnsureSuccessStatusCode();
            (await Clock(match.Id, "finish", 1, 3)).EnsureSuccessStatusCode();
        }
        var final = Pairings(await Table(), [teams[3], teams[2]]) with { Kickoff = DateTimeOffset.UtcNow.AddMinutes(-5) };
        (await admin.PostAsJsonAsync(PlayoffUrl, final)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Clock(semis[1].Id, "reopen")).StatusCode);
        var last = (await Table()).GetProperty("playoffs")[2].Deserialize<FixtureRow>(ScoreJson)!;
        (await Clock(last.Id, "start")).EnsureSuccessStatusCode();
        var winner = new PlayCommand((await Board(last.Id)).Version, MatchAction.Goal, last.Home.Id, null);
        (await admin.PostAsJsonAsync($"/api/scoring/{last.Id}/events", winner)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await Clock(last.Id, "finish", 1, 2)).StatusCode);
        (await Clock(last.Id, "finish")).EnsureSuccessStatusCode();
        var results = await Table();
        Assert.Equal(teams[3], results.GetProperty("champion").GetProperty("id").GetGuid());
        Assert.Equal(6, results.GetProperty("played").GetInt32());
        Assert.Equal(0, results.GetProperty("rows")[3].GetProperty("points").GetInt32());
    }
}

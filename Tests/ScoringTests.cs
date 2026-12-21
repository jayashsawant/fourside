using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Data;
using Api.Services;

namespace Tests;

public partial class RegistrationTests
{
    private const string Counters = "/api/admin/score-counters";
    private static readonly JsonSerializerOptions ScoreJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    private async Task<Guid> CreateCounter()
    {
        (await admin.PostAsJsonAsync(Counters, new NewCounter("ref@example.test", password))).EnsureSuccessStatusCode();
        var account = Assert.Single((await admin.GetFromJsonAsync<CounterRow[]>(Counters))!);
        Assert.True(account.Enabled);
        await Login(client, "ref");
        return account.Id;
    }

    private async Task<FixtureRow> PublishMatch(bool future = false)
    {
        await AddMember("owner", "East");
        await AddMember("owner", "West");
        var input = new ScheduleRequest(DateTimeOffset.UtcNow.AddHours(future ? 1 : -1), "Pitch", 20, 5, 1);
        var preview = await admin.PostAsJsonAsync("/api/admin/fixtures/preview", input);
        var plan = await preview.Content.ReadFromJsonAsync<FixturePlan>();
        (await admin.PostAsJsonAsync("/api/admin/fixtures/publish",
            new PublishRequest(input, plan!.PreviewKey))).EnsureSuccessStatusCode();
        return Assert.Single((await admin.GetFromJsonAsync<FixtureList>("/api/public/fixtures"))!.Matches);
    }

    [Fact]
    public async Task CounterManagementRequiresAdminAndInvalidatesOldLogins()
    {
        var id = await CreateCounter();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Counters)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(Counters,
            new NewCounter("ADMIN@example.test", password))).StatusCode);
        var access = $"{Counters}/{id}/access";
        (await admin.PutAsJsonAsync(access, new CounterAccess(false))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
        var request = new { email = "ref@example.test", password };
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync("/api/auth/login", request)).StatusCode);
        (await admin.PutAsJsonAsync(access, new CounterAccess(true))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
        await Login(client, "ref");
        (await admin.PutAsJsonAsync($"{Counters}/{id}/password", new CounterPassword(password + "2")))
            .EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
        (await admin.PostAsJsonAsync("/api/auth/login", new { request.email, password = password + "2" }))
            .EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task OnlyOfficialsCanStartAndMustWaitUntilKickoff()
    {
        var match = await PublishMatch(true);
        string start = $"/api/scoring/{match.Id}/clock/start";
        var command = new ClockCommand(match.Version);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(start, command)).StatusCode);
        await Login(client, "East");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(start, command)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(start, command)).StatusCode);
    }

    [Fact]
    public async Task LiveScoringProtectsHistoryClockAndFinalScore()
    {
        var match = await PublishMatch();
        var player = await AddMember("player", "Sana");
        (await admin.PutAsJsonAsync($"/api/admin/members/{player}/squad", new { franchiseId = match.Home.Id }))
            .EnsureSuccessStatusCode();
        await CreateCounter();
        using var viewer = factory.CreateClient();
        var path = $"/api/scoring/{match.Id}";
        async Task<Scoreboard> Read() => (await viewer.GetFromJsonAsync<Scoreboard>(
            "/api/public/scores/" + match.Id, ScoreJson))!;
        async Task<Scoreboard> Control(string action, HttpClient? official = null)
        {
            var command = new ClockCommand((await Read()).Version);
            (await (official ?? client).PostAsJsonAsync(path + "/clock/" + action, command)).EnsureSuccessStatusCode();
            return await Read();
        }
        var live = await Control("start");
        Assert.Equal("Live", live.Status);
        var players = await client.GetFromJsonAsync<SquadOption[]>(path + "/players");
        var id = Assert.Single(players!, p => p.Number != null).Id;
        var owner = Assert.Single(players!, p => p.Number == null && p.TeamId == match.Home.Id);
        var goal = new PlayCommand(live.Version, MatchAction.Goal, match.Home.Id, id);
        var events = path + "/events";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(events, goal with { TeamId = match.Away.Id })).StatusCode);
        (await client.PostAsJsonAsync(events, goal)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(events, goal)).StatusCode);
        var scored = await Read();
        Assert.Equal(1, scored.HomeGoals);
        var original = scored.Events.Single(e => e.Action == MatchAction.Goal);
        Assert.Equal("Sana", original.PlayerName);
        var ownerCard = goal with { Action = MatchAction.YellowCard, Version = scored.Version, PlayerId = owner.Id };
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(events, ownerCard with { TeamId = match.Away.Id })).StatusCode);
        (await client.PostAsJsonAsync(events, ownerCard)).EnsureSuccessStatusCode();
        scored = await Read();
        var booked = scored.Events.Single(e => e.PlayerId == owner.Id);
        Assert.Equal(owner.Name, booked.PlayerName);
        Assert.Null(booked.PlayerNumber);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(
            $"/api/admin/fixtures/{match.Id}/completion", new CompletionRequest(scored.Version, true))).StatusCode);
        foreach (var card in new[] { MatchAction.YellowCard, MatchAction.RedCard })
        {
            var command = goal with { Action = card, Version = (await Read()).Version };
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(events, command with { PlayerId = null })).StatusCode);
            (await client.PostAsJsonAsync(events, command)).EnsureSuccessStatusCode();
        }
        var paused = await Control("pause");
        Assert.Equal(paused.ElapsedMs, (await Read()).ElapsedMs);
        var correction = goal with { Version = paused.Version, TeamId = match.Away.Id, PlayerId = null };
        (await client.PutAsJsonAsync(events + "/" + original.Id, correction)).EnsureSuccessStatusCode();
        var updated = await Read();
        Assert.Equal(0, updated.HomeGoals);
        Assert.Equal(1, updated.AwayGoals);
        Assert.True(updated.Events.Single(e => e.Id == original.Id).Voided);
        var replacement = updated.Events.Single(e => e.ReplacesId == original.Id);
        Assert.Equal(original.ElapsedMs, replacement.ElapsedMs);
        (await client.PostAsJsonAsync(events + "/" + replacement.Id + "/void", new ClockCommand(updated.Version)))
            .EnsureSuccessStatusCode();
        await Control("resume");
        var final = await Control("finish");
        Assert.Equal("Finished", final.Status);
        Assert.Equal(0, final.AwayGoals);
        Assert.Equal(final.ElapsedMs, (await Read()).ElapsedMs);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(events, goal with { Version = final.Version })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path + "/clock/reopen", new ClockCommand(final.Version))).StatusCode);
        Assert.Equal("Paused", (await Control("reopen", admin)).Status);
    }
}

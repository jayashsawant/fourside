using Api.Data;
using Api.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Tests;

public partial class RegistrationTests
{
    private sealed class Outbox : IResetMail
    {
        public bool Ready => true;
        public string? LinkToken;
        public Task Send(string email, string token) { LinkToken = token; return Task.CompletedTask; }
    }
    private readonly Outbox outbox = new();

    [Fact]
    public async Task RecoveryAndActivity()
    {
        const string email = "admin@example.test";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/audit")).StatusCode);
        Assert.Contains("settings", await admin.GetStringAsync("/api/admin/audit"));
        (await client.PostAsJsonAsync("/api/auth/forgot", new {email})).EnsureSuccessStatusCode();
        Assert.NotNull(outbox.LinkToken);
        var input = new {email, token = outbox.LinkToken, password = password + "2"};
        (await client.PostAsJsonAsync("/api/auth/reset", input)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/reset", input)).StatusCode);
    }
    [Fact]
    public async Task LimitAndArchive()
    {
        await AddMember("owner", "North");
        var extra = await AddMember("owner","West",false);
        (await admin.PutAsJsonAsync("/api/admin/settings",new { squadSize=6, playingTeamSize=4, maxTeams=1, registrationOpen=false })).EnsureSuccessStatusCode();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var id = await db.Registrations.Where(x=>x.UserId==extra).Select(x=>x.Id).SingleAsync();
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsync($"/api/admin/registrations/{id}/approve",null)).StatusCode);
        var current = await db.Settings.Select(s=>s.TournamentId).SingleAsync();
        var input = new { current, name="Second edition", confirmation="ARCHIVE" };
        (await admin.PostAsJsonAsync("/api/admin/seasons",input)).EnsureSuccessStatusCode();
        Assert.Contains("North",await admin.GetStringAsync("/api/admin/seasons/"+current));
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync("/api/admin/seasons",input)).StatusCode);
    }
    [Fact]
    public async Task CorrectedProofRequiresAnotherReview()
    {
        var user = await AddMember("player", "Rhea", false);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var id = await db.Registrations.Where(r => r.UserId == user).Select(r => r.Id).SingleAsync();
        var review = $"/api/admin/registrations/{id}";
        (await admin.PostAsJsonAsync(review + "/reject", new { reason = "Unreadable proof" })).EnsureSuccessStatusCode();
        await Login(client, "Rhea");
        using var proof = new MultipartFormDataContent
        {
            { new StringContent("RETRY-12345"), "transactionId" },
            { new ByteArrayContent(png), "screenshot", "updated.png" }
        };
        (await client.PostAsync("/api/me/resubmit", proof)).EnsureSuccessStatusCode();
        var row = await db.Registrations.AsNoTracking().SingleAsync(r => r.Id == id);
        Assert.Equal(RegistrationStatus.Pending, row.Status);
        Assert.Null(row.RejectionReason);
        Assert.Null(row.ReviewedAt);
        Assert.Equal("RETRY-12345", row.TransactionId);
        (await admin.PostAsync(review + "/approve", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/me/resubmit", proof)).StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RedExclusionUsesPlayingTimeAndAllowsReturn(bool straight)
    {
        var match = await PublishMatch();
        var user = await AddMember("player", "Robin");
        (await admin.PutAsJsonAsync($"/api/admin/members/{user}/squad", new { franchiseId = match.Home.Id })).EnsureSuccessStatusCode();
        var path = $"/api/scoring/{match.Id}";
        async Task<Scoreboard> Read() => (await admin.GetFromJsonAsync<Scoreboard>("/api/public/scores/" + match.Id, ScoreJson))!;
        async Task Clock(string action) =>
            (await admin.PostAsJsonAsync(path + "/clock/" + action, new ClockCommand((await Read()).Version))).EnsureSuccessStatusCode();
        await Clock("start");
        var members = (await admin.GetFromJsonAsync<SquadOption[]>(path + "/players"))!.Where(p => p.TeamId == match.Home.Id).ToArray();
        var player = members[0].Id;
        var other = members[1].Id;
        async Task<HttpResponseMessage> Play(MatchAction action, Guid who, Guid? assist = null) =>
            await admin.PostAsJsonAsync(path + "/events", new PlayCommand((await Read()).Version, action, match.Home.Id, who, assist));
        if (!straight)
        {
            (await Play(MatchAction.YellowCard, player)).EnsureSuccessStatusCode();
            Assert.DoesNotContain((await Read()).Events, e => e.OutUntilMs.HasValue);
        }
        (await Play(straight ? MatchAction.RedCard : MatchAction.YellowCard, player)).EnsureSuccessStatusCode();
        await Clock("pause");
        var paused = await Read();
        var penalty = Assert.Single(paused.Events, e => e.OutUntilMs.HasValue);
        var until = penalty.ElapsedMs + 120_000;
        Assert.Equal(until, penalty.OutUntilMs);
        Assert.Equal(HttpStatusCode.BadRequest, (await Play(MatchAction.Goal, player)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Play(MatchAction.Goal, other, player)).StatusCode);
        Assert.Equal(paused.ElapsedMs, (await Read()).ElapsedMs);
        Assert.Equal(paused.Version, (await Read()).Version);
        (await Play(MatchAction.Goal, other)).EnsureSuccessStatusCode();
        // Advance the isolated paused match to the exact return boundary.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Fixtures.Where(f => f.Id == match.Id).ExecuteUpdateAsync(s => s.SetProperty(f => f.ElapsedMs, until - 1));
        Assert.Equal(HttpStatusCode.BadRequest, (await Play(MatchAction.Goal, player)).StatusCode);
        await db.Fixtures.Where(f => f.Id == match.Id).ExecuteUpdateAsync(s => s.SetProperty(f => f.ElapsedMs, until));
        (await Play(MatchAction.Goal, player)).EnsureSuccessStatusCode();
        await Clock("resume");
        await Clock("finish");
        var stats = (await admin.GetFromJsonAsync<JsonElement[]>("/api/public/statistics"))!.Single(p => p.GetProperty("id").GetGuid() == player);
        Assert.Equal(straight ? 0 : 2, stats.GetProperty("yellow").GetInt32());
        Assert.Equal(1, stats.GetProperty("red").GetInt32());
        Assert.Equal(1, stats.GetProperty("goals").GetInt32());
        async Task<HttpResponseMessage> Award(Guid recipient) =>
            await admin.PutAsJsonAsync(path + "/award", new { version = (await Read()).Version, playerId = recipient });
        (await Award(other)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await Award(player)).StatusCode);
        Assert.Equal(other, (await Read()).AwardId);
        await Clock("reopen");
        (await admin.PostAsJsonAsync(path + "/events/" + penalty.Id + "/void", new ClockCommand((await Read()).Version))).EnsureSuccessStatusCode();
        Assert.DoesNotContain((await Read()).Events, e => e.OutUntilMs.HasValue);
        await Clock("finish");
        (await Award(player)).EnsureSuccessStatusCode();
        Assert.Equal(player, (await Read()).AwardId);
    }

    [Theory]
    [InlineData(MatchAction.RedCard, 1, false)]
    [InlineData(MatchAction.YellowCard, 2, false)]
    [InlineData(MatchAction.YellowCard, 1, false)]
    public async Task CardsDoNotCarryToNextTeamMatch(MatchAction action, int count, bool suspended)
    {
        var game = await PublishMatch();
        var path = "/api/scoring/" + game.Id;
        var lineup = await admin.GetFromJsonAsync<JsonElement>($"/api/lineups/{game.Id}/{game.Home.Id}");
        var id = lineup.GetProperty("players")[0].GetProperty("id").GetGuid();
        async Task<Guid> Version() => (await admin.GetFromJsonAsync<JsonElement>("/api/public/scores/" + game.Id)).GetProperty("version").GetGuid();
        (await admin.PostAsJsonAsync(path + "/clock/start", new ClockCommand(await Version()))).EnsureSuccessStatusCode();
        for (var i = 0; i < count; i++)
            (await admin.PostAsJsonAsync(path + "/events", new PlayCommand(await Version(), action, game.Home.Id, id))).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync(path + "/clock/finish", new ClockCommand(await Version()))).EnsureSuccessStatusCode();
        using var scope = factory.Services.CreateScope();
        var day = scope.ServiceProvider.GetRequiredService<MatchDayService>();
        var next = new Fixture { HomeId = game.Away.Id, AwayId = game.Home.Id };
        var roster = await day.Roster(next);
        Assert.Equal(suspended, roster.Single(p => p.Id == id).Suspended);
    }

    [Fact]
    public async Task AttendanceAndReplacement()
    {
        await AddMember("owner","Red");
        var a = await AddMember("player","Amy");
        var b = await AddMember("player","Beth");
        var team = (await admin.GetFromJsonAsync<Api.TeamList>("/api/admin/squads"))!.Squads.Single().Id;
        (await admin.PutAsJsonAsync($"/api/admin/members/{a}/squad", new {franchiseId=team})).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/admin/attendance/{b}",true)).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/admin/replace",new Replacement(a,b,team))).EnsureSuccessStatusCode();
        var people = await admin.GetFromJsonAsync<JsonElement>("/api/admin/attendance");
        Assert.Equal(3, people.GetArrayLength());
        Assert.True(people.EnumerateArray().Single(p=>p.GetProperty("userId").GetGuid()==a).GetProperty("withdrawn").GetBoolean());
        Assert.Equal(team,people.EnumerateArray().Single(p=>p.GetProperty("userId").GetGuid()==b).GetProperty("team").GetGuid());
    }
    [Fact]
    public async Task MatchSelectionAndLeaders()
    {
        var fixture = await PublishMatch();
        for (var i=0; i<3; i++)
        {
            var id = await AddMember("player","Starter"+i);
            (await admin.PutAsJsonAsync($"/api/admin/members/{id}/squad",new {franchiseId=fixture.Home.Id})).EnsureSuccessStatusCode();
        }
        var sheet = $"/api/lineups/{fixture.Id}/{fixture.Home.Id}";
        var choices = await admin.GetFromJsonAsync<JsonElement>(sheet);
        var ids = choices.GetProperty("players").EnumerateArray().Select(x=>x.GetProperty("id").GetGuid()).ToArray();
        (await admin.PutAsJsonAsync(sheet,new MatchSelection(fixture.Version,ids,ids[0],ids[1]))).EnsureSuccessStatusCode();
        var path = "/api/scoring/"+fixture.Id;
        async Task<Guid> Version() => (await admin.GetFromJsonAsync<JsonElement>("/api/public/scores/"+fixture.Id)).GetProperty("version").GetGuid();
        (await admin.PostAsJsonAsync(path+"/clock/start",new ClockCommand(await Version()))).EnsureSuccessStatusCode();
        var goal = new PlayCommand(await Version(),MatchAction.Goal,fixture.Home.Id,ids[0],ids[1]);
        Assert.Equal(HttpStatusCode.BadRequest,(await admin.PostAsJsonAsync(path+"/events",goal with {AssistId=ids[0]})).StatusCode);
        (await admin.PostAsJsonAsync(path+"/events",goal)).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync(path+"/clock/finish",new ClockCommand(await Version()))).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync(path+"/award",new {version=await Version(),playerId=ids[1]})).EnsureSuccessStatusCode();
        var rows = await client.GetFromJsonAsync<JsonElement[]>("/api/public/statistics");
        Assert.Equal(4,rows!.Length);
        var keeper = rows.Single(x=>x.GetProperty("id").GetGuid()==ids[1]);
        foreach(var key in new[]{"assists","cleanSheets","awards","goalkeeperMatches"}) Assert.Equal(1,keeper.GetProperty(key).GetInt32());
        Assert.Equal(0, keeper.GetProperty("goalsConceded").GetInt32());
        Assert.Equal(ids[1], Assert.Single(rows, r => r.GetProperty("goldenGloveLeader").GetBoolean()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task GoldenGloveUsesFewestTotalGoalsOnlyInMatchesPlayedInGoal()
    {
        var game = await PublishMatch();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var league = await db.Fixtures.SingleAsync();
        var home = new Selection(Guid.NewGuid(), "Home keeper", 1, game.Home.Id, "Forward", true, false, true);
        var away = new Selection(Guid.NewGuid(), "Away keeper", 2, game.Away.Id, "Goalkeeper", true, false, true);
        var field = new Selection(Guid.NewGuid(), "Outfield", 3, game.Home.Id, "Goalkeeper", true, false, false);
        var now = DateTime.UtcNow;
        MatchEvent Goal(Guid side) => new() { Action = MatchAction.Goal, TeamId = side, RecordedAt = now };
        league.Sheet = JsonSerializer.Serialize(new[] { home, away, field });
        league.StartedAt = now;
        league.Completed = true;
        league.Events.Add(Goal(home.TeamId));
        league.Events.Add(Goal(home.TeamId));
        var removed = Goal(away.TeamId);
        removed.VoidedAt = now;
        league.Events.Add(removed);
        db.Set<MatchEvent>().AddRange(league.Events);
        var final = new Fixture
        {
            Stage = Stages.Final, TournamentId = league.TournamentId, HomeId = home.TeamId, AwayId = away.TeamId,
            StartedAt = now, Completed = true, Kickoff = now, EndsAt = now.AddMinutes(10),
            Sheet = JsonSerializer.Serialize(new[] { home, away, field }),
            Events = [Goal(away.TeamId), Goal(away.TeamId), Goal(away.TeamId), Goal(home.TeamId)]
        };
        db.Fixtures.Add(final);
        await db.SaveChangesAsync();
        Task<List<PlayerStats>> Stats() => new StatisticsService(db).Leaders();
        var tied = await Stats();
        Assert.Equal(2, tied.Count(p => p.GoldenGloveLeader));
        Assert.All(tied.Where(p => p.GoldenGloveLeader), p => Assert.Equal(3, p.GoalsConceded));
        Assert.False(tied.Single(p => p.Id == field.Id).GoldenGloveLeader);
        var extra = Goal(away.TeamId);
        extra.FixtureId = final.Id;
        db.Set<MatchEvent>().Add(extra);
        await db.SaveChangesAsync();
        var results = await Stats();
        var winner = Assert.Single(results, p => p.GoldenGloveLeader);
        Assert.Equal(away.Id, winner.Id);
        Assert.Equal(2, winner.GoalkeeperMatches);
        Assert.Equal(3, winner.GoalsConceded);
        Assert.Equal(0, winner.CleanSheets);
        Assert.Equal(1, results.Single(p => p.Id == home.Id).CleanSheets);
    }
    [Fact]
    public async Task DelayAndWalkover()
    {
        var f = await PublishMatch();
        (await admin.PutAsJsonAsync($"/api/admin/fixtures/{f.Id}/delay",new {f.Version,minutes=5})).EnsureSuccessStatusCode();
        var row = (await client.GetFromJsonAsync<FixtureList>("/api/public/fixtures"))!.Matches.Single();
        Assert.Equal(f.Kickoff.AddMinutes(5),row.Kickoff);
        (await admin.PostAsJsonAsync($"/api/scoring/{f.Id}/clock/away-walkover",new ClockCommand(row.Version))).EnsureSuccessStatusCode();
        var final = (await client.GetFromJsonAsync<FixtureList>("/api/public/fixtures"))!.Matches.Single();
        Assert.Equal(3,final.AwayGoals);
        Assert.Equal(0,final.HomeGoals);
        Assert.Empty((await client.GetFromJsonAsync<JsonElement[]>("/api/public/statistics"))!);
        (await admin.PostAsJsonAsync($"/api/scoring/{f.Id}/clock/reopen",new ClockCommand(final.Version))).EnsureSuccessStatusCode();
        var reopened = (await client.GetFromJsonAsync<FixtureList>("/api/public/fixtures"))!.Matches.Single();
        Assert.False(reopened.Started);
        Assert.Null(reopened.WalkoverWinner);
    }
    [Fact]
    public async Task PublicClubsHideContactDetailsAndImagesByDefault()
    {
        await AddMember("owner","Frost");
        var player = await AddMember("player","Nova");
        var club=(await admin.GetFromJsonAsync<Api.TeamList>("/api/admin/squads"))!.Squads.Single();
        (await admin.PutAsJsonAsync($"/api/admin/members/{player}/squad",new {franchiseId=club.Id})).EnsureSuccessStatusCode();
        var json = await client.GetStringAsync("/api/public/clubs");
        Assert.Contains("Nova",json);
        Assert.DoesNotContain("9876543210",json);
        Assert.DoesNotContain("@",json);
        Assert.DoesNotContain(player.ToString(),json);
        await Login(client,"Nova");
        using var data = new MultipartFormDataContent { { new ByteArrayContent(png), "image", "logo.png" } };
        (await client.PutAsync("/api/me/entry/image",data)).EnsureSuccessStatusCode();
        var id = JsonDocument.Parse(json).RootElement[0].GetProperty("players")[0].GetProperty("id").GetGuid();
        var path = $"/api/public/clubs/{id}/image";
        Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync(path)).StatusCode);
        (await client.PutAsJsonAsync("/api/me/visibility",true)).EnsureSuccessStatusCode();
        (await client.GetAsync(path)).EnsureSuccessStatusCode();
    }
}

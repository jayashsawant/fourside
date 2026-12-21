using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Services;

namespace Tests;

public partial class RegistrationTests
{
    private const string CalendarPath = "/api/admin/fixtures/";
    private static readonly DateTimeOffset Morning = new(2025, 1, 5, 9, 0, 0, TimeSpan.FromHours(5.5));

    private async Task<FixturePlan> PreviewCalendar(ScheduleRequest input)
    {
        var response = await admin.PostAsJsonAsync(CalendarPath + "preview", input);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<FixturePlan>())!;
    }

    private async Task PublishCalendar(ScheduleRequest input, FixturePlan plan) =>
        (await admin.PostAsJsonAsync(CalendarPath + "publish", new PublishRequest(input, plan.PreviewKey)))
            .EnsureSuccessStatusCode();

    [Theory]
    [InlineData(5)]
    [InlineData(10)]
    public async Task FixtureGapsSurviveSchedulingAndEdits(int gap)
    {
        for (int i = 0; i < 4; i++) await AddMember("owner", $"BreakTeam{i}");
        var input = new ScheduleRequest(Morning, "Trikoni", 7, gap, TournamentDays: 1);
        var plan = await PreviewCalendar(input);
        Assert.Equal(Morning.UtcDateTime.AddMinutes(7 + gap), plan.Matches[1].Kickoff);
        Assert.Equal(gap, plan.Calendar!.BreakMinutes);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(CalendarPath + "preview",
            input with { BreakMinutes = 6 })).StatusCode);
        await PublishCalendar(input, plan);
        var matches = (await client.GetFromJsonAsync<FixtureList>("/api/public/fixtures"))!.Matches;
        var first = matches[0];
        var url = CalendarPath + first.Id;
        var edit = new RescheduleRequest(first.Version, Morning.AddMinutes(1), "Trikoni", 7);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(url, edit)).StatusCode);
        (await admin.PutAsJsonAsync(url, edit with { Kickoff = Morning })).EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData("RoundRobin", 45, 48)]
    [InlineData("Groups", 20, 23)]
    [InlineData("DirectKnockout", 2, 9)]
    public async Task ScheduleBalancesTheWholeEventAndReservesLaterRounds(string format, int count, int total)
    {
        for (int i = 0; i < 10; i++) await AddMember("owner", $"DayTeam{i}");
        var input = new ScheduleRequest(Morning, "Main", 10, 5, Format: format,
            GroupCount: 2, QualifiersPerGroup: 2, TournamentDays: 2);
        var plan = await PreviewCalendar(input);
        Assert.Equal(count, plan.Matches.Count);
        var times = plan.Calendar!.Kickoffs;
        Assert.Equal(total, times.Length);
        Assert.Equal(Morning.UtcDateTime.AddDays(1), times[(total + 1) / 2]);
        Assert.Equal(times.Take(count), plan.Matches.Select(m => m.Kickoff));
        Assert.Equal(Morning.UtcDateTime.AddMinutes((total - 1) * 15),
            (await PreviewCalendar(input with { TournamentDays = 1 })).Calendar!.Kickoffs.Last());
        foreach (var invalid in new[] { input with { TournamentDays = 3 }, input with { TournamentDays = 0 },
            input with { FirstKickoff = Morning.AddHours(14.5) } })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(CalendarPath + "preview", invalid)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(CalendarPath + "publish",
            new PublishRequest(input with { TournamentDays = 1 }, plan.PreviewKey))).StatusCode);
    }

    [Fact]
    public async Task ChangingDatesPreservesOpponentsAndRejectsStaleOrStartedMoves()
    {
        foreach (string name in new[] { "Blue", "Gold", "Red", "Black" }) await AddMember("owner", name);
        var input = new ScheduleRequest(Morning, "Main", 15, 5, TournamentDays: 1);
        await PublishCalendar(input, await PreviewCalendar(input));
        async Task<FixtureList> List() => (await client.GetFromJsonAsync<FixtureList>("/api/public/fixtures"))!;
        var before = await List();
        var move = input with { Format = "Reschedule", FirstKickoff = Morning.AddDays(2), TournamentDays = 2, Venue = "East" };
        var stale = await PreviewCalendar(move);
        var game = before.Matches[0];
        var edit = new RescheduleRequest(game.Version, Morning.AddDays(1), "New", 12);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(CalendarPath + game.Id, edit)).StatusCode);
        (await admin.PutAsJsonAsync(CalendarPath + game.Id, edit with { Kickoff = Morning })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(CalendarPath + "publish",
            new PublishRequest(move, stale.PreviewKey))).StatusCode);
        await PublishCalendar(move, await PreviewCalendar(move));
        var after = await List();
        Assert.Equal(before.Matches.Select(m => (m.Id, m.Home, m.Away)), after.Matches.Select(m => (m.Id, m.Home, m.Away)));
        Assert.All(after.Matches, m => Assert.Equal("East", m.Venue));
        Assert.Equal(Morning.UtcDateTime.AddDays(3), after.Matches[5].Kickoff);
        (await Clock(game.Id, "start")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(CalendarPath + "preview", move)).StatusCode);
    }

    [Fact]
    public async Task PlayoffsUseReservedTimesAcrossMidnightWithoutExtraDays()
    {
        for (int i = 0; i < 5; i++) await AddMember("owner", $"Play{i}");
        var input = new ScheduleRequest(Morning, "Main", 10, 5, Format: "DirectKnockout", TournamentDays: 2);
        await PublishCalendar(input, await PreviewCalendar(input));
        var first = (await client.GetFromJsonAsync<FixtureList>("/api/public/fixtures"))!.Matches.Single();
        (await Clock(first.Id, "start")).EnsureSuccessStatusCode();
        (await Clock(first.Id, "finish", 2, 1)).EnsureSuccessStatusCode();
        var table = await Table();
        var seeds = table.GetProperty("slots").EnumerateArray().Select(s => s[0].GetProperty("id").GetGuid()).ToArray();
        var start = Morning.AddMinutes(15);
        var next = new PlayoffRequest(table.GetProperty("version").GetString()!, seeds, start, "Main", 10, 5, true);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(PlayoffUrl,
            next with { UsePlan = false, Kickoff = Morning.AddDays(2) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(PlayoffUrl,
            next with { UsePlan = false, Kickoff = start.AddMinutes(-1) })).StatusCode);
        (await admin.PostAsJsonAsync(PlayoffUrl, next)).EnsureSuccessStatusCode();
        var games = (await client.GetFromJsonAsync<FixtureList>("/api/public/fixtures"))!.Matches;
        Assert.Equal(start.UtcDateTime, games[1].Kickoff);
        Assert.Equal(Morning.UtcDateTime.AddDays(1), games[2].Kickoff);
    }
}

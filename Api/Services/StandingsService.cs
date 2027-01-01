using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text.Json;
using Api.Data;
using Microsoft.AspNetCore.SignalR;

namespace Api.Services;

public class Standing(FixtureTeam team)
{
    public FixtureTeam Team { get; } = team;
    public int Rank { get; set; }
    public int Played => Won + Drawn + Lost;
    public int Won { get; private set; }
    public int Drawn { get; private set; }
    public int Lost { get; private set; }
    public int GoalsFor { get; private set; }
    public int GoalsAgainst { get; private set; }
    public int Difference => GoalsFor - GoalsAgainst;
    public int Points => Won * 3 + Drawn;
    public int? Seed { get; set; }

    public void Add(int scored, int conceded)
    {
        GoalsFor += scored;
        GoalsAgainst += conceded;
        if (scored > conceded) Won++;
        else if (scored < conceded) Lost++;
        else Drawn++;
    }
}

public record TableView(List<Standing> Rows, int Total, int Scheduled, int Played, int Unscored,
    List<FixtureRow> Playoffs, FixtureTeam? Champion, string? NextStage, List<List<FixtureTeam>> Slots,
    DateTime? EarliestKickoff, string Version, List<FixtureTeam>? KnockoutByes = null,
    List<GroupTable>? Groups = null, int? QualifiersPerGroup = null, int OpeningByes = 0,
    FixtureCalendar? Calendar = null, DateTime[]? NextKickoffs = null);
public record PlayoffRequest([Required] string Version, [Required] Guid[] Seeds, DateTimeOffset Kickoff,
    [Required, MaxLength(150)] string Venue, [Range(1, 240)] int MatchMinutes, [Range(0, 240)] int BreakMinutes,
    bool UsePlan = false);

public class StandingsService(AppDbContext db, FixtureService fixtures, IHubContext<ScoreHub> hub, StandingsCache cache)
{
    internal static FixtureTeam? Winner(FixtureRow game)
    {
        if (!game.Completed || !game.Started) return null;
        if (game.HomeGoals != game.AwayGoals)
            return game.HomeGoals > game.AwayGoals ? game.Home : game.Away;
        if (game.HomePenalties == null || game.AwayPenalties == null || game.HomePenalties == game.AwayPenalties)
            return null;
        return game.HomePenalties > game.AwayPenalties ? game.Home : game.Away;
    }

    public Task<TableView> Read() => db.CupId == Guid.Empty ? cache.GetAsync(Fresh) : cache.ForCup(db.CupId, Fresh);
    private async Task<TableView> Fresh()
    {
        var schedule = await fixtures.List(null);
        var table = Calculate(schedule);
        return table with
        {
            Calendar = schedule.Calendar,
            EarliestKickoff = table.EarliestKickoff?.AddMinutes(schedule.Calendar?.BreakMinutes ?? 0),
            NextKickoffs = FixturePlanner.NextTimes(schedule, table)
        };
    }

    public static TableView Calculate(FixtureList schedule)
    {
        var league = schedule.Matches.Where(m => m.Stage == Stages.League).ToList();
        var version = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            teams = schedule.Teams.OrderBy(t => t.Id), games = schedule.Matches.OrderBy(m => m.Id).Select(m => m.Version)
        })));
        if (league.Count == 0 && schedule.Matches.Count > 0) return Knockout.Calculate(schedule, version);
        if (league.Any(m => m.GroupNumber != null)) return GroupStage.Calculate(schedule, league, version);
        return League(schedule.Teams, league, schedule.Matches, version);
    }

    internal static TableView League(List<FixtureTeam> teams, List<FixtureRow> league,
        List<FixtureRow> matches, string version)
    {
        var semis = matches.Where(m => m.Stage == Stages.SemiFinal).OrderBy(m => m.Round).ToList();
        var final = matches.SingleOrDefault(m => m.Stage == Stages.Final);
        var playoffs = new List<FixtureRow>(semis);
        if (final != null) playoffs.Add(final);

        // Publishing locks the qualifying field. Later registrations cannot change it.
        if (playoffs.Count > 0)
        {
            var participants = league.SelectMany(m => new[] { m.Home.Id, m.Away.Id }).ToHashSet();
            teams = teams.Where(t => participants.Contains(t.Id)).ToList();
        }
        var stats = teams.ToDictionary(t => t.Id, t => new Standing(t));
        var played = 0;
        foreach (var match in league.Where(m => m.Completed && m.Started))
        {
            stats[match.Home.Id].Add(match.HomeGoals, match.AwayGoals);
            stats[match.Away.Id].Add(match.AwayGoals, match.HomeGoals);
            played++;
        }

        // Recover the confirmed seeds from the published pairings, even if a club is renamed.
        if (semis.Count == 2)
        {
            stats[semis[0].Home.Id].Seed = 1;
            stats[semis[1].Home.Id].Seed = 2;
            stats[semis[1].Away.Id].Seed = 3;
            stats[semis[0].Away.Id].Seed = 4;
        }
        else if (final != null)
        {
            stats[final.Home.Id].Seed = 1;
            stats[final.Away.Id].Seed = 2;
        }

        var rows = stats.Values.OrderByDescending(r => r.Points).ThenByDescending(r => r.Difference)
            .ThenByDescending(r => r.GoalsFor).ThenBy(r => r.Seed ?? int.MaxValue)
            .ThenBy(r => r.Team.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Team.Id).ToList();
        var rank = 1;
        foreach (var tied in rows.GroupBy(r => (r.Points, r.Difference, r.GoalsFor)))
        {
            foreach (var row in tied) row.Rank = rank;
            rank += tied.Count();
        }

        var total = teams.Count * (teams.Count - 1) / 2;
        string? next = null;
        var slots = new List<List<FixtureTeam>>();
        if (total > 0 && played == total && playoffs.Count == 0)
        {
            next = teams.Count >= 4 ? Stages.SemiFinal : Stages.Final;
            // Do not silently decide qualification using alphabetical order.
            foreach (var place in rows.Take(teams.Count >= 4 ? 4 : 2))
                slots.Add(rows.Where(r => r.Rank == place.Rank).Select(r => r.Team).ToList());
        }
        else if (final == null && semis.Count == 2 && semis.All(m => Winner(m) != null))
        {
            next = Stages.Final;
            foreach (var match in semis) slots.Add([Winner(match)!]);
        }
        return new(rows, total, league.Count, played, league.Count(m => m.Completed && !m.Started),
            playoffs, final == null ? null : Winner(final), next, slots,
            matches.Max(m => (DateTime?)m.EndsAt), version);
    }

    public async Task Publish(PlayoffRequest request)
    {
        FixtureService.ValidateTime(request.Kickoff);
        await using var tx = await db.Database.BeginTransactionAsync();
        await fixtures.LockSchedule();
        var table = await Fresh();
        if (table.NextStage == null || table.Version != request.Version)
            throw new RequestError("Results or fixtures changed. Review the latest standings before publishing.", 409);
        var seeds = request.Seeds;
        if (seeds.Length != table.Slots.Count || seeds.Distinct().Count() != seeds.Length ||
            seeds.Where((id, index) => !table.Slots[index].Any(t => t.Id == id)).Any())
            throw new RequestError("Choose each team once, within its tied places.");
        var start = request.Kickoff.UtcDateTime;
        if (table.Calendar is { } calendar && request.BreakMinutes != calendar.BreakMinutes)
            throw new RequestError($"Keep the tournament break of {calendar.BreakMinutes} minutes.");
        if (start < table.EarliestKickoff)
            throw new RequestError("Allow the break after the last match of the previous stage.");
        var tournament = await fixtures.Tournament();
        var byes = seeds.Take(table.OpeningByes).ToArray();
        var playing = seeds.Skip(byes.Length).ToArray();
        if (request.UsePlan && (table.Calendar == null || table.NextKickoffs?.Length != playing.Length / 2
            || request.MatchMinutes != table.Calendar.MatchMinutes || start != table.NextKickoffs[0]))
            throw new RequestError("The reserved times changed. Refresh the schedule.", 409);
        for (var i = 0; i < playing.Length / 2; i++)
        {
            if (request.UsePlan) start = table.NextKickoffs![i];
            if (table.Calendar != null && !table.Calendar.Contains(start, start.AddMinutes(request.MatchMinutes)))
                throw new RequestError("Keep all playoff matches within the tournament dates and finish by midnight IST.");
            db.Fixtures.Add(new Fixture
            {
                TournamentId = tournament, Stage = table.NextStage, Round = i + 1,
                HomeId = playing[i], AwayId = playing[playing.Length - 1 - i],
                KnockoutByes = i == 0 && byes.Length > 0 ? byes : null,
                Kickoff = start, EndsAt = start.AddMinutes(request.MatchMinutes),
                Venue = FixtureService.Clean(request.Venue)
            });
            start = start.AddMinutes(request.MatchMinutes + request.BreakMinutes);
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        cache.Invalidate();
        await hub.Clients.Group(db.CupId.ToString()).SendAsync("ScoreChanged", Guid.Empty);
    }
}

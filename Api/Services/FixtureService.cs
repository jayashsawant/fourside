using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text.Json;
using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

public record ScheduleRequest(DateTimeOffset FirstKickoff, [Required, MaxLength(150)] string Venue,
    [Range(1, 240)] int MatchMinutes, [Range(0, 240)] int BreakMinutes, [Range(1, 100)] int? MatchesPerDay = null,
    [Required] string Format = "RoundRobin", int? GroupCount = null, int? QualifiersPerGroup = null,
    [Range(1, 2)] int? TournamentDays = null, Dictionary<Guid, int>? Draw = null);
public record PublishRequest([Required] ScheduleRequest Schedule, [Required] string PreviewKey);
public record RescheduleRequest(Guid Version, DateTimeOffset Kickoff,
    [Required, MaxLength(150)] string Venue, [Range(1, 240)] int MatchMinutes);
public record CompletionRequest(Guid Version, bool Completed);
public record FixtureTeam(Guid Id, string Name);
public record FixtureRow(Guid Id, int Round, FixtureTeam Home, FixtureTeam Away, DateTime Kickoff,
    DateTime EndsAt, string Venue, bool Completed, Guid Version,
    bool Started = false, bool Running = false, int HomeGoals = 0, int AwayGoals = 0,
    string Stage = Stages.League, int? HomePenalties = null, int? AwayPenalties = null,
    Guid[]? KnockoutByes = null, int? GroupNumber = null, int? QualifiersPerGroup = null,
    Guid? WalkoverWinner = null, DateTime? FinishedAt = null);
public record FixturePlan(string PreviewKey, List<FixtureRow> Matches, List<FixtureTeam>? Byes = null,
    FixtureCalendar? Calendar = null);
public record FixtureList(List<FixtureTeam> Teams, List<FixtureRow> Matches, FixtureCalendar? Calendar = null);

public class FixtureService(AppDbContext db, StandingsCache cache)
{
    internal async Task<Guid> Tournament() => await db.Settings.Select(s => s.TournamentId).SingleAsync();

    private Task<List<FixtureTeam>> Teams() => db.Franchises.OrderBy(t => t.Name).ThenBy(t => t.Id)
        .Select(t => new FixtureTeam(t.Id, t.Name)).ToListAsync();

    public async Task<FixtureList> List(Guid? teamId)
    {
        var tournament = await Tournament();
        var matches = await db.Fixtures.Where(f => f.TournamentId == tournament &&
                (teamId == null || f.HomeId == teamId || f.AwayId == teamId))
            .OrderBy(f => f.Kickoff).ThenBy(f => f.Round).ThenBy(f => f.Id)
            .Select(f => new FixtureRow(f.Id, f.Round, new FixtureTeam(f.HomeId, f.Home.Name),
                new FixtureTeam(f.AwayId, f.Away.Name),
                // SQLite strips DateTime.Kind. Return explicit UTC on every provider.
                DateTime.SpecifyKind(f.Kickoff, DateTimeKind.Utc), DateTime.SpecifyKind(f.EndsAt, DateTimeKind.Utc),
                f.Venue, f.Completed, f.Version,
                f.StartedAt != null, f.RunningSince != null,
                f.WalkoverWinner == f.HomeId ? 3 : f.Events.Count(e => e.Action == MatchAction.Goal && e.TeamId == f.HomeId && e.VoidedAt == null),
                f.WalkoverWinner == f.AwayId ? 3 : f.Events.Count(e => e.Action == MatchAction.Goal && e.TeamId == f.AwayId && e.VoidedAt == null),
                f.Stage, f.HomePenalties, f.AwayPenalties, f.KnockoutByes, f.GroupNumber, f.QualifiersPerGroup, f.WalkoverWinner, f.FinishedAt))
            .ToListAsync();
        var calendar = await db.Tournaments.Where(t => t.Id == tournament).Select(t => t.Calendar).SingleAsync();
        return new(await Teams(), matches, calendar);
    }

    // Fix the first team and rotate the others. An empty slot gives one team a bye.
    public static IEnumerable<(int Round, FixtureTeam Home, FixtureTeam Away)> RoundRobin(List<FixtureTeam> teams)
    {
        var wheel = new List<FixtureTeam?>(teams);
        if (wheel.Count % 2 != 0) wheel.Add(null);
        for (int round = 1; round < wheel.Count; round++)
        {
            for (int i = 0; i < wheel.Count / 2; i++)
            {
                var left = wheel[i];
                var right = wheel[wheel.Count - 1 - i];
                if (left == null || right == null) continue;
                yield return round % 2 == 0 ? (round, right, left) : (round, left, right);
            }
            var last = wheel[^1];
            wheel.RemoveAt(wheel.Count - 1);
            wheel.Insert(1, last);
        }
    }

    internal static string Clean(string venue) =>
        string.Join(' ', venue.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    internal static void ValidateTime(DateTimeOffset time)
    {
        if (time.Year < 2000 || time.Year > 2100)
            throw new RequestError("Choose a kickoff between 2000 and 2100.");
    }

    public async Task<FixturePlan> Preview(ScheduleRequest schedule)
    {
        ValidateTime(schedule.FirstKickoff);
        var current = await List(null);
        if (current.Teams.Count < 2) throw new RequestError("Approve at least two owners before generating fixtures.");
        var start = schedule.FirstKickoff.UtcDateTime;
        var previous = current.Matches;
        if (schedule.Format == "Reschedule")
        {
            if (previous.Count == 0 || previous.Any(m => m.Started || m.Completed))
                throw new RequestError("The full schedule can only be moved before the first match starts.", 409);
            return TimedPlan(schedule, previous, null, null);
        }
        if (previous.Count > 0 && current.Calendar != null && schedule.TournamentDays == null)
            throw new RequestError("Keep the published tournament duration.");
        if (schedule.Format is not ("RoundRobin" or "DirectKnockout" or "Groups"))
            throw new RequestError("Choose Round Robin, Direct Knockout or Groups.");
        bool knockout = schedule.Format == "DirectKnockout";
        bool grouped = schedule.Format == "Groups";
        if (previous.Count > 0 && (knockout || grouped || previous.Any(m => m.GroupNumber != null)
            || previous.All(m => m.Stage != Stages.League)))
            throw new RequestError("The tournament format is locked after fixtures are published.", 409);
        if (previous.Any(m => m.Stage != Stages.League))
            throw new RequestError("The league schedule is closed because playoffs have been published.", 409);
        var lastRound = previous.Count == 0 ? 0 : previous.Max(m => m.Round);
        var existing = previous.SelectMany(m => new[] { (m.Home.Id, m.Away.Id), (m.Away.Id, m.Home.Id) }).ToHashSet();
        var matches = new List<FixtureRow>();
        int interval = schedule.MatchMinutes + schedule.BreakMinutes;
        var venue = Clean(schedule.Venue);
        var stage = Stages.League;
        List<FixtureTeam>? byes = null;
        Dictionary<Guid, int>? membership = null;
        var pairings = RoundRobin(current.Teams);
        if (grouped)
        {
            int count = schedule.GroupCount ?? 0;
            if (count < 2 || count > current.Teams.Count / 2 || current.Teams.Count % count != 0)
                throw new RequestError("Choose an equal split with at least two groups and two teams per group.");
            if (schedule.QualifiersPerGroup is not (1 or 2))
                throw new RequestError("Choose one or two qualifiers per group.");
            if (schedule.Draw is { } draw && (draw.Count != current.Teams.Count ||
                current.Teams.Any(t => !draw.TryGetValue(t.Id, out int pool) || pool < 1 || pool > count) ||
                draw.Values.GroupBy(n => n).Any(g => g.Count() != current.Teams.Count / count)))
                throw new RequestError("Assign every team once and keep groups equal.");
            var groups = current.Teams.OrderBy(t => schedule.Draw?[t.Id] ?? 0).ThenBy(t => t.Id)
                .Chunk(current.Teams.Count / count).ToList();
            membership = groups.SelectMany((group, i) => group.Select(t => (t.Id, Number: i + 1)))
                .ToDictionary(pair => pair.Id, pair => pair.Number);
            // Interleave groups so every group finishes a round before the next starts.
            pairings = groups.SelectMany(group => RoundRobin(group.ToList())).OrderBy(pair => pair.Round);
        }
        else if (knockout)
        {
            // Franchise IDs are random and stable across previews and team renames.
            var draw = current.Teams.OrderBy(t => t.Id).ToList();
            int size = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)draw.Count);
            stage = Knockout.Stage(size);
            byes = draw.Take(size - draw.Count).ToList();
            pairings = draw.Skip(byes.Count).Chunk(2).Select((pair, i) => (i + 1, pair[0], pair[1]));
        }
        foreach (var (round, home, away) in pairings)
        {
            if (existing.Contains((home.Id, away.Id))) continue;
            var kickoff = start;
            if (schedule.TournamentDays == null)
            {
                // Compatibility with schedules created using the old daily limit.
                int daily = schedule.MatchesPerDay ?? throw new RequestError("Choose a tournament duration.");
                int slot = matches.Count % daily;
                if (slot * interval + schedule.MatchMinutes > 1440)
                    throw new RequestError("The slots overlap the next day. Choose fewer matches per day.");
                kickoff = start.AddDays(matches.Count / daily).AddMinutes(slot * interval);
            }
            matches.Add(new(Guid.Empty, lastRound + round, home, away, kickoff,
                kickoff.AddMinutes(schedule.MatchMinutes), venue, false, Guid.Empty, Stage: stage,
                KnockoutByes: round == 1 ? byes?.Select(t => t.Id).ToArray() : null,
                GroupNumber: membership?[home.Id], QualifiersPerGroup: grouped ? schedule.QualifiersPerGroup : null));
        }
        if (matches.Count == 0) throw new RequestError("All team pairings are already scheduled.", 409);
        if (previous.Any(m => m.EndsAt > start))
            throw new RequestError("Start the additional fixtures after the last published match.", 409);

        if (schedule.TournamentDays.HasValue)
            return TimedPlan(schedule, matches, byes, previous.Count == 0 ? null : current);

        // Recreate the plan at publication. A changed team list requires a fresh preview.
        var key = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { matches, byes })));
        return new(key, matches, byes);
    }

    private static FixturePlan TimedPlan(ScheduleRequest input, List<FixtureRow> rows,
        List<FixtureTeam>? byes, FixtureList? existing)
    {
        var all = existing == null ? rows : existing.Matches.Concat(rows).ToList();
        var calendar = FixturePlanner.Build(input, FixturePlanner.Total(all), existing);
        var matches = rows.Select((m, i) =>
        {
            var time = calendar.Kickoffs[i + (existing?.Matches.Count ?? 0)];
            return m with { Kickoff = time, EndsAt = time.AddMinutes(input.MatchMinutes), Venue = calendar.Venue };
        }).ToList();
        var key = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            matches, byes, calendar, existing = existing?.Matches.Select(m => m.Version)
        })));
        return new(key, matches, byes, calendar);
    }

    internal async Task LockSchedule() =>
        await db.Settings.ExecuteUpdateAsync(set => set.SetProperty(s => s.UpdatedAt, DateTime.UtcNow));

    public async Task Publish(PublishRequest request)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await LockSchedule();
        var plan = await Preview(request.Schedule);
        if (plan.PreviewKey != request.PreviewKey)
            throw new RequestError("The preview changed. Generate a new preview before publishing.", 409);
        var tournament = await Tournament();
        if (plan.Calendar != null)
            (await db.Tournaments.SingleAsync(t => t.Id == tournament)).Calendar = plan.Calendar;
        if (request.Schedule.Format == "Reschedule")
        {
            var existing = await db.Fixtures.Where(f => f.TournamentId == tournament).ToDictionaryAsync(f => f.Id);
            foreach (var row in plan.Matches)
            {
                var match = existing[row.Id];
                match.Kickoff = row.Kickoff;
                match.EndsAt = row.EndsAt;
                match.Venue = row.Venue;
                match.Version = Guid.NewGuid();
            }
        }
        else foreach (var row in plan.Matches)
            db.Fixtures.Add(new Fixture
            {
                TournamentId = tournament, Stage = row.Stage, KnockoutByes = row.KnockoutByes,
                GroupNumber = row.GroupNumber, QualifiersPerGroup = row.QualifiersPerGroup,
                Round = row.Round, HomeId = row.Home.Id, AwayId = row.Away.Id,
                Kickoff = row.Kickoff, EndsAt = row.EndsAt, Venue = row.Venue
            });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        cache.Invalidate();
    }

    private async Task<Fixture> Find(Guid id, Guid version)
    {
        var match = await db.Fixtures.FindAsync(id) ?? throw new RequestError("Fixture not found.", 404);
        if (match.StartedAt != null)
            throw new RequestError("This match has started. Use the scoring controls instead.", 409);
        if (match.Version != version) throw new RequestError("Fixture changed. Refresh the schedule and retry.", 409);
        match.Version = Guid.NewGuid();
        return match;
    }

    public async Task Reschedule(Guid id, RescheduleRequest edit)
    {
        ValidateTime(edit.Kickoff);
        await using var tx = await db.Database.BeginTransactionAsync();
        await LockSchedule();
        var match = await Find(id, edit.Version);
        if (match.Completed) throw new RequestError("Reopen this match before rescheduling it.", 409);
        var start = edit.Kickoff.UtcDateTime;
        var end = start.AddMinutes(edit.MatchMinutes);
        var calendar = await db.Tournaments.Where(t => t.Id == match.TournamentId).Select(t => t.Calendar).SingleAsync();
        if (calendar != null && !calendar.Contains(start, end))
            throw new RequestError("Choose a tournament date and finish by midnight IST. To move the event, reschedule all fixtures.");
        var gap = calendar?.BreakMinutes ?? 0;
        var earliestEnd = start.AddMinutes(-gap);
        var latestStart = end.AddMinutes(gap);
        if (match.Stage != Stages.League && await db.Fixtures.AnyAsync(f =>
            f.TournamentId == match.TournamentId && f.Stage != match.Stage && f.EndsAt > earliestEnd))
            throw new RequestError("Allow the scheduled break after the previous stage.", 409);
        var venue = Clean(edit.Venue);
        var overlaps = await db.Fixtures.Where(f => f.Id != id && f.TournamentId == match.TournamentId
            && f.Kickoff < latestStart && f.EndsAt > earliestEnd)
            .Select(f => new { f.Venue, f.HomeId, f.AwayId, f.Kickoff, f.EndsAt }).ToListAsync();
        if (overlaps.Any(f => (f.Kickoff >= end || f.EndsAt <= start) &&
            (string.Equals(f.Venue, venue, StringComparison.OrdinalIgnoreCase) ||
             f.HomeId == match.HomeId || f.AwayId == match.HomeId || f.HomeId == match.AwayId || f.AwayId == match.AwayId)))
            throw new RequestError($"Leave at least {gap} minutes between matches for this venue and both teams.", 409);
        if (overlaps.Any(f => string.Equals(f.Venue, venue, StringComparison.OrdinalIgnoreCase)))
            throw new RequestError("This venue is already booked for that time.", 409);
        if (overlaps.Any(f => f.HomeId == match.HomeId || f.AwayId == match.HomeId ||
            f.HomeId == match.AwayId || f.AwayId == match.AwayId))
            throw new RequestError("One of these teams is playing another match at that time.", 409);
        match.Kickoff = start;
        match.EndsAt = end;
        match.Venue = venue;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        cache.Invalidate();
    }

    public async Task Delay(Guid id, Guid version, int minutes)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await LockSchedule();
        var first = await Find(id, version);
        if (first.Completed) throw new RequestError("Choose a scheduled match.");
        var season = await db.Tournaments.SingleAsync(t => t.Id == first.TournamentId);
        var plan = season.Calendar;
        var games = await db.Fixtures.Where(f => f.TournamentId == first.TournamentId)
            .OrderBy(f => f.Kickoff).ToListAsync();
        var from = first.Kickoff;
        var affected = games.Where(f => f.Kickoff >= from).ToList();
        if (affected.Any(f => f.StartedAt != null || f.Completed))
            throw new RequestError("The selected block includes a match that has already started.", 409);
        foreach (var game in affected)
        {
            game.Kickoff = game.Kickoff.AddMinutes(minutes);
            game.EndsAt = game.EndsAt.AddMinutes(minutes);
            if (plan != null && !plan.Contains(game.Kickoff, game.EndsAt))
                throw new RequestError("This delay would exceed the tournament dates.");
            game.Version = Guid.NewGuid();
        }
        if (plan != null)
        {
            var reserved = plan.Kickoffs.Skip(games.Count).Select(t => t.AddMinutes(minutes)).ToArray();
            if (reserved.Any(t => !plan.Contains(t, t.AddMinutes(plan.MatchMinutes))))
                throw new RequestError("This delay would leave insufficient playoff time.");
            season.Calendar = plan with { Kickoffs = games.Select(g => DateTime.SpecifyKind(g.Kickoff,DateTimeKind.Utc))
                .Concat(reserved).ToArray() };
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        cache.Invalidate();
    }

    public async Task SetCompletion(Guid id, CompletionRequest edit)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await LockSchedule();
        var match = await Find(id, edit.Version);
        if (match.Stage != Stages.League)
            throw new RequestError("Use Scoring to finish a playoff match with a winner.", 409);
        if (edit.Completed && match.Kickoff > DateTime.UtcNow)
            throw new RequestError("A match cannot be completed before kickoff.");
        match.Completed = edit.Completed;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        cache.Invalidate();
    }
}

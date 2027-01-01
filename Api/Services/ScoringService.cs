using System.ComponentModel.DataAnnotations;
using Api.Data;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

// The hub only signals changes. All scoring commands use authenticated HTTP.
public class ScoreHub : CompetitionHub { }

public record ClockCommand(Guid Version, [Range(0, 999)] int? HomePenalties = null,
    [Range(0, 999)] int? AwayPenalties = null);
public record PlayCommand(Guid Version, [Required] MatchAction? Action, Guid TeamId, Guid? PlayerId, Guid? AssistId = null);
public record SquadOption(Guid Id, string Name, int? Number, Guid? TeamId);
public record ScoreEvent(Guid Id, MatchAction Action, long ElapsedMs, Guid? TeamId, Guid? PlayerId,
    string? PlayerName, int? PlayerNumber, bool Voided, Guid? ReplacesId, Guid? AssistId, string? AssistName, long? OutUntilMs = null);
public record Scoreboard(Guid Id, Guid Version, FixtureTeam Home, FixtureTeam Away, string Venue,
    DateTime Kickoff, int DurationMinutes, string Status, long ElapsedMs, int HomeGoals, int AwayGoals,
    List<ScoreEvent> Events, string Stage, int Round, int? HomePenalties, int? AwayPenalties, bool Locked, int? GroupNumber = null, Guid? AwardId = null, string? AwardName = null, Guid? WalkoverWinner = null);

public class ScoringService(AppDbContext db, IHubContext<ScoreHub> hub, TimeProvider clock, StandingsCache cache, MatchDayService day)
{
    private static long Elapsed(Fixture fixture, DateTime now) =>
        fixture.ElapsedMs + (fixture.RunningSince is DateTime start
            ? Math.Max(0L, (long)(now - start).TotalMilliseconds) : 0);

    // Once the next stage has opponents, its qualifying results must stay fixed.
    private async Task<bool> Locked(Fixture match)
    {
        if (match.Stage == Stages.Final) return false;
        var stages = await db.Fixtures.Where(f => f.TournamentId == match.TournamentId)
            .Select(f => f.Stage).Distinct().ToListAsync();
        return stages.Any(stage => Knockout.Size(stage) < Knockout.Size(match.Stage));
    }

    public async Task<Scoreboard> Read(Guid id)
    {
        var data = await db.Fixtures.AsNoTracking().Where(f => f.Id == id)
            .Select(f => new { Match = f, Home = f.Home.Name, Away = f.Away.Name, Events = f.Events.ToList() })
            .SingleOrDefaultAsync() ?? throw Missing();
        var match = data.Match;
        match.Events = data.Events;
        var exclusions = CardRules.Exclusions(match.Events);
        // Older fixtures may have an award recorded before red cards affected eligibility.
        var awardId = match.Events.Any(e => e.PlayerId == match.AwardId && exclusions.ContainsKey(e.Id))
            ? null : match.AwardId;
        var events = match.Events.OrderByDescending(e => e.RecordedAt).ThenByDescending(e => e.Id)
            .Select(e => new ScoreEvent(e.Id, e.Action, e.ElapsedMs, e.TeamId, e.PlayerId,
                e.PlayerName, e.PlayerNumber, e.VoidedAt.HasValue, e.ReplacesId, e.AssistId, e.AssistName,
                exclusions.TryGetValue(e.Id, out var until) ? until : null)).ToList();

        int Goals(Guid team) => match.WalkoverWinner == team ? 3 : events.Count(e => e.Action == MatchAction.Goal && !e.Voided && e.TeamId == team);
        var status = match.Completed ? "Finished" : match.StartedAt == null ? "Scheduled" :
            match.RunningSince == null ? "Paused" : "Live";
        return new(id, match.Version, new(match.HomeId, data.Home), new(match.AwayId, data.Away),
            match.Venue, DateTime.SpecifyKind(match.Kickoff, DateTimeKind.Utc),
            (int)(match.EndsAt - match.Kickoff).TotalMinutes, status, Elapsed(match, clock.GetUtcNow().UtcDateTime),
            Goals(match.HomeId), Goals(match.AwayId), events, match.Stage, match.Round,
            match.HomePenalties, match.AwayPenalties, match.Completed && await Locked(match), match.GroupNumber, awardId,
            MatchDayService.Saved(match).Find(p => p.Id == awardId)?.Name, match.WalkoverWinner);
    }

    private IQueryable<SquadOption> Members(Guid team, Guid other, Guid? member = null)
    {
        // Use profile IDs on match sheets, never login IDs. Owners have no auction number.
        var players = db.Players.Select(p => new
        {
            p.Id, Name = p.FullName, Number = (int?)p.AuctionNumber, TeamId = p.FranchiseId
        });
        var owners = from f in db.Franchises
                     join o in db.Owners on f.OwnerUserId equals o.UserId
                     select new { o.Id, Name = f.OwnerName, Number = (int?)null, TeamId = (Guid?)f.Id };
        return players.Concat(owners)
            .Where(p => (p.TeamId == team || p.TeamId == other) && (member == null || p.Id == member))
            .OrderBy(p => p.Number).ThenBy(p => p.Name)
            .Select(p => new SquadOption(p.Id, p.Name, p.Number, p.TeamId));
    }

    public async Task<List<SquadOption>> Players(Guid id)
    {
        var teams = await db.Fixtures.Where(f => f.Id == id).Select(f => new { f.HomeId, f.AwayId, f.Sheet, f.StartedAt })
            .SingleOrDefaultAsync() ?? throw Missing();
        if (teams.StartedAt.HasValue && teams.Sheet != null)
            return MatchDayService.Saved(new Fixture { Sheet = teams.Sheet }).Where(p => !p.Suspended)
                .Select(p => new SquadOption(p.Id, p.Name, p.Number, p.TeamId)).ToList();
        return await Members(teams.HomeId, teams.AwayId).ToListAsync();
    }

    private static RequestError Missing() => new("Match not found.", 404);

    private async Task<Fixture> ForUpdate(Guid id, Guid version)
    {
        // Serialize writes with fixture edits and team changes. A repeated tap or a
        // second scorer working from an old screen must not count a goal twice.
        await db.Settings.ExecuteUpdateAsync(s => s.SetProperty(x => x.UpdatedAt, DateTime.UtcNow));
        var match = await db.Fixtures.SingleOrDefaultAsync(f => f.Id == id) ?? throw Missing();
        if (match.Version != version)
            throw new RequestError("This match changed. Check the latest score before trying again.", 409);
        match.Version = Guid.NewGuid();
        return match;
    }

    private async Task CheckAvailable(Fixture match)
    {
        var active = await db.Fixtures.Where(f => f.Id != match.Id && !f.Completed && f.StartedAt != null)
            .Select(f => new { f.HomeId, f.AwayId, f.Venue }).ToListAsync();
        if (active.Any(f => f.HomeId == match.HomeId || f.HomeId == match.AwayId ||
            f.AwayId == match.HomeId || f.AwayId == match.AwayId ||
            string.Equals(f.Venue, match.Venue, StringComparison.OrdinalIgnoreCase)))
            throw new RequestError("Another active match uses this team or venue. Finish that match first.", 409);
    }

    private async Task Finish(Fixture match, ClockCommand command)
    {
        bool shootout = false;
        if (match.Stage != Stages.League)
        {
            var goals = await db.Set<MatchEvent>().Where(e => e.FixtureId == match.Id &&
                e.Action == MatchAction.Goal && e.VoidedAt == null).Select(e => e.TeamId).ToListAsync();
            shootout = goals.Count(t => t == match.HomeId) == goals.Count(t => t == match.AwayId);
        }
        if (shootout)
        {
            if (command.HomePenalties == null || command.AwayPenalties == null ||
                command.HomePenalties == command.AwayPenalties)
                throw new RequestError("Enter both shootout scores with a clear winner.");
            match.HomePenalties = command.HomePenalties;
            match.AwayPenalties = command.AwayPenalties;
        }
        else if (command.HomePenalties != null || command.AwayPenalties != null)
            throw new RequestError("Shootout scores apply only to tied playoff matches.");
        match.Completed = true;
    }

    public async Task Control(Guid id, string action, ClockCommand command, Guid actor, bool admin)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var match = await ForUpdate(id, command.Version);
        var now = clock.GetUtcNow().UtcDateTime;
        var elapsed = Elapsed(match, now);
        MatchAction kind;
        switch (action)
        {
            case "home-walkover" or "away-walkover" when !match.Completed && match.StartedAt == null:
                if (!admin) throw new RequestError("Only an admin can award a walkover.", 403);
                if (now < match.Kickoff) throw new RequestError("Wait until the scheduled kickoff.");
                await CheckAvailable(match);
                match.WalkoverWinner = action == "home-walkover" ? match.HomeId : match.AwayId;
                match.StartedAt = now;
                match.Completed = true;
                kind = MatchAction.Finish;
                break;
            case "start" when !match.Completed && match.StartedAt == null:
                if (now < match.Kickoff) throw new RequestError("Wait until the scheduled kickoff.");
                await CheckAvailable(match);
                match.Sheet = System.Text.Json.JsonSerializer.Serialize(await day.Roster(match));
                match.StartedAt = match.RunningSince = now;
                kind = MatchAction.Start;
                break;
            case "pause" when match.RunningSince != null:
                match.ElapsedMs = elapsed;
                match.RunningSince = null;
                kind = MatchAction.Pause;
                break;
            case "resume" when match.StartedAt != null && !match.Completed && match.RunningSince == null:
                match.RunningSince = now;
                kind = MatchAction.Resume;
                break;
            case "finish" when match.StartedAt != null && !match.Completed:
                match.ElapsedMs = elapsed;
                match.RunningSince = null;
                await Finish(match, command);
                await LateFinish.Adjust(db, match, now);
                kind = MatchAction.Finish;
                break;
            case "reopen" when match.Completed && match.StartedAt != null:
                if (!admin) throw new RequestError("Only an Admin can reopen a match.", 403);
                if (await Locked(match))
                    throw new RequestError("This result is locked because the next stage has been published.", 409);
                if (match.WalkoverWinner != null)
                {
                    match.WalkoverWinner = null;
                    match.StartedAt = null;
                    match.Completed = false;
                    kind = MatchAction.Reopen;
                    break;
                }
                await CheckAvailable(match);
                match.HomePenalties = match.AwayPenalties = null;
                match.AwardId = null;
                match.Completed = false;
                kind = MatchAction.Reopen;
                break;
            default:
                throw new RequestError("That action is unavailable for the current match state.", 409);
        }
        match.FinishedAt = match.Completed ? now : null;
        db.Set<MatchEvent>().Add(new MatchEvent { FixtureId = id, Action = kind, ElapsedMs = elapsed,
            RecordedBy = actor, RecordedAt = now });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        cache.Invalidate();
        await hub.Clients.Group(db.CupId.ToString()).SendAsync("ScoreChanged", id);
    }

    public async Task Award(Guid id, Guid version, Guid? player)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var match = await ForUpdate(id, version);
        if (!match.Completed || match.Sheet == null ||
            player.HasValue && !MatchDayService.Saved(match).Any(p => p.Id == player && !p.Suspended))
            throw new RequestError("Choose a member from a finished match.");
        if (player.HasValue)
        {
            var cards = await db.Set<MatchEvent>()
                .Where(e => e.FixtureId == id && e.PlayerId == player && e.VoidedAt == null &&
                    (e.Action == MatchAction.YellowCard || e.Action == MatchAction.RedCard))
                .Select(e => e.Action).ToListAsync();
            if (CardRules.RedCount(cards.Count(c => c == MatchAction.YellowCard), cards.Count(c => c == MatchAction.RedCard)) > 0)
                throw new RequestError("A player who received a red card in this match cannot be Player of the Match.");
        }
        match.AwardId = player;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        await hub.Clients.Group(db.CupId.ToString()).SendAsync("ScoreChanged", id);
    }

    public async Task Record(Guid id, Guid version, Guid actor, Guid? replace, PlayCommand? play)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var match = await ForUpdate(id, version);
        if (match.StartedAt == null || match.Completed)
            throw new RequestError("Scoring requires a live or paused match.", 409);
        var now = clock.GetUtcNow().UtcDateTime;
        long elapsed = Elapsed(match, now);
        if (replace.HasValue)
        {
            var original = await db.Set<MatchEvent>().SingleOrDefaultAsync(e =>
                e.Id == replace && e.FixtureId == id && e.VoidedAt == null && e.TeamId != null);
            if (original == null) throw new RequestError("This event cannot be corrected.", 409);
            original.VoidedAt = now;
            original.VoidedBy = actor;
            elapsed = original.ElapsedMs;
        }

        if (play != null)
        {
            if (play.Action is not (MatchAction.Goal or MatchAction.YellowCard or MatchAction.RedCard))
                throw new RequestError("Choose a goal or card.");
            if (play.TeamId != match.HomeId && play.TeamId != match.AwayId)
                throw new RequestError("Choose a team in this match.");
            var eligible = await Players(id);
            SquadOption? assist = null;
            if (play.AssistId.HasValue)
            {
                if (play.Action != MatchAction.Goal || play.PlayerId == null || play.AssistId == play.PlayerId)
                    throw new RequestError("An assist needs a different named scorer.");
                assist = eligible.SingleOrDefault(p => p.Id == play.AssistId && p.TeamId == play.TeamId)
                    ?? throw new RequestError("Choose a teammate for the assist.");
            }
            SquadOption? player = null;
            if (play.PlayerId.HasValue)
            {
                player = eligible.SingleOrDefault(p => p.Id == play.PlayerId && p.TeamId == play.TeamId)
                    ?? throw new RequestError("This player does not belong to the selected team.");
            }
            else if (play.Action != MatchAction.Goal)
                throw new RequestError("Select the player who received the card.");

            var entry = new MatchEvent
            {
                FixtureId = id, Action = play.Action.Value, RecordedBy = actor, RecordedAt = now,
                ElapsedMs = elapsed, TeamId = play.TeamId, PlayerId = player?.Id,
                AssistId = assist?.Id, AssistName = assist?.Name,
                PlayerName = player?.Name, PlayerNumber = player?.Number, ReplacesId = replace
            };
            db.Set<MatchEvent>().Add(entry);
        }
        await db.SaveChangesAsync();
        // Check the proposed history inside the transaction, including voids
        // that can change which of several bookings counts as the second.
        var history = await db.Set<MatchEvent>().AsNoTracking()
            .Where(e => e.FixtureId == id && e.VoidedAt == null && e.PlayerId != null)
            .Select(e => new MatchEvent { Id = e.Id, Action = e.Action, ElapsedMs = e.ElapsedMs,
                RecordedAt = e.RecordedAt, PlayerId = e.PlayerId, AssistId = e.AssistId }).ToListAsync();
        CardRules.Exclusions(history, validate: true);
        await tx.CommitAsync();
        cache.Invalidate();
        await hub.Clients.Group(db.CupId.ToString()).SendAsync("ScoreChanged", id);
    }
}

using Api.Data;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.ComponentModel.DataAnnotations;

namespace Api.Services;

public record Selection(Guid Id, string Name, int? Number, Guid TeamId, string Position,
    bool Starter, bool Captain, bool Keeper, bool Suspended = false);
public record MatchSelection(Guid Version, [Required] Guid[] Starters, Guid? Captain, Guid? Keeper);
public record Replacement(Guid Outgoing, Guid Incoming, Guid TeamId);

public class MatchDayService(AppDbContext db)
{
    public async Task<object> Attendance() =>
        await (from r in db.Registrations
               join p in db.Players on r.UserId equals p.UserId into players
               from p in players.DefaultIfEmpty()
               join o in db.Owners on r.UserId equals o.UserId into owners
               from o in owners.DefaultIfEmpty()
               join t in db.Franchises on r.UserId equals t.OwnerUserId into teams
               from t in teams.DefaultIfEmpty()
               where r.Status == RegistrationStatus.Approved
               orderby p.FullName ?? o.FullName
               select new { r.UserId, r.CheckedIn, Name = p.FullName ?? o.FullName,
                   Team = p.FranchiseId ?? (Guid?)t.Id, Position = p.Position ?? "Owner",
                   Number = (int?)p.AuctionNumber, Withdrawn = (bool?)p.Withdrawn ?? false }).ToListAsync();

    private async Task Lock() =>
        await db.Settings.ExecuteUpdateAsync(s => s.SetProperty(x => x.UpdatedAt, DateTime.UtcNow));

    public async Task CheckIn(Guid user, bool present)
    {
        var r = await db.Registrations.SingleOrDefaultAsync(x => x.UserId == user && x.Status == RegistrationStatus.Approved)
            ?? throw new RequestError("Approved registration required.");
        r.CheckedIn = present ? DateTime.UtcNow : null;
        await db.SaveChangesAsync();
    }

    public async Task Replace(Replacement input)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await Lock();
        if (await db.Lots.AnyAsync(l => l.ClosedAt == null) || await db.Fixtures.AnyAsync(f => !f.Completed &&
            f.StartedAt != null && (f.HomeId == input.TeamId || f.AwayId == input.TeamId)))
            throw new RequestError("Finish active bidding and the team's live match first.", 409);
        var outgoing = await db.Players.SingleOrDefaultAsync(p => p.UserId == input.Outgoing && p.FranchiseId == input.TeamId)
            ?? throw new RequestError("Check the current squad.", 409);
        var incoming = await db.Players.SingleOrDefaultAsync(p => p.UserId == input.Incoming && p.FranchiseId == null &&
            !p.Withdrawn && db.Registrations.Any(r => r.UserId == p.UserId && r.Status == RegistrationStatus.Approved))
            ?? throw new RequestError("Select an approved, available replacement.", 409);
        incoming.FranchiseId = input.TeamId;
        incoming.ReplacementFor = outgoing.ReplacementFor ?? outgoing.Id;
        outgoing.Withdrawn = true;
        outgoing.FranchiseId = null;
        outgoing.IsStarter = outgoing.IsCaptain = false;
        outgoing.UpdatedAt = incoming.UpdatedAt = DateTime.UtcNow;
        var club = await db.Franchises.SingleAsync(f => f.Id == input.TeamId);
        club.LineupVersion = Guid.NewGuid();
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    public static List<Selection> Saved(Fixture f) =>
        f.Sheet == null ? [] : JsonSerializer.Deserialize<List<Selection>>(f.Sheet)!;

    public async Task<List<Selection>> Roster(Fixture f)
    {
        var saved = Saved(f);
        if (f.StartedAt != null && f.Sheet != null) return saved;
        var rows = await db.Players.Where(p => p.FranchiseId == f.HomeId || p.FranchiseId == f.AwayId)
            .OrderBy(p => p.AuctionNumber).Select(p => new Selection(p.Id, p.FullName, p.AuctionNumber,
                p.FranchiseId!.Value, p.Position, p.IsStarter, p.IsCaptain, false, false)).ToListAsync();
        rows.AddRange(await (from t in db.Franchises join o in db.Owners on t.OwnerUserId equals o.UserId
            where t.Id == f.HomeId || t.Id == f.AwayId
            select new Selection(o.Id, t.OwnerName, null, t.Id, "Playing owner", t.OwnerIsStarter, t.OwnerIsCaptain, false, false)).ToListAsync());
        return rows.Select(p =>
        {
            if (!saved.Any(s => s.TeamId == p.TeamId)) return p;
            var pick = saved.Find(s => s.Id == p.Id && s.TeamId == p.TeamId);
            return p with { Starter = pick?.Starter == true, Captain = pick?.Captain == true, Keeper = pick?.Keeper == true };
        }).ToList();
    }

    public async Task<object> Sheet(Guid fixtureId, Guid team, Guid? owner, MatchSelection? edit = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        if (edit != null) await Lock();
        var f = await db.Fixtures.SingleOrDefaultAsync(m => m.Id == fixtureId && (m.HomeId == team || m.AwayId == team))
            ?? throw new RequestError("Match not found.", 404);
        if (owner.HasValue && !await db.Franchises.AnyAsync(t => t.Id == team && t.OwnerUserId == owner))
            throw new RequestError("Choose your own team.", 403);
        var limit = await db.Settings.Select(s => s.PlayingTeamSize).SingleAsync();
        var players = (await Roster(f)).Where(p => p.TeamId == team).ToList();
        if (edit != null)
        {
            if (edit.Version != f.Version || f.StartedAt != null || f.Completed)
                throw new RequestError("Match changed or started. Reload the lineup.", 409);
            var ids = edit.Starters.ToHashSet();
            if (ids.Count != limit || ids.Count != edit.Starters.Length ||
                ids.Except(players.Where(p => !p.Suspended).Select(p => p.Id)).Any() ||
                edit.Captain == null || !ids.Contains(edit.Captain.Value) ||
                edit.Keeper == null || !ids.Contains(edit.Keeper.Value))
                throw new RequestError($"Select {limit} eligible starters including a captain and goalkeeper.");
            players = players.Select(p => p with { Starter = ids.Contains(p.Id), Captain = p.Id == edit.Captain,
                Keeper = p.Id == edit.Keeper }).ToList();
            f.Sheet = JsonSerializer.Serialize(Saved(f).Where(p => p.TeamId != team).Concat(players));
            f.Version = Guid.NewGuid();
            await db.SaveChangesAsync();
        }
        await tx.CommitAsync();
        return new { f.Version, Limit = limit, Players = players, Locked = f.StartedAt.HasValue || f.Completed };
    }
}

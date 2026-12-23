using Api.Data;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Api.Services;

public class SeasonService(AppDbContext db, FixtureService fixtures, SquadService squads, StandingsCache cache)
{
    public async Task<object> List() => await db.Tournaments.OrderByDescending(t => t.CreatedAt)
        .Select(t => new { t.Id, t.Name, t.CreatedAt, t.IsActive }).ToListAsync();

    public async Task<string> Archive(Guid id) => await db.Tournaments.Where(t => t.Id == id)
        .Select(t => t.Archive).SingleOrDefaultAsync() ?? throw new RequestError("No archive available.", 404);

    public async Task Next(Guid current, string name, string confirmation)
    {
        if (confirmation != "ARCHIVE") throw new RequestError("Type ARCHIVE to confirm.");
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Settings.ExecuteUpdateAsync(s => s.SetProperty(x => x.UpdatedAt, DateTime.UtcNow));
        var settings = await db.Settings.SingleAsync();
        if (settings.TournamentId != current || await db.Lots.AnyAsync(l => l.ClosedAt == null)
            || await db.Fixtures.AnyAsync(f => f.StartedAt != null && !f.Completed))
            throw new RequestError("Check the current edition and finish active matches or bidding first.", 409);
        var prior = await db.Tournaments.SingleAsync(t => t.Id == current);
        var schedule = await fixtures.List(null);
        var snapshot = new
        {
            Sheets = await db.Fixtures.Select(f => new { f.Id, f.Sheet, f.AwardId }).ToListAsync(),
            prior.Name, Schedule = schedule, Table = StandingsService.Calculate(schedule), Teams = await squads.Teams(),
            Events = await db.Set<MatchEvent>().Where(e => db.Fixtures.Any(f => f.Id == e.FixtureId)).ToListAsync(),
            Sales = await db.Lots.Select(l => new { l.Id, l.Player.FullName, l.LeaderId, l.State, l.Price, l.ClosedAt, l.Bids }).ToListAsync()
        };
        prior.Archive = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions
            { ReferenceHandler = ReferenceHandler.IgnoreCycles, Converters = { new JsonStringEnumConverter() } });
        prior.IsActive = false;
        var next = new Tournament { Name = name.Trim(), IsActive = true };
        db.Tournaments.Add(next);
        settings.TournamentId = next.Id;
        settings.RegistrationOpen = false;
        settings.AuctionAt = null;
        settings.DelayWarning = null;
        // Preserve historical rows while isolating the new draw and auction.
        await db.Fixtures.ExecuteUpdateAsync(s => s.SetProperty(f => f.Archived, true));
        await db.Lots.ExecuteUpdateAsync(s => s.SetProperty(l => l.Archived, true));
        await db.Registrations.ExecuteUpdateAsync(s => s.SetProperty(r => r.CheckedIn, (DateTime?)null));
        await db.Players.ExecuteUpdateAsync(s => s.SetProperty(p => p.FranchiseId, (Guid?)null)
            .SetProperty(p => p.Withdrawn, false).SetProperty(p => p.ReplacementFor, (Guid?)null)
            .SetProperty(p => p.IsStarter, false).SetProperty(p => p.IsCaptain, false));
        var version = Guid.NewGuid();
        await db.Franchises.ExecuteUpdateAsync(s => s.SetProperty(f => f.OwnerIsStarter, false)
            .SetProperty(f => f.OwnerIsCaptain, false).SetProperty(f => f.LineupVersion, version));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        cache.Invalidate();
    }
}

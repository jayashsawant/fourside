using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

public class SquadService(AppDbContext db)
{
    public async Task<TeamList> Teams(Guid? only = null)
    {
        var settings = await db.Settings.Select(s => new { s.SquadSize, s.PlayingTeamSize, s.TeamBudget })
            .SingleAsync();
        var rows = await db.Franchises.Where(f => only == null || f.Id == only)
            .OrderBy(f => f.Name).ThenBy(f => f.Id)
            .Select(f => new
            {
                f.Id, f.OwnerUserId, f.Name, f.OwnerName, f.OwnerIsStarter, f.OwnerIsCaptain,
                HasLogo = f.Logo != null, f.LogoUrl, f.LineupVersion,
                Players = db.Players.Where(p => p.FranchiseId == f.Id).OrderBy(p => p.AuctionNumber)
                    .Select(p => new SquadPlayer(p.UserId, p.FullName, p.Position, p.AuctionNumber,
                        p.IsStarter, p.IsCaptain,
                        db.Lots.Where(l => l.PlayerId == (p.ReplacementFor ?? p.Id) && l.State == LotState.Sold && l.LeaderId == p.FranchiseId)
                            .Select(l => (int?)l.Price).FirstOrDefault(), false)).ToList()
            })
            .ToListAsync();
        var squads = rows.Select(f =>
        {
            // The owner plays without a duplicate registration, auction number or sale.
            f.Players.Insert(0, new SquadPlayer(f.OwnerUserId, f.OwnerName, "Playing owner", null,
                f.OwnerIsStarter, f.OwnerIsCaptain, null, true));
            return new Squad(f.Id, f.OwnerUserId, f.Name, f.OwnerName, f.HasLogo, f.LogoUrl,
                f.Players, f.LineupVersion, settings.SquadSize, settings.PlayingTeamSize, settings.TeamBudget);
        }).ToList();
        return new(settings.SquadSize, squads, only == null ? await db.Players.CountAsync(p => p.Withdrawn) : 0);
    }

    public async Task SaveLineup(Guid teamId, Guid? ownerId, LineupEdit edit)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        // Share the assignment lock so a player cannot move while we validate the lineup.
        await db.Settings.ExecuteUpdateAsync(set => set.SetProperty(s => s.UpdatedAt, DateTime.UtcNow));
        var team = await db.Franchises.AsNoTracking().Where(f => f.Id == teamId)
            .Select(f => new Franchise { Id = f.Id, CupId = f.CupId, OwnerUserId = f.OwnerUserId, LineupVersion = f.LineupVersion,
                OwnerIsStarter = f.OwnerIsStarter, OwnerIsCaptain = f.OwnerIsCaptain })
            .SingleOrDefaultAsync() ?? throw new RequestError("Franchise not found.", 404);
        db.Attach(team);
        if (ownerId.HasValue)
        {
            if (team.OwnerUserId != ownerId) throw new RequestError("This is not your franchise.", 403);
            await RequireApproval(ownerId.Value);
        }
        if (team.LineupVersion != edit.Version)
            throw new RequestError("The lineup changed. Reload it before saving.", 409);

        var limit = await db.Settings.Select(s => s.PlayingTeamSize).SingleAsync();
        var players = await db.Players.AsNoTracking().Where(p => p.FranchiseId == teamId)
            .Select(p => new PlayerProfile { Id = p.Id, CupId = p.CupId, UserId = p.UserId, FranchiseId = p.FranchiseId,
                IsStarter = p.IsStarter, IsCaptain = p.IsCaptain }).ToListAsync();
        db.AttachRange(players);
        var starters = edit.Starters.ToHashSet();
        if (starters.Count > limit) throw new RequestError($"Select up to {limit} starters.");
        if (starters.Count != edit.Starters.Count ||
            starters.Except(players.Select(p => p.UserId).Append(team.OwnerUserId)).Any())
            throw new RequestError("Choose distinct players from this squad.");
        if (edit.CaptainId.HasValue && !starters.Contains(edit.CaptainId.Value))
            throw new RequestError("The captain must be a starter.");

        team.OwnerIsStarter = starters.Contains(team.OwnerUserId);
        team.OwnerIsCaptain = edit.CaptainId == team.OwnerUserId;
        foreach (var player in players)
        {
            player.IsStarter = starters.Contains(player.UserId);
            player.IsCaptain = player.UserId == edit.CaptainId;
            player.UpdatedAt = DateTime.UtcNow;
        }
        team.LineupVersion = Guid.NewGuid();
        team.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    public async Task Assign(Guid userId, Guid? teamId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        // Serialize roster changes with squad limit changes using the tournament settings row.
        await db.Settings.ExecuteUpdateAsync(set => set.SetProperty(s => s.UpdatedAt, DateTime.UtcNow));
        if (await db.Lots.AnyAsync(l => l.ClosedAt == null || (l.Player.UserId == userId && l.State == LotState.Sold)))
            throw new RequestError("Manual transfers are locked during bidding and for sold players.", 409);
        var player = await db.Players.SingleOrDefaultAsync(p => p.UserId == userId)
            ?? throw new RequestError("Player not found.", 404);
        if (!await db.Registrations.AnyAsync(r => r.UserId == userId && r.Status == RegistrationStatus.Approved))
            throw new RequestError("Only approved players can join a squad.", 409);
        if (player.Withdrawn || player.ReplacementFor != null)
            throw new RequestError("Use match-day replacements for this player.", 409);
        if (await db.Fixtures.AnyAsync(f => !f.Completed && f.StartedAt != null &&
            (f.HomeId == teamId || f.AwayId == teamId || f.HomeId == player.FranchiseId || f.AwayId == player.FranchiseId)))
            throw new RequestError("Wait until the match has finished.", 409);
        if (teamId != null)
        {
            if (!await db.Franchises.AnyAsync(f => f.Id == teamId))
                throw new RequestError("Franchise not found.", 404);
            var limit = await db.Settings.Select(s => s.PlayerSlots).SingleAsync();
            if (await db.Players.CountAsync(p => p.FranchiseId == teamId && p.UserId != userId) >= limit)
                throw new RequestError("This squad is full.", 409);
        }
        if (player.FranchiseId == teamId) return;
        // A captaincy belongs to a particular team, never to a transfer.
        if (player.FranchiseId.HasValue)
            await db.Franchises.Where(f => f.Id == player.FranchiseId)
                .ExecuteUpdateAsync(set => set.SetProperty(f => f.LineupVersion, Guid.NewGuid()));
        player.IsStarter = false;
        player.IsCaptain = false;
        player.FranchiseId = teamId;
        player.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    public async Task<MyEntry> Entry(Guid userId)
    {
        var player = await db.Players.Where(p => p.UserId == userId)
            .Select(p => new { p.AuctionNumber, p.FranchiseId, HasPhoto = p.Photo != null }).SingleOrDefaultAsync();
        var teamId = player == null
            ? await db.Franchises.Where(f => f.OwnerUserId == userId).Select(f => (Guid?)f.Id).SingleOrDefaultAsync()
            : player.FranchiseId;
        var team = teamId == null ? null : (await Teams(teamId)).Squads.SingleOrDefault();
        return new(player?.AuctionNumber, player?.HasPhoto ?? team?.HasLogo ?? false, team);
    }

    public async Task RequireApproval(Guid userId)
    {
        if (!await db.Registrations.AnyAsync(r => r.UserId == userId && r.Status == RegistrationStatus.Approved))
            throw new RequestError("Approval required.", 403);
    }

    public Task<object> Rules() => db.Settings.Select(s => (object)new
        { s.TeamBudget, s.BasePrice, s.BidIncrement }).SingleAsync();

    public async Task SaveRules(AuctionRules rules)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Settings.ExecuteUpdateAsync(set => set.SetProperty(s => s.UpdatedAt, DateTime.UtcNow));
        if (await db.Lots.AnyAsync(l => l.ClosedAt == null || l.State == LotState.Sold))
            throw new RequestError("Auction settings are locked during bidding and after the first sale.", 409);
        var s = await db.Settings.SingleAsync();
        if ((long)rules.BasePrice * s.PlayerSlots > rules.TeamBudget)
            throw new RequestError("The budget must cover all non-owner places at the base price.");
        if (rules.BidIncrement > rules.TeamBudget - rules.BasePrice)
            throw new RequestError("The first increment must fit within the team budget.");
        s.TeamBudget = rules.TeamBudget;
        s.BasePrice = rules.BasePrice;
        s.BidIncrement = rules.BidIncrement;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }
}

using Api.Data;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

// Only broadcast a refresh notification. All commands go through authorized HTTP endpoints.
public abstract class CompetitionHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        var id = Context.GetHttpContext()?.Items["cup"] as Guid? ?? Guid.Empty;
        await Groups.AddToGroupAsync(Context.ConnectionId, id.ToString());
        await base.OnConnectedAsync();
    }
}

public class AuctionHub : CompetitionHub { }

public record Candidate(Guid Id, string Name, int Number, string Position, bool HasPhoto);
public record BidView(string Team, int Amount, DateTime At);
public record LotView(Guid Id, Candidate Player, LotState State, int Price, string? Leader,
    Guid? LeaderId, int Seconds, int Remaining, DateTime EndsAt, List<BidView> Bids);
public record TeamView(Guid Id, string Name, int Places, int Balance, int MaxBid);
public record AuctionView(DateTime Now, int? BasePrice, int? Increment, LotView? Current,
    List<TeamView> Teams, List<LotView> History);
public record AuctionHistory(List<LotView> Items, bool HasMore);
public record StartLot(Guid PlayerId, int Seconds = 30);
public record LotCommand(Guid LotId, int ExpectedPrice);

public class AuctionService(AppDbContext db, IHubContext<AuctionHub> hub, AuctionClock clock)
{
    private IQueryable<PlayerProfile> Eligible() => db.Players.Where(p => !p.Withdrawn && p.FranchiseId == null &&
        db.Registrations.Any(r => r.UserId == p.UserId && r.Status == RegistrationStatus.Approved));

    public Task<List<Candidate>> Candidates() => Eligible()
        .Where(p => !db.Lots.Any(l => l.PlayerId == p.Id && l.ClosedAt == null))
        .OrderBy(p => db.Lots.Any(l => l.PlayerId == p.Id)).ThenBy(p => p.AuctionNumber)
        .Select(p => new Candidate(p.Id, p.FullName, p.AuctionNumber, p.Position, p.Photo != null)).ToListAsync();

    public async Task<ImageData> Photo(Guid id) =>
        await db.Players.Where(p => p.Id == id && p.Photo != null && db.Lots.Any(l => l.PlayerId == p.Id))
            .Select(p => new ImageData(p.Photo!, p.PhotoType!)).SingleOrDefaultAsync()
            ?? throw new RequestError("Photo unavailable.", 404);

    private async Task<List<TeamView>> Teams(TournamentSettings settings)
    {
        var rows = await db.Franchises.OrderBy(f => f.Name).Select(f => new
        {
            f.Id, f.Name,
            Count = db.Players.Count(p => p.FranchiseId == f.Id),
            Spent = db.Lots.Where(l => l.State == LotState.Sold && l.LeaderId == f.Id).Sum(l => l.Price)
        }).ToListAsync();
        return rows.Select(f =>
        {
            int free = Math.Max(0, settings.PlayerSlots - f.Count);
            int balance = (settings.TeamBudget ?? 0) - f.Spent;
            // Keep enough points to fill every other vacancy at the base price.
            int max = free <= 0 ? 0 : balance - (free - 1) * (settings.BasePrice ?? 0);
            return new TeamView(f.Id, f.Name, free, balance, max);
        }).ToList();
    }

    private IQueryable<LotView> Project(IQueryable<AuctionLot> lots, bool includeBids) =>
        lots.Select(l => new LotView(
            l.Id, new Candidate(l.PlayerId, l.Player.FullName, l.Player.AuctionNumber, l.Player.Position,
                l.Player.Photo != null), l.State, l.Price,
            db.Franchises.Where(f => f.Id == l.LeaderId).Select(f => f.Name).FirstOrDefault(),
            l.LeaderId, l.Seconds, l.Remaining, l.EndsAt,
            l.Bids.Where(b => includeBids).OrderByDescending(b => b.Amount)
                .Select(b => new BidView(b.Franchise.Name, b.Amount, b.At)).ToList()));

    public async Task<AuctionHistory> History(int page)
    {
        const int size = 10;
        if (page < 1 || page > int.MaxValue / size) throw new RequestError("Invalid history page.");
        var closed = db.Lots.Where(l => l.ClosedAt != null)
            .OrderByDescending(l => l.StartedAt).ThenByDescending(l => l.Id)
            .Skip((page - 1) * size).Take(size + 1);
        var items = await Project(closed, includeBids: true).ToListAsync();
        return new(items.Take(size).ToList(), items.Count > size);
    }

    public async Task<AuctionView> Read(bool live = false)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var settings = await db.Settings.AsNoTracking().SingleAsync();
        var teams = await Teams(settings);
        // Keep the original full response for existing clients. Live viewers only need
        // the active player, most recent result and four most recent bids.
        IQueryable<AuctionLot> source = db.Lots.OrderByDescending(l => l.ClosedAt == null)
            .ThenByDescending(l => l.StartedAt).ThenByDescending(l => l.Id);
        if (live) source = source.Take(2);
        var lots = await Project(source, includeBids: !live).ToListAsync();
        var current = lots.SingleOrDefault(l => l.State is LotState.Open or LotState.Paused);
        if (live && current is { Price: > 0 })
        {
            var recent = await db.Set<AuctionBid>().Where(b => b.AuctionLotId == current.Id)
                .OrderByDescending(b => b.Amount).Take(4)
                .Select(b => new BidView(b.Franchise.Name, b.Amount, b.At)).ToListAsync();
            current = current with { Bids = recent };
        }
        await tx.CommitAsync();
        return new(DateTime.UtcNow, settings.BasePrice, settings.BidIncrement,
            current, teams,
            lots.Where(l => l.State is LotState.Sold or LotState.Unsold or LotState.Reversed).Take(live ? 1 : int.MaxValue).ToList());
    }

    public async Task<Guid?> OwnerTeam(Guid user)
    {
        if (!await db.Registrations.AnyAsync(r => r.UserId == user && r.Type == RegistrationType.Owner &&
            r.Status == RegistrationStatus.Approved)) throw new RequestError("Owner approval required.", 403);
        return await db.Franchises.Where(f => f.OwnerUserId == user).Select(f => (Guid?)f.Id).SingleOrDefaultAsync()
            ?? throw new RequestError("Franchise unavailable.", 403);
    }

    // Take the same database lock as manual assignments, including across API instances.
    private async Task Lock() =>
        await db.Settings.ExecuteUpdateAsync(set => set.SetProperty(s => s.UpdatedAt, DateTime.UtcNow));

    private async Task Publish()
    {
        clock.Wake();
        await hub.Clients.Group(db.CupId.ToString()).SendAsync("Changed");
    }

    public async Task Start(StartLot request)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await Lock();
        var settings = await db.Settings.SingleAsync();
        if (settings.TeamBudget == null || settings.BasePrice == null || settings.BidIncrement == null)
            throw new RequestError("Save the auction settings first.");
        if (request.Seconds is < 5 or > 300) throw new RequestError("Choose 5 to 300 seconds.");
        if (await db.Lots.AnyAsync(l => l.ClosedAt == null)) throw Conflict();
        if (!await Eligible().AnyAsync(p => p.Id == request.PlayerId))
            throw new RequestError("Choose an approved, unassigned player.");
        if (!(await Teams(settings)).Any(t => t.MaxBid >= settings.BasePrice))
            throw new RequestError("No franchise can bid at the base price.");
        var now = DateTime.UtcNow;
        db.Lots.Add(new AuctionLot { PlayerId = request.PlayerId, StartedAt = now,
            Seconds = request.Seconds, EndsAt = now.AddSeconds(request.Seconds) });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        await Publish();
    }

    public async Task Reverse(Guid id)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await Lock();
        if (await db.Lots.AnyAsync(l => l.ClosedAt == null) || await db.Fixtures.AnyAsync(f => f.StartedAt != null))
            throw new RequestError("Reverse sales between lots and before the first kickoff.", 409);
        var lot = await db.Lots.Include(l => l.Player).SingleOrDefaultAsync(l => l.Id == id);
        if (lot == null || lot.State != LotState.Sold || lot.LeaderId == null || lot.Player.FranchiseId != lot.LeaderId)
            throw new RequestError("This sale is no longer eligible for reversal.", 409);
        lot.State = LotState.Reversed;
        lot.Player.FranchiseId = null;
        lot.Player.IsStarter = lot.Player.IsCaptain = false;
        lot.Player.UpdatedAt = DateTime.UtcNow;
        var club = await db.Franchises.SingleAsync(f => f.Id == lot.LeaderId);
        club.LineupVersion = Guid.NewGuid();
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        await Publish();
    }

    private static RequestError Conflict() => new("The auction changed. Check the latest bid and try again.", 409);

    public async Task Change(string action, LotCommand request, Guid? owner = null)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await Lock();
        var lot = await db.Lots.SingleOrDefaultAsync(l => l.ClosedAt == null);
        if (lot == null || lot.Id != request.LotId || lot.Price != request.ExpectedPrice) throw Conflict();
        var now = DateTime.UtcNow;
        bool expired = lot.State == LotState.Open && lot.EndsAt <= now;
        if (expired || action == "close")
        {
            lot.ClosedAt = now;
            lot.State = lot.LeaderId == null ? LotState.Unsold : LotState.Sold;
            if (lot.LeaderId != null)
            {
                var player = await db.Players.SingleAsync(p => p.Id == lot.PlayerId);
                player.FranchiseId = lot.LeaderId;
                player.UpdatedAt = now;
            }
        }
        else if (action == "pause" && lot.State == LotState.Open)
        {
            lot.Remaining = (int)Math.Ceiling((lot.EndsAt - now).TotalSeconds);
            lot.State = LotState.Paused;
        }
        else if (action == "resume" && lot.State == LotState.Paused)
        {
            lot.EndsAt = now.AddSeconds(lot.Remaining);
            lot.State = LotState.Open;
        }
        else if (action == "bid" && owner.HasValue && lot.State == LotState.Open)
        {
            var id = await OwnerTeam(owner.Value);
            if (id == lot.LeaderId) throw new RequestError("Your team already leads.");
            var settings = await db.Settings.SingleAsync();
            var team = (await Teams(settings)).Single(t => t.Id == id);
            var price = lot.Price == 0 ? settings.BasePrice!.Value : lot.Price + settings.BidIncrement!.Value;
            if (team.MaxBid < price) throw new RequestError("Squad full or insufficient available points.");
            lot.LeaderId = team.Id;
            lot.Price = price;
            db.Set<AuctionBid>().Add(new AuctionBid { AuctionLotId = lot.Id, FranchiseId = team.Id, Amount = price, At = now });
            lot.EndsAt = now.AddSeconds(lot.Seconds);
        }
        else throw Conflict();
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        await Publish();
        if (expired && action == "bid") throw Conflict();
    }
}

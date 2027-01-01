using Api.Data;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

// Public updates are scoped to the tournament. Commands use authorized HTTP endpoints.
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

public record Candidate(Guid Id, string Name, int Number, string Position, bool HasPhoto, DateTime? PhotoVersion);
public record BidView(string Team, int Amount, DateTime At);
public record LotView(Guid Id, Candidate Player, LotState State, int Price, string? Leader,
    Guid? LeaderId, int Seconds, int Remaining, DateTime EndsAt, List<BidView> Bids);
public record TeamView(Guid Id, string Name, int Places, int Balance, int MaxBid);
public record AuctionView(DateTime Now, int? BasePrice, int? Increment, LotView? Current,
    List<TeamView> Teams, List<LotView> History);
public record AuctionHistory(List<LotView> Items, bool HasMore);
public record StartLot(Guid PlayerId, int Seconds = 30);
public record LotCommand(Guid LotId, int ExpectedPrice, int? Limit = null);

public class AuctionService(AppDbContext db, AuctionBroadcast broadcast, AuctionClock clock)
{
    private IQueryable<PlayerProfile> Eligible() => db.Players.Where(p => !p.Withdrawn && p.FranchiseId == null &&
        db.Registrations.Any(r => r.UserId == p.UserId && r.Status == RegistrationStatus.Approved));

    public Task<List<Candidate>> Candidates() => Eligible()
        .Where(p => !db.Lots.Any(l => l.PlayerId == p.Id && l.ClosedAt == null))
        .OrderBy(p => db.Lots.Any(l => l.PlayerId == p.Id)).ThenBy(p => p.AuctionNumber)
        .Select(p => new Candidate(p.Id, p.FullName, p.AuctionNumber, p.Position, p.Photo != null, p.UpdatedAt)).ToListAsync();

    public async Task<ImageData> Photo(Guid id) =>
        await db.Players.Where(p => p.Id == id && p.Photo != null && db.Registrations.Any(r => r.UserId == p.UserId && r.PublishImage) && db.Lots.Any(l => l.PlayerId == p.Id))
            .Select(p => new ImageData(p.Photo!, p.PhotoType!)).SingleOrDefaultAsync()
            ?? throw new RequestError("Photo unavailable.", 404);

    private record Rules(int? TeamBudget, int? BasePrice, int? BidIncrement, int PlayerSlots);

    private Task<Rules> ReadRules() => db.Settings.Select(s =>
        new Rules(s.TeamBudget, s.BasePrice, s.BidIncrement, s.SquadSize - 1)).SingleAsync();

    private async Task<List<TeamView>> Teams(Rules settings)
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
                l.Player.Photo != null && db.Registrations.Any(r => r.UserId == l.Player.UserId && r.PublishImage), l.Player.UpdatedAt), l.State, l.Price,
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
        var settings = await ReadRules();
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

    private void Publish()
    {
        clock.Wake();
        broadcast.Schedule(db.CupId);
    }

    public async Task Start(StartLot request)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await Lock();
        var settings = await ReadRules();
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
        Publish();
    }

    public async Task Reverse(Guid id)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await Lock();
        if (await db.Lots.AnyAsync(l => l.ClosedAt == null) || await db.Fixtures.AnyAsync(f => f.StartedAt != null))
            throw new RequestError("Reverse sales between lots and before the first kickoff.", 409);
        var lot = await db.Lots.SingleOrDefaultAsync(l => l.Id == id);
        if (lot == null || lot.State != LotState.Sold || lot.LeaderId == null)
            throw new RequestError("This sale is no longer eligible for reversal.", 409);
        lot.State = LotState.Reversed;
        var version = Guid.NewGuid();
        if (await db.Players.Where(p => p.Id == lot.PlayerId && p.FranchiseId == lot.LeaderId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.FranchiseId, (Guid?)null)
                .SetProperty(p => p.IsStarter, false).SetProperty(p => p.IsCaptain,false)
                .SetProperty(p => p.UpdatedAt,DateTime.UtcNow)) != 1) throw Conflict();
        await db.Franchises.Where(f => f.Id == lot.LeaderId).ExecuteUpdateAsync(s => s.SetProperty(f=>f.LineupVersion,version));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        Publish();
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
                if (await db.Players.Where(p=>p.Id == lot.PlayerId && p.FranchiseId == null)
                    .ExecuteUpdateAsync(s=>s.SetProperty(p=>p.FranchiseId,lot.LeaderId).SetProperty(p=>p.UpdatedAt,now)) != 1)
                    throw Conflict();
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
        else if (action == "undo" && lot.State == LotState.Paused && lot.Price > 0)
        {
            var last = await db.Set<AuctionBid>().Where(b => b.AuctionLotId == lot.Id)
                .OrderByDescending(b => b.Amount).Take(2).ToListAsync();
            if (last.Count == 0 || last[0].Amount != lot.Price) throw Conflict();
            db.Remove(last[0]);
            lot.Price = last.ElementAtOrDefault(1)?.Amount ?? 0;
            lot.LeaderId = last.ElementAtOrDefault(1)?.FranchiseId;
            lot.Remaining = lot.Seconds;
        }
        else if (action == "bid" && owner.HasValue && lot.State == LotState.Open)
        {
            var id = await OwnerTeam(owner.Value);
            if (id == lot.LeaderId) throw new RequestError("Your team already leads.");
            var settings = await ReadRules();
            var teams = await Teams(settings);
            var team = teams.Single(t => t.Id == id);
            var price = lot.Price == 0 ? settings.BasePrice!.Value : lot.Price + settings.BidIncrement!.Value;
            if (team.MaxBid < price) throw new RequestError("Squad full or insufficient available points.");
            var ceiling = request.Limit ?? price;
            var step = settings.BidIncrement!.Value;
            if (ceiling < price || ceiling > team.MaxBid || (ceiling - price) % step != 0)
                throw new RequestError($"Choose a maximum between {price} and {team.MaxBid} in steps of {step}.");
            // Store one winning state per action. The incumbent wins tied ceilings.
            var winner = team.Id;
            if (lot.LeaderId is Guid incumbent)
            {
                var previous = await db.Set<AuctionBid>().Where(b => b.AuctionLotId == lot.Id && b.Amount == lot.Price)
                    .Select(b => b.Ceiling).SingleOrDefaultAsync() ?? lot.Price;
                var available = teams.Single(t => t.Id == incumbent).MaxBid;
                previous = Math.Min(previous, lot.Price + Math.Max(0, available - lot.Price) / step * step);
                if (previous >= ceiling)
                {
                    winner = incumbent;
                    price = Math.Min(previous, ceiling + step);
                    ceiling = previous;
                }
                else price = Math.Max(price, previous + step);
            }
            lot.LeaderId = winner;
            lot.Price = price;
            db.Set<AuctionBid>().Add(new AuctionBid { AuctionLotId = lot.Id, FranchiseId = winner, Amount = price, Ceiling = ceiling, At = now });
            lot.EndsAt = now.AddSeconds(lot.Seconds);
        }
        else throw Conflict();
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        Publish();
        if (expired && action == "bid") throw Conflict();
    }
}

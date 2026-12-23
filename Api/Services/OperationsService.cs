using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

public record NewCup(string Name, bool Demo);
public record Controls(bool AutoDelay, DateTimeOffset? AuctionAt);
public record LedgerInput(Guid RequestId, string Kind, string Memo, decimal Amount, Guid? RegistrationId);
public record Classify(Guid[] Ids, bool Demo);

public class OperationsService(AppDbContext db)
{
    // Only public names and routing keys cross competition boundaries.
    public async Task<object> Cups() => await (
        from t in db.Tournaments.IgnoreQueryFilters()
        join s in db.Settings.IgnoreQueryFilters() on t.Id equals s.TournamentId
        where t.IsActive orderby t.CreatedAt
        select new { t.CupId, t.Name, s.Demo }).ToListAsync();

    public async Task<Guid> Create(NewCup request)
    {
        var name = request.Name.Trim();
        if (name.Length is < 2 or > 100) throw new RequestError("Enter a tournament name of 2 to 100 characters.");
        if (await db.Tournaments.IgnoreQueryFilters().AnyAsync(t => t.IsActive && t.Name == name))
            throw new RequestError("Choose a different tournament name.",409);
        var original = db.CupId;
        try
        {
            db.CupId = Guid.NewGuid();
            var season = new Tournament { Name = name, IsActive = true };
            db.Tournaments.Add(season);
            db.Settings.Add(new TournamentSettings { TournamentId = season.Id, Demo = request.Demo });
            await db.SaveChangesAsync();
            return db.CupId;
        }
        finally { db.CupId = original; }
    }

    public async Task Configure(Controls input)
    {
        var settings = await db.Settings.SingleAsync();
        settings.AuctionAt = input.AuctionAt?.UtcDateTime;
        settings.AutoDelay = input.AutoDelay;
        if (!input.AutoDelay) settings.DelayWarning = null;
        await db.SaveChangesAsync();
    }

    public async Task<object> Readiness()
    {
        var s = await db.Settings.Select(x => new { x.MaxTeams, x.SquadSize, x.AutoDelay, x.AuctionAt, x.DelayWarning }).SingleAsync();
        var teams = await db.Franchises.OrderBy(f => f.Name)
            .Select(f => new { f.Name, Missing = s.SquadSize - 1 - db.Players.Count(p => p.FranchiseId == f.Id && !p.Withdrawn) })
            .ToListAsync();
        var games = await db.Fixtures.Where(f => !f.Completed).OrderBy(f => f.Kickoff)
            .Select(f => new { f.HomeId, f.AwayId, f.Kickoff, f.EndsAt, f.Venue, Home = f.Home.Name, Away = f.Away.Name })
            .ToListAsync();
        var conflicts = new List<string>();
        for (var i = 0; i < games.Count; i++)
        {
            var a = games[i];
            for (var j = i+1; j < games.Count && games[j].Kickoff < a.EndsAt; j++)
            {
                var b = games[j];
                if (a.Venue.Trim().Equals(b.Venue.Trim(), StringComparison.OrdinalIgnoreCase) ||
                    a.HomeId == b.HomeId || a.HomeId == b.AwayId || a.AwayId == b.HomeId || a.AwayId == b.AwayId)
                    conflicts.Add($"{a.Home} vs {a.Away} overlaps {b.Home} vs {b.Away} on {b.Kickoff.AddMinutes(330):dd MMM, h:mm tt} IST");
            }
        }
        return new { s.MaxTeams, s.AutoDelay, s.AuctionAt, s.DelayWarning, Teams = teams, Conflicts = conflicts,
            Published = await db.Fixtures.CountAsync(), Upcoming = games.Count,
            Available = await db.Players.CountAsync(p => p.FranchiseId == null && !p.Withdrawn &&
                db.Registrations.Any(r => r.UserId == p.UserId && r.Status == RegistrationStatus.Approved)) };
    }

    public async Task<object> Accounts()
    {
        var demo = await db.Settings.Select(s => s.Demo).SingleAsync();
        var rows = await (from r in db.Registrations
            where r.Status == RegistrationStatus.Approved
            orderby r.SubmittedAt
            select new { r.Id, r.Type, r.IsDemo, r.AmountDeclared,
                Name = r.Type == RegistrationType.Player ?
                    db.Players.Where(p => p.UserId == r.UserId).Select(p => p.FullName).FirstOrDefault() :
                    db.Owners.Where(o => o.UserId == r.UserId).Select(o => o.FullName).FirstOrDefault() }).ToListAsync();
        var lines = await db.Ledger.OrderByDescending(l => l.Created)
            .Select(l => new { l.Kind, l.Memo, l.Amount, l.RegistrationId, l.Created }).ToListAsync();
        var receipts = rows.Where(r => !r.IsDemo || demo).Select(r => new { r.Id, r.Name, r.Type, r.AmountDeclared,
            Refunded = lines.Where(l => l.RegistrationId == r.Id).Sum(l => l.Amount) }).ToList();
        var players = receipts.Where(r => r.Type == RegistrationType.Player).Sum(r => r.AmountDeclared);
        var owners = receipts.Where(r => r.Type == RegistrationType.Owner).Sum(r => r.AmountDeclared);
        decimal Total(string kind) => lines.Where(l => l.Kind == kind).Sum(l => l.Amount);
        var sponsors = Total("Sponsor");
        var refunds = Total("Refund");
        var expenses = Total("Expense");
        return new { demo, players, owners, sponsors, refunds, expenses, net = players + owners + sponsors - refunds - expenses,
            rows, receipts, lines };
    }

    private Task<int> Lock() => db.Settings.ExecuteUpdateAsync(s => s.SetProperty(x => x.UpdatedAt, DateTime.UtcNow));

    public async Task ClassifyEntries(Classify input)
    {
        if (input.Ids.Length is 0 or > 1000) throw new RequestError("Select between 1 and 1000 registrations.");
        await using var tx = await db.Database.BeginTransactionAsync();
        await Lock();
        if (await db.Settings.AnyAsync(x => x.Demo)) throw new RequestError("Test tournaments are always simulated.");
        var rows = await db.Registrations.Where(r => input.Ids.Contains(r.Id) && r.Status == RegistrationStatus.Approved).ToListAsync();
        if (rows.Count != input.Ids.Length || rows.Any(r => r.IsDemo == input.Demo) ||
            await db.Ledger.AnyAsync(l => l.RegistrationId != null && input.Ids.Contains(l.RegistrationId.Value)))
            throw new RequestError("Refresh the list. Only unchanged entries without refunds can be moved.",409);
        foreach (var row in rows) row.IsDemo = input.Demo;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    public async Task Record(LedgerInput input)
    {
        if (input.RequestId == Guid.Empty || input.Kind is not ("Sponsor" or "Refund" or "Expense") ||
            input.Memo.Trim().Length is < 1 or > 150 || input.Amount is <= 0 or > 99999999 ||
            decimal.Round(input.Amount,2) != input.Amount || input.RegistrationId.HasValue != (input.Kind == "Refund"))
            throw new RequestError("Enter a description and a positive amount with up to two decimal places.");
        await using var tx = await db.Database.BeginTransactionAsync();
        await Lock();
        if (await db.Ledger.AnyAsync(l => l.RequestId == input.RequestId))
            throw new RequestError("This entry was already saved. Refresh the ledger.",409);
        if (input.RegistrationId is Guid id)
        {
            var demo = await db.Settings.Select(s => s.Demo).SingleAsync();
            var amount = await db.Registrations.Where(r => r.Id == id && r.Status == RegistrationStatus.Approved && r.IsDemo == demo)
                .Select(r => (decimal?)r.AmountDeclared).SingleOrDefaultAsync();
            var refunded = await db.Ledger.Where(l => l.RegistrationId == id).SumAsync(l => l.Amount);
            if (!amount.HasValue || input.Amount + refunded > amount)
                throw new RequestError("Refund exceeds the remaining registration fee or the entry is unavailable.",409);
        }
        db.Ledger.Add(new LedgerLine { Kind = input.Kind, RegistrationId = input.RegistrationId, RequestId = input.RequestId,
            Amount = input.Amount, Memo = input.Memo.Trim() });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }
}

using Api.Data;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

namespace Api.Services;

public record Kit(string Shirt, string Trim, string Pattern);
public record Notice(string Kind, string Text, DateTime At);

public class CommunityService(AppDbContext db, TimeProvider clock, IConfiguration config)
{
    private Task<Guid> Season() => db.Settings.Select(s => s.TournamentId).SingleAsync();
    private async Task<Franchise> Team(Guid user) =>
        await db.Franchises.SingleOrDefaultAsync(t => t.OwnerUserId == user)
        ?? throw new RequestError("An approved franchise is required.",403);

    public async Task<Kit> Uniform(Guid user, Kit? kit)
    {
        var team = await Team(user);
        if (kit != null)
        {
            static bool Hex(string color) => Regex.IsMatch(color, @"\A#[a-fA-F0-9]{6}\z");
            if (!Hex(kit.Shirt) || !Hex(kit.Trim) || kit.Pattern is not ("Solid" or "Stripes" or "Sash"))
                throw new RequestError("Choose two colours and a shirt design.");
            team.Shirt = kit.Shirt;
            team.Trim = kit.Trim;
            team.Pattern = kit.Pattern;
            await db.SaveChangesAsync();
        }
        return new(team.Shirt, team.Trim, team.Pattern);
    }

    private IQueryable<Bulletin> Published() => db.Bulletins.Where(b => b.Kind != "Schedule" &&
        db.Settings.Any(s => s.TournamentId == b.SeasonId));

    public async Task<object> Feed() => await Published().OrderByDescending(b => b.Created)
        .Select(b => new { b.Id, b.Kind, b.Text, b.Created, HasImage = b.Image != null }).ToListAsync();

    public async Task<ImageData> Picture(Guid id) => await Published().Where(b => b.Id == id && b.Image != null)
        .Select(b => new ImageData(b.Image!, b.Mime!)).SingleOrDefaultAsync() ?? throw new RequestError("Image unavailable.",404);

    public async Task Publish(string kind, string text, IFormFile? photo)
    {
        if (kind is not ("Announcement" or "Sponsor" or "Highlight") || text.Trim().Length is < 1 or > 400 ||
            (kind == "Sponsor" && photo == null) || (kind == "Announcement" && photo != null))
            throw new RequestError("Check the text and include a banner for sponsors.");
        var image = photo == null ? null : await Images.Read(photo);
        db.Bulletins.Add(new Bulletin { SeasonId = await Season(), Kind = kind, Text = text.Trim(),
            Image = image?.Bytes, Mime = image?.ContentType });
        await db.SaveChangesAsync();
    }

    public async Task Remove(Guid id)
    {
        var row = await Published().Where(b => b.Id == id).SingleOrDefaultAsync()
            ?? throw new RequestError("Post unavailable.",404);
        db.Bulletins.Remove(row);
        await db.SaveChangesAsync();
    }

    private IQueryable<PlayerProfile> Pool() => db.Players.Where(p => !p.Withdrawn && p.FranchiseId != null &&
        db.Registrations.Any(r => r.UserId == p.UserId && r.Status == RegistrationStatus.Approved));

    public async Task<object> Poll()
    {
        var season = await Season();
        var votes = db.Votes.Where(v => v.SeasonId == season);
        if (config.GetValue<bool>("Fans:VerifiedOnly"))
            votes = votes.Where(v => db.Users.Any(u => u.Id == v.UserId && u.EmailConfirmed)
                && db.Registrations.Any(r => r.UserId == v.UserId && r.Status == RegistrationStatus.Approved));
        var counts = votes.GroupBy(v => v.PlayerId).Select(g => new { Id = g.Key, Count = g.Count() });
        return await (from p in Pool() join c in counts on p.Id equals c.Id into totals
            from total in totals.DefaultIfEmpty() select new { p.Id, p.FullName, p.AuctionNumber,
            Team = db.Franchises.Where(f => f.Id == p.FranchiseId).Select(f => f.Name).FirstOrDefault(),
            Votes = (int?)total.Count ?? 0 })
            .OrderByDescending(p => p.Votes).ThenBy(p => p.FullName).ToListAsync();
    }

    public async Task<Guid?> Vote(Guid user, Guid? player, bool guest = false)
    {
        var season = await Season();
        var vote = await db.Votes.SingleOrDefaultAsync(v => v.UserId == user && v.SeasonId == season);
        if (player.HasValue)
        {
            if (config.GetValue<bool>("Fans:VerifiedOnly") && (guest || !await db.Users.AnyAsync(u => u.Id == user && u.EmailConfirmed)))
                throw new RequestError("Sign in with a verified tournament account to vote.",403);
            if (!guest && !await db.Registrations.AnyAsync(r => r.UserId == user && r.Status == RegistrationStatus.Approved))
                throw new RequestError("An approved tournament registration is required to vote.",403);
            if (!await Pool().AnyAsync(p => p.Id == player)) throw new RequestError("Choose an active squad player.");
            if (vote == null)
            {
                vote = new FanVote { UserId = user, SeasonId = season };
                db.Votes.Add(vote);
            }
            vote.PlayerId = player.Value;
            await db.SaveChangesAsync();
        }
        return vote?.PlayerId;
    }

    public async Task<object> Inbox(Guid user)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var season = await Season();
        var read = await db.Reads.Where(r => r.UserId == user).Select(r => (DateTime?)r.Through).SingleOrDefaultAsync();
        var registration = await db.Registrations.Where(r => r.UserId == user)
            .Select(r => new { r.Status, r.ReviewedAt, r.RejectionReason }).SingleOrDefaultAsync();
        var team = await db.Franchises.Where(f => f.OwnerUserId == user ||
            db.Players.Any(p => p.UserId == user && p.FranchiseId == f.Id))
            .Select(f => (Guid?)f.Id).SingleOrDefaultAsync();
        var notes = await db.Bulletins.Where(b => b.SeasonId == season && (b.Kind == "Announcement" ||
            (team != null && b.Kind == "Schedule" && (b.Home == team || b.Away == team))))
            .OrderByDescending(b => b.Created).Take(60).Select(b => new Notice(b.Kind,b.Text,b.Created)).ToListAsync();
        if (registration?.ReviewedAt is DateTime at)
            notes.Add(new("Registration", registration.Status == RegistrationStatus.Approved
                ? "Registration approved." : "Registration rejected. " + registration.RejectionReason, at));
        var auction = await db.Settings.Select(s => s.AuctionAt).SingleAsync();
        if (auction.HasValue && auction > now && auction <= now.AddHours(24))
            notes.Add(new("Auction", $"Auction starts {auction.Value.AddMinutes(330):dd MMM, h:mm tt} IST.", auction.Value.AddHours(-24)));
        var first = await db.Lots.OrderBy(l => l.StartedAt).Select(l => (DateTime?)l.StartedAt).FirstOrDefaultAsync();
        if (first.HasValue) notes.Add(new("Auction","Bidding has started.",first.Value));
        if (team.HasValue)
        {
            var sales = await db.Lots.Where(l => l.State == LotState.Sold && l.ClosedAt != null && l.LeaderId == team)
                .Select(l => new { l.Player.FullName, l.Price, l.ClosedAt,
                    Team = db.Franchises.Where(f => f.Id == team).Select(f => f.Name).First() }).ToListAsync();
            notes.AddRange(sales.Select(s => new Notice("Sold",$"{s.FullName} joined {s.Team} for {s.Price} points.",s.ClosedAt!.Value)));
            var next = await db.Fixtures.Where(f => (f.HomeId == team || f.AwayId == team) &&
                !f.Completed && f.StartedAt == null && f.Kickoff >= now && f.Kickoff <= now.AddHours(24))
                .OrderBy(f => f.Kickoff).Select(f => new { f.Kickoff, f.Venue, Home = f.Home.Name, Away = f.Away.Name })
                .FirstOrDefaultAsync();
            if (next != null)
                notes.Add(new("Kickoff", $"{next.Home} vs {next.Away} at {next.Venue}, {next.Kickoff.AddMinutes(330):dd MMM, h:mm tt} IST.",
                    next.Kickoff.AddMinutes(next.Kickoff <= now.AddMinutes(30) ? -30 : -1440)));
        }
        return new { now, Items = notes.OrderByDescending(n => n.At).Select(n =>
            new { n.Kind, n.Text, At = DateTime.SpecifyKind(n.At,DateTimeKind.Utc), Unread = !read.HasValue || n.At > read }) };
    }

    public async Task Mark(Guid user, DateTimeOffset at)
    {
        if (at.UtcDateTime > clock.GetUtcNow().UtcDateTime) throw new RequestError("Refresh notifications.");
        var read = await db.Reads.SingleOrDefaultAsync(r => r.UserId == user);
        if (read == null) db.Reads.Add(new InboxRead { UserId = user, Through = at.UtcDateTime });
        else if (at.UtcDateTime > read.Through) read.Through = at.UtcDateTime;
        await db.SaveChangesAsync();
    }
}

using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

public class ClubService(AppDbContext db)
{
    public async Task<object> Clubs()
    {
        // Dedicated projection keeps account IDs, contact details and payment data private.
        var teams = await (from t in db.Franchises join r in db.Registrations on t.OwnerUserId equals r.UserId
            where r.Status == RegistrationStatus.Approved orderby t.Name
            select new { t.Id, t.Name, t.Shirt, t.Trim, t.Pattern, Owner = t.OwnerName, t.UpdatedAt, Logo = r.PublishImage && t.Logo != null }).ToListAsync();
        var players = await (from p in db.Players join r in db.Registrations on p.UserId equals r.UserId
            where p.FranchiseId != null && r.Status == RegistrationStatus.Approved orderby p.AuctionNumber
            select new { p.Id, p.FranchiseId, Name = p.FullName, p.Position, Number = p.AuctionNumber,
                p.UpdatedAt, Photo = r.PublishImage && p.Photo != null,
                Price = db.Lots.Where(l => l.State == LotState.Sold && l.PlayerId == p.Id && l.LeaderId == p.FranchiseId)
                    .Select(l => (int?)l.Price).FirstOrDefault() }).ToListAsync();
        return teams.Select(t => new { t.Id, t.Name, t.Owner, t.Logo, t.UpdatedAt, t.Shirt, t.Trim, t.Pattern, Players = players.Where(p => p.FranchiseId == t.Id) });
    }

    public async Task<ImageData> Image(Guid id)
    {
        var allowed = db.Registrations.Where(r => r.Status == RegistrationStatus.Approved && r.PublishImage);
        var image = await db.Players.Where(p => p.Id == id && p.FranchiseId != null && p.Photo != null &&
            allowed.Any(r => r.UserId == p.UserId)).Select(p => new ImageData(p.Photo!, p.PhotoType!)).SingleOrDefaultAsync();
        return image ?? await db.Franchises.Where(t => t.Id == id && t.Logo != null &&
            allowed.Any(r => r.UserId == t.OwnerUserId)).Select(t => new ImageData(t.Logo!,t.LogoType!))
            .SingleOrDefaultAsync() ?? throw new RequestError("Image unavailable.",404);
    }

    public async Task<bool> Visibility(Guid user, bool? visible)
    {
        var r = await db.Registrations.SingleOrDefaultAsync(r => r.UserId == user && r.Status == RegistrationStatus.Approved)
            ?? throw new RequestError("Approval required.",403);
        if (visible.HasValue)
        {
            r.PublishImage = visible.Value;
            await db.SaveChangesAsync();
        }
        return r.PublishImage;
    }
}

using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

public class DirectoryService(AppDbContext db)
{
    public async Task<Overview> Summary()
    {
        // Use the amount recorded at registration, even after a fee change.
        var groups = await db.Registrations.GroupBy(r => new { r.Type, r.Status })
            .Select(g => new { g.Key.Type, g.Key.Status, Count = g.Count(), Amount = g.Sum(r => r.IsDemo ? 0m : r.AmountDeclared) })
            .ToListAsync();

        Totals Count(RegistrationType role)
        {
            var rows = groups.Where(g => g.Type == role).ToList();
            int In(RegistrationStatus status) => rows.Where(g => g.Status == status).Sum(g => g.Count);
            return new(rows.Sum(g => g.Count), In(RegistrationStatus.Pending), In(RegistrationStatus.Approved),
                In(RegistrationStatus.Rejected), rows.Where(g => g.Status == RegistrationStatus.Approved).Sum(g => g.Amount));
        }
        return new(Count(RegistrationType.Player), Count(RegistrationType.Owner));
    }

    // The table and workbook share filters. Do not load any image or payment proof bytes.
    public IQueryable<Member> Members(RegistrationType type, RegistrationStatus? status, string? search)
    {
        var text = search?.Trim().ToLowerInvariant() ?? "";
        var number = int.TryParse(text.TrimStart('#'), out var parsed) ? parsed : -1;
        return from r in db.Registrations
               join user in db.Users on r.UserId equals user.Id
               join player in db.Players on r.UserId equals player.UserId into players
               from p in players.DefaultIfEmpty()
               join owner in db.Owners on r.UserId equals owner.UserId into owners
               from o in owners.DefaultIfEmpty()
               join team in db.Franchises on r.UserId equals team.OwnerUserId into owned
               from f in owned.DefaultIfEmpty()
               join squad in db.Franchises on p.FranchiseId equals squad.Id into assigned
               from s in assigned.DefaultIfEmpty()
               let name = p.FullName ?? o.FullName
               let phone = p.Phone ?? o.Phone
               let franchise = f.Name ?? s.Name
               where r.Type == type && (status == null || r.Status == status)
                   && (text == "" || name.ToLower().Contains(text) || user.Email!.ToLower().Contains(text)
                       || phone.Contains(text) || franchise.ToLower().Contains(text)
                       || p.Position.ToLower().Contains(text) || p.AuctionNumber == number)
               orderby name, r.UserId
               select new Member(r.Id, r.UserId, name, user.Email!, phone, r.Status, r.AmountDeclared,
                   (int?)p.AuctionNumber, p.Position, p.JerseySize, (Guid?)f.Id ?? p.FranchiseId,
                   franchise, p.Photo != null || f.Logo != null, r.IsDemo);
    }

    public async Task<MemberPage> List(RegistrationType type, RegistrationStatus? status, string? search, int page)
    {
        var query = Members(type, status, search);
        return new(await query.CountAsync(), await query.Skip((page - 1) * 10).Take(10).ToListAsync());
    }

    public async Task Edit(Guid id, MemberEdit edit)
    {
        var player = await db.Players.SingleOrDefaultAsync(p => p.UserId == id);
        if (player != null)
        {
            if (string.IsNullOrWhiteSpace(edit.Position)) throw new RequestError("Position is required.");
            player.FullName = edit.Name.Trim();
            player.Phone = edit.Phone.Trim();
            player.Position = edit.Position.Trim();
            player.JerseySize = edit.JerseySize?.Trim();
            player.UpdatedAt = DateTime.UtcNow;
        }
        else
        {
            var owner = await db.Owners.SingleOrDefaultAsync(o => o.UserId == id)
                ?? throw new RequestError("Profile not found.", 404);
            owner.FullName = edit.Name.Trim();
            owner.Phone = edit.Phone.Trim();
            owner.UpdatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync();
    }

    public async Task<ImageData> Image(Guid id)
    {
        var photo = await db.Players.Where(p => p.UserId == id && p.Photo != null)
            .Select(p => new ImageData(p.Photo!, p.PhotoType!)).SingleOrDefaultAsync();
        return photo ?? await db.Franchises.Where(f => f.OwnerUserId == id && f.Logo != null)
            .Select(f => new ImageData(f.Logo!, f.LogoType!)).SingleOrDefaultAsync()
            ?? throw new RequestError("Image not found.", 404);
    }

    public async Task Upload(Guid id, IFormFile file)
    {
        var image = await Images.Read(file);
        var player = await db.Players.SingleOrDefaultAsync(p => p.UserId == id);
        if (player != null)
        {
            player.Photo = image.Bytes;
            player.PhotoType = image.ContentType;
            player.UpdatedAt = DateTime.UtcNow;
        }
        else
        {
            var team = await db.Franchises.SingleOrDefaultAsync(f => f.OwnerUserId == id)
                ?? throw new RequestError("Franchise not found.", 404);
            team.Logo = image.Bytes;
            team.LogoType = image.ContentType;
            team.UpdatedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync();
    }
}

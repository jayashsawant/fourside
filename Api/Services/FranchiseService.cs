using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

public class FranchiseService(AppDbContext db, StandingsCache cache)
{
    private Task<bool> Approved(Guid ownerId) => db.Registrations.AnyAsync(r =>
        r.UserId == ownerId && r.Type == RegistrationType.Owner && r.Status == RegistrationStatus.Approved);

    public async Task<FranchiseDto> ForOwner(Guid userId, OwnerEdit? edit = null)
    {
        if (!await Approved(userId)) throw new RequestError("Owner approval required.", 403);
        var team = await db.Franchises.SingleOrDefaultAsync(f => f.OwnerUserId == userId) ?? throw Missing();
        return await Save(team, edit);
    }

    public async Task<FranchiseDto> ForAdmin(Guid id, AdminEdit? edit = null)
    {
        var team = await db.Franchises.FindAsync(id) ?? throw Missing();
        if (edit == null) return await Save(team, null);
        if (!await Approved(edit.OwnerUserId)) throw new RequestError("Select an approved owner.");
        if (await db.Franchises.AnyAsync(f => f.Id != id && f.OwnerUserId == edit.OwnerUserId))
            throw new RequestError("Owner already has a franchise.", 409);
        if (team.OwnerUserId != edit.OwnerUserId)
        {
            team.OwnerUserId = edit.OwnerUserId;
            team.OwnerIsStarter = team.OwnerIsCaptain = false;
            team.LineupVersion = Guid.NewGuid();
        }
        team.LogoUrl = edit.LogoUrl;
        return await Save(team, new OwnerEdit(edit.Name, edit.OwnerName, edit.OwnerContactNumber));
    }

    private async Task<FranchiseDto> Save(Franchise team, OwnerEdit? edit)
    {
        if (edit != null)
        {
            team.Name = edit.Name.Trim();
            team.OwnerName = edit.OwnerName.Trim();
            team.OwnerContactNumber = edit.OwnerContactNumber.Trim();
            team.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            cache.Invalidate();
        }
        return new(team.Id, team.Name, team.OwnerName, team.OwnerContactNumber, team.LogoUrl, team.OwnerUserId);
    }

    private static RequestError Missing() => new("Franchise not found.", 404);
}

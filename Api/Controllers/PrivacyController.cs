using System.ComponentModel.DataAnnotations;
using Api.Data;
using Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Api.Controllers;

[ApiController, Authorize(Roles = Roles.Admin), Route("api/admin/privacy"), ResponseCache(NoStore = true)]
public class PrivacyController(AppDbContext db, UserManager<AppUser> users) : ControllerBase
{
    public record Purge([Range(30,3650)] int Days, int Count, [Required] string Confirmation);
    public record Remove([Required, EmailAddress, MaxLength(256)] string Email, [Required] string Confirmation);

    private IQueryable<Registration> Expired(int days)
    {
        var cutoff = DateTime.UtcNow.AddDays(-days);
        return db.Registrations.Where(r => r.Status != RegistrationStatus.Pending &&
            r.ReviewedAt < cutoff && r.ScreenshotContentType != "");
    }

    [HttpGet("proofs")]
    public Task<int> Preview([Range(30,3650)] int days) => Expired(days).CountAsync();

    [HttpPost("proofs")]
    public async Task Clear(Purge input)
    {
        if (input.Confirmation != "REMOVE" || input.Count < 1) throw new RequestError("Confirm removal.");
        await using var tx = await db.Database.BeginTransactionAsync();
        var count = await Expired(input.Days).ExecuteUpdateAsync(u => u.SetProperty(r=>r.ScreenshotBytes,Array.Empty<byte>())
            .SetProperty(r=>r.ScreenshotContentType,""));
        if (count != input.Count) throw new RequestError("The selection changed. Preview again.",409);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    // Remove a rejected signup only. Preserve competition history and accounts shared by other cups.
    [HttpPost("rejected/{id:guid}")]
    public async Task Delete(Guid id, Remove input)
    {
        if (input.Confirmation != "DELETE") throw new RequestError("Type DELETE to confirm.");
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var row = await db.Registrations.Where(r => r.Id == id && r.Status == RegistrationStatus.Rejected)
            .Select(r => new { r.UserId,r.Type }).SingleOrDefaultAsync() ?? throw new RequestError("Only rejected registrations may be removed.",409);
        var user = await users.FindByIdAsync(row.UserId.ToString());
        if (user == null || !string.Equals(input.Email.Trim(),user.Email,StringComparison.OrdinalIgnoreCase) ||
            !(await users.GetRolesAsync(user)).SequenceEqual([row.Type.ToString()]) ||
            await db.Franchises.AnyAsync(t => t.OwnerUserId == row.UserId) ||
            await db.Players.AnyAsync(p => p.UserId == row.UserId && p.FranchiseId != null) ||
            await db.Ledger.AnyAsync(l => l.RegistrationId == id))
            throw new RequestError("Check the email and tournament history.",409);

        if (await db.Registrations.Where(r=>r.Id==id && r.Status == RegistrationStatus.Rejected).ExecuteDeleteAsync() != 1)
            throw new RequestError("Registration changed. Refresh the queue.",409);
        await db.Players.Where(p=>p.UserId==row.UserId).ExecuteDeleteAsync();
        await db.Owners.Where(o=>o.UserId==row.UserId).ExecuteDeleteAsync();
        await db.Reads.Where(r=>r.UserId==row.UserId).ExecuteDeleteAsync();
        if (!await db.Registrations.IgnoreQueryFilters().AnyAsync(r=>r.UserId==row.UserId))
        {
            await db.RefreshGrants.Where(g=>g.UserId==row.UserId).ExecuteDeleteAsync();
            if (!(await users.DeleteAsync(user)).Succeeded) throw new RequestError("Account changed. Refresh the queue.",409);
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }
}

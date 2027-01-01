using System.ComponentModel.DataAnnotations;
using Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

public record CounterRow(Guid Id, string Email, bool Enabled, bool AssignedHere);
public record NewCounter([Required, EmailAddress, MaxLength(256)] string Email,
    [Required, MaxLength(256)] string Password);
public record CounterAccess([Required] bool? Enabled);
public record CounterPassword([Required, MaxLength(256)] string Password);

public class ScoreCounterService(AppDbContext db, UserManager<AppUser> users)
{
    public async Task<List<CounterRow>> List()
    {
        var counters = await users.GetUsersInRoleAsync(Roles.ScoreCounter);
        return counters.OrderBy(u => u.Email)
            .Select(u => new CounterRow(u.Id, u.Email!, u.ScoringSession.HasValue, u.CounterCupId == db.CupId)).ToList();
    }

    public async Task Create(NewCounter input)
    {
        var email = input.Email.Trim();
        if (await users.FindByEmailAsync(email) != null)
            throw new RequestError("This email already has an account.", 409);

        await using var tx = await db.Database.BeginTransactionAsync();
        var user = new AppUser { UserName = email, Email = email, CounterCupId = db.CupId, ScoringSession = Guid.NewGuid() };
        Check(await users.CreateAsync(user, input.Password));
        Check(await users.AddToRoleAsync(user, Roles.ScoreCounter));
        await tx.CommitAsync();
    }

    private async Task<AppUser> Counter(Guid id)
    {
        var user = await users.FindByIdAsync(id.ToString());
        if (user == null || !await users.IsInRoleAsync(user, Roles.ScoreCounter))
            throw new RequestError("ScoreCounter account not found.", 404);
        return user;
    }

    public async Task Assign(Guid id)
    {
        var user = await Counter(id);
        user.CounterCupId = db.CupId;
        Check(await users.UpdateAsync(user));
    }

    public async Task Access(Guid id, bool enabled)
    {
        var user = await Counter(id);
        if (enabled == user.ScoringSession.HasValue) return;
        user.ScoringSession = enabled ? Guid.NewGuid() : null;
        Check(await users.UpdateAsync(user));
    }

    public async Task Password(Guid id, CounterPassword input)
    {
        var user = await Counter(id);
        if (user.ScoringSession.HasValue) user.ScoringSession = Guid.NewGuid();
        var token = await users.GeneratePasswordResetTokenAsync(user);
        Check(await users.ResetPasswordAsync(user, token, input.Password));
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new RequestError(string.Join(" ", result.Errors.Select(e => e.Description)));
    }
}

using Api.Data;
using Microsoft.AspNetCore.Identity;

namespace Api.Services;

public static class Roles
{
    public const string Admin = "Admin";
    public const string Owner = "Owner";
    public const string Player = "Player";
    public const string ScoreCounter = "ScoreCounter";
}

public class IdentitySeeder(RoleManager<IdentityRole<Guid>> roles,
    UserManager<AppUser> users, IConfiguration config)
{
    public async Task SeedAsync()
    {
        var email = config["Admin:Email"] ?? throw new InvalidOperationException("Missing Admin:Email");
        foreach (var name in new[] { Roles.Admin, Roles.Owner, Roles.Player, Roles.ScoreCounter })
        {
            if (!await roles.RoleExistsAsync(name))
                Check(await roles.CreateAsync(new IdentityRole<Guid>(name)));
        }

        var admin = await users.FindByEmailAsync(email);
        if (admin != null)
        {
            // Never grant privileges to an existing registration just because its email matches.
            if (!await users.IsInRoleAsync(admin, Roles.Admin))
                throw new InvalidOperationException("Admin email belongs to a different account.");
            return;
        }

        var password = config["Admin:Password"] ?? throw new InvalidOperationException("Missing Admin:Password");
        admin = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
        Check(await users.CreateAsync(admin, password));
        Check(await users.AddToRoleAsync(admin, Roles.Admin));
    }

    // Maintenance only. Startup must never overwrite a password or promote a user.
    public async Task RotateAdminAsync()
    {
        var email = config["Admin:Email"] ?? throw new InvalidOperationException("Missing Admin email.");
        var password = config["Admin:Password"] ?? throw new InvalidOperationException("Missing replacement.");
        var admin = await users.FindByEmailAsync(email);
        if (admin == null || !await users.IsInRoleAsync(admin, Roles.Admin))
            throw new InvalidOperationException("Configured Admin was not found.");
        if (await users.CheckPasswordAsync(admin, password)) return;
        var reset = await users.GeneratePasswordResetTokenAsync(admin);
        Check(await users.ResetPasswordAsync(admin, reset, password));
        if (!await users.CheckPasswordAsync(admin, password))
            throw new InvalidOperationException("Admin password verification failed.");
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(", ", result.Errors.Select(e => e.Code)));
    }
}

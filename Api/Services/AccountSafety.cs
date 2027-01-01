using Api.Data;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;

namespace Api.Services;

public class AccountSafety(UserManager<AppUser> users, AccountLimits limits, ResetMail transport, RecoveryQueue queue,
    IConfiguration config, IWebHostEnvironment env, IMemoryCache memory, ILogger<AccountSafety> log, IDataProtectionProvider protection)
{
    private readonly IDataProtector retry = protection.CreateProtector("Fourside.RefreshRetry.v1");
    public bool Verify => config.GetValue("Mail:RequireVerification", env.IsProduction() && transport.Ready);
    public bool Notices => config.GetValue("Mail:NotifyReviews", false);

    public async Task Invite(AppUser user)
    {
        if (!transport.Ready || user.EmailConfirmed || user.Email == null || !limits.AllowMail(user.Id, "verify")) return;
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        var link = transport.WebUrl + "/verify#id=" + user.Id + "&token=" + Uri.EscapeDataString(token);
        queue.Notify(user.Email, "Verify your Fourside email", $"Confirm your email within 30 minutes.\n\n{link}\n\nIgnore this message if you didn't register.");
    }

    public async Task Validate(AppUser? user, LoginRequest input)
    {
        const string invalid = "Invalid email or password.";
        if (user == null)
        {
            // Keep the password hashing work comparable for unknown accounts.
            _ = users.PasswordHasher.HashPassword(new AppUser(), input.Password);
            throw new RequestError(invalid, 401);
        }
        if (await users.IsLockedOutAsync(user)) throw new RequestError(invalid,401);
        var password = await users.CheckPasswordAsync(user, input.Password);
        var code = input.Code?.Trim() ?? "";
        if (password && user.TwoFactorEnabled && code == "")
            throw new RequestError("Enter your authenticator or recovery code.",401);
        var verified = password && (!user.TwoFactorEnabled ||
            (code.Length == 6 ? await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, code)
                : (await users.RedeemTwoFactorRecoveryCodeAsync(user, code)).Succeeded));
        if (!verified)
        {
            if (await users.IsInRoleAsync(user, Roles.Admin))
            {
                await users.AccessFailedAsync(user);
                if (await users.IsLockedOutAsync(user))
                {
                    log.LogWarning("Admin login temporarily locked after failed attempts.");
                    if (user.Email != null && limits.AllowMail(user.Id, "alert"))
                        queue.Notify(user.Email, "Fourside sign-in alert", "Several failed sign-ins locked your administrator account for five minutes. Review your devices if this was unexpected.");
                }
                await Task.Delay(100 * Math.Clamp(user.AccessFailedCount, 1, 5));
            }
            throw new RequestError(invalid, 401);
        }
        if (user.AccessFailedCount != 0) await users.ResetAccessFailedCountAsync(user);
    }

    public IssuedSession? Retry(string hash, Guid retryId)
    {
        if (retryId == Guid.Empty || memory.Get<string>((hash,retryId)) is not string value) return null;
        return JsonSerializer.Deserialize<IssuedSession>(retry.Unprotect(value));
    }
    public void Remember(string hash, Guid retryId, IssuedSession session)
    {
        if (retryId != Guid.Empty) memory.Set((hash,retryId), retry.Protect(JsonSerializer.Serialize(session)), TimeSpan.FromSeconds(25));
    }
}

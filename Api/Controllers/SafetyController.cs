using System.ComponentModel.DataAnnotations;
using Api.Data;
using Microsoft.EntityFrameworkCore;
using Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController, Route("api/auth"), ResponseCache(NoStore = true)]
public class SafetyController(UserManager<AppUser> users, AccountSafety safety, AccountLimits limits, IUserStore<AppUser> store, AppDbContext db) : ControllerBase
{
    public record Recipient([Required, EmailAddress, MaxLength(256)] string Email);
    public record Confirmation(Guid Id, [Required, MaxLength(2048)] string Token);
    public record Setup([Required, MaxLength(256)] string Password, [MaxLength(6)] string? Code);

    [HttpPost("resend")]
    public async Task Resend(Recipient request)
    {
        limits.Check("resend", request.Email);
        if (await users.FindByEmailAsync(request.Email.Trim()) is { } user) await safety.Invite(user);
    }

    [HttpPost("verify")]
    public async Task Verify(Confirmation request)
    {
        var user = await users.FindByIdAsync(request.Id.ToString());
        if (user == null || !(await users.ConfirmEmailAsync(user,request.Token)).Succeeded)
            throw new RequestError("Verification link expired or invalid. Request another link.");
    }

    [Authorize, HttpGet("safety")]
    public async Task<object> Status()
    {
        var user = (await users.FindByIdAsync(User.FindFirst("sub")!.Value))!;
        return new { admin = User.IsInRole(Roles.Admin), user.TwoFactorEnabled, user.EmailConfirmed };
    }

    [Authorize(Roles = Roles.Admin), HttpPost("authenticator")]
    public async Task<object> Configure(Setup request)
    {
        var user = (await users.FindByIdAsync(User.FindFirst("sub")!.Value))!;
        limits.Check("mfa", user.Id.ToString());
        if (user.TwoFactorEnabled || !await users.CheckPasswordAsync(user,request.Password))
            throw new RequestError("Check your password and two-step settings.");
        if (string.IsNullOrWhiteSpace(request.Code))
        {
            // Identity's reset method signs out the session in the middle of setup.
            await ((IUserAuthenticatorKeyStore<AppUser>)store).SetAuthenticatorKeyAsync(user,users.GenerateNewAuthenticatorKey(),HttpContext.RequestAborted);
            if (!(await users.UpdateAsync(user)).Succeeded) throw new RequestError("Retry setup.");
            var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user,8) ?? throw new RequestError("Retry setup.");
            return new { key = await users.GetAuthenticatorKeyAsync(user), codes };
        }
        if (!await users.VerifyTwoFactorTokenAsync(user,TokenOptions.DefaultAuthenticatorProvider,request.Code))
            throw new RequestError("Check the six-digit code.");
        await using var tx = await db.Database.BeginTransactionAsync();
        if (!(await users.SetTwoFactorEnabledAsync(user,true)).Succeeded) throw new RequestError("Retry setup.");
        await db.RefreshGrants.Where(g => g.UserId == user.Id).ExecuteDeleteAsync();
        await tx.CommitAsync();
        return new { enabled = true };
    }
}

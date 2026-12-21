using Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Mail;

namespace Api.Services;

public interface IResetMail
{
    bool Ready { get; }
    Task Send(string email, string token);
}

public class ResetMail(IConfiguration config) : IResetMail
{
    public bool Ready => !string.IsNullOrWhiteSpace(config["Mail:Host"]) &&
        !string.IsNullOrWhiteSpace(config["Mail:From"]) &&
        Uri.TryCreate(config["Mail:WebUrl"], UriKind.Absolute, out var url) &&
        (url.Scheme == "https" || url.IsLoopback && url.Scheme == "http");

    public async Task Send(string email, string token)
    {
        // Use a configured origin. Fragments stay out of HTTP logs.
        var link = config["Mail:WebUrl"]!.TrimEnd('/') + "/recover#email=" + Uri.EscapeDataString(email)
            + "&token=" + Uri.EscapeDataString(token);
        using var mail = new MailMessage(config["Mail:From"]!, email, "Reset your Fourside password",
            $"Use this link within 30 minutes to reset your password.\n\n{link}\n\nIgnore this email if you did not request it.");
        using var smtp = new SmtpClient(config["Mail:Host"], config.GetValue("Mail:Port", 587))
        {
            EnableSsl = true, Credentials = new NetworkCredential(config["Mail:User"], config["Mail:Password"])
        };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await smtp.SendMailAsync(mail, timeout.Token);
    }
}

public class RecoveryService(UserManager<AppUser> users, AccountLimits limits, AppDbContext db,
    IResetMail mail, ILogger<RecoveryService> log)
{
    public async Task Request(string email)
    {
        limits.Check("forgot", email);
        if (!mail.Ready) throw new RequestError("Email recovery is not configured. Please contact the organiser.", 503);
        var user = await users.FindByEmailAsync(email.Trim());
        if (user?.Email == null) return;
        var token = await users.GeneratePasswordResetTokenAsync(user);
        try { await mail.Send(user.Email, token); }
        catch (Exception e) when (e is SmtpException or OperationCanceledException or FormatException)
        {
            log.LogWarning("Recovery mail delivery failed. Check the mail service.");
        }
    }

    public async Task Reset(string email, string token, string password)
    {
        limits.Check("reset", email);
        var user = await users.FindByEmailAsync(email.Trim());
        const string invalid = "This link is invalid or expired. Request a new link.";
        if (user == null) throw new RequestError(invalid);
        await using var tx = await db.Database.BeginTransactionAsync();
        var result = await users.ResetPasswordAsync(user, token, password);
        if (!result.Succeeded)
            throw new RequestError(result.Errors.Any(e => e.Code is "InvalidToken" or "ConcurrencyFailure")
                ? invalid : string.Join(" ", result.Errors.Select(e => e.Description)));
        await db.RefreshGrants.Where(g => g.UserId == user.Id).ExecuteDeleteAsync();
        await tx.CommitAsync();
    }
}

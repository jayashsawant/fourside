using Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Mail;
using System.Threading.Channels;

namespace Api.Services;

public interface IResetMail
{
    bool Ready { get; }
    Task Send(string email, string token);
}

// Keep credentials on the server and never forward the API key to a redirect.
public sealed class ResetMail(IConfiguration config, IHttpClientFactory clients) : IResetMail
{
    private readonly bool useGmail = config["Mail:GmailCredentials"] is not null;
    private readonly GmailResetMail? gmail = GmailResetMail.Parse(config["Mail:GmailCredentials"]);
    public string Provider => useGmail ? "Gmail" : !string.IsNullOrWhiteSpace(BrevoKey) ? "Brevo" : "SMTP";
    private string? BrevoKey => config["Mail:BrevoApiKey"]?.Trim();
    private string? Sender => useGmail ? gmail?.Sender : config["Mail:From"]?.Trim();
    public string? WebUrl => (config["Mail:WebUrl"] ?? config["RENDER_EXTERNAL_URL"])?.Trim().TrimEnd('/');

    public bool Ready =>
        (useGmail ? gmail is not null :
            !string.IsNullOrWhiteSpace(BrevoKey) || !string.IsNullOrWhiteSpace(config["Mail:Host"])) &&
        MailAddress.TryCreate(Sender, out var from) && from.Address == Sender &&
        Uri.TryCreate(WebUrl, UriKind.Absolute, out var url) &&
        (url.Scheme == "https" || url.IsLoopback && url.Scheme == "http") &&
        url.UserInfo.Length == 0 && url.PathAndQuery == "/" && url.Fragment.Length == 0;

    public async Task Send(string email, string token)
    {
        if (!Ready) throw new InvalidOperationException("Recovery mail settings are incomplete.");
        // The configured origin is independent of request headers. Fragments stay out of server logs.
        var link = WebUrl + "/recover#email=" + Uri.EscapeDataString(email)
            + "&token=" + Uri.EscapeDataString(token);
        const string subject = "Reset your Fourside password";
        var body = $"Use this link within 30 minutes to reset your Fourside password.\n\n{link}\n\n"
            + "If you didn't request this change, ignore this email. Never share this link.";
        await Deliver(email, subject, body);
    }

    public async Task Deliver(string email, string subject, string body)
    {
        if (!Ready) throw new InvalidOperationException("Mail unavailable.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        if (gmail is not null)
        {
            using var client = clients.CreateClient("RecoveryMail");
            await gmail.Send(client, Sender!, email, subject, body, timeout.Token);
            return;
        }
        if (!string.IsNullOrWhiteSpace(BrevoKey))
        {
            using var client = clients.CreateClient("RecoveryMail");
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.brevo.com/v3/smtp/email");
            request.Headers.Add("api-key", BrevoKey);
            request.Content = JsonContent.Create(new
            {
                sender = new { name = "Fourside", email = Sender },
                to = new[] { new { email } },
                subject,
                textContent = body
            });
            using var response = await client.SendAsync(request, timeout.Token);
            response.EnsureSuccessStatusCode();
            return;
        }

        using var mail = new MailMessage(Sender!, email, subject, body);
        using var smtp = new SmtpClient(config["Mail:Host"], config.GetValue("Mail:Port", 587))
        {
            EnableSsl = true, Credentials = new NetworkCredential(config["Mail:User"], config["Mail:Password"])
        };
        await smtp.SendMailAsync(mail, timeout.Token);
    }
}

// Keep provider latency out of the public response for both known and unknown addresses.
public sealed class RecoveryQueue(ResetMail transport, ILogger<RecoveryQueue> log) : BackgroundService, IResetMail
{
    private readonly Channel<(string Email, string Token, string? Subject)> pending =
        Channel.CreateBounded<(string, string, string?)>(new BoundedChannelOptions(64) { SingleReader = true });
    public bool Ready => transport.Ready;

    public Task Send(string email, string token)
    {
        if (!pending.Writer.TryWrite((email, token, null)))
            log.LogWarning("Recovery mail queue is full.");
        return Task.CompletedTask;
    }

    public void Notify(string email, string subject, string body)
    {
        if (Ready && !pending.Writer.TryWrite((email, body, subject)))
            log.LogWarning("Notification queue full.");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var item in pending.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                if (item.Subject == null) await transport.Send(item.Email, item.Token);
                else await transport.Deliver(item.Email, item.Subject, item.Token);
                log.LogInformation("Message accepted by the email provider. Provider {Provider}", transport.Provider);
            }
            catch (GmailDeliveryException ex)
            {
                log.LogWarning("Gmail password reset {Stage} failed. HTTP status {Status}.", ex.Stage, ex.Status);
            }
            catch (HttpRequestException ex)
            {
                log.LogWarning("{Provider} password reset request failed. HTTP status {Status}.", transport.Provider, (int?)ex.StatusCode);
            }
            catch (Exception ex)
            {
                // Never log a provider response, recipient, reset link or credential.
                log.LogWarning("Password reset delivery failed ({ErrorType}).", ex.GetType().Name);
            }
        }
    }
}

public class RecoveryService(UserManager<AppUser> users, AccountLimits limits, AppDbContext db, IResetMail mail)
{
    public async Task Request(string email)
    {
        limits.Check("forgot", email);
        if (!mail.Ready) throw new RequestError("Email recovery is not configured. Please contact the organiser.", 503);
        var user = await users.FindByEmailAsync(email.Trim());
        if (user?.Email == null || !limits.AllowMail(user.Id, "reset")) return;
        var token = await users.GeneratePasswordResetTokenAsync(user);
        await mail.Send(user.Email, token);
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

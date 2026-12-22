using System.Net.Http.Headers;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace Api.Services;

// The desktop setup helper supplies one private JSON setting, atomically.
internal sealed class GmailResetMail
{
    private readonly string clientId;
    private readonly string clientSecret;
    private readonly string refreshToken;

    public string Sender { get; }

    private GmailResetMail(string id, string secret, string refresh, string sender) =>
        (clientId, clientSecret, refreshToken, Sender) = (id, secret, refresh, sender);

    public static GmailResetMail? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var data = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (data is null ||
                !data.TryGetValue("from", out var sender) || string.IsNullOrWhiteSpace(sender) ||
                !data.TryGetValue("client_id", out var id) || string.IsNullOrWhiteSpace(id) ||
                !data.TryGetValue("client_secret", out var secret) || string.IsNullOrWhiteSpace(secret) ||
                !data.TryGetValue("refresh_token", out var refresh) || string.IsNullOrWhiteSpace(refresh))
                return null;
            return new(id, secret, refresh, sender);
        }
        catch (JsonException) { return null; }
    }

    private static string Mailbox(string value)
    {
        // These values go directly into MIME headers. Accept one bare address only.
        if (value.Any(c => c < '!' || c > '~') ||
            !MailAddress.TryCreate(value, out var parsed) || parsed.Address != value)
            throw new FormatException("Invalid recovery mailbox.");
        return parsed.Address;
    }

    public async Task Send(HttpClient client, string from, string to, string subject, string body, CancellationToken ct)
    {
        var text = Convert.ToBase64String(Encoding.UTF8.GetBytes(body.ReplaceLineEndings("\r\n")),
            Base64FormattingOptions.InsertLineBreaks);
        var message = $"From: Fourside <{Mailbox(from)}>\r\nTo: <{Mailbox(to)}>\r\n" +
            $"Subject: {subject}\r\nDate: {DateTimeOffset.UtcNow:R}\r\nMIME-Version: 1.0\r\n" +
            $"Content-Type: text/plain; charset=utf-8\r\nContent-Transfer-Encoding: base64\r\n\r\n{text}\r\n";

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = clientId, ["client_secret"] = clientSecret,
            ["refresh_token"] = refreshToken, ["grant_type"] = "refresh_token"
        });
        using var auth = await client.PostAsync("https://oauth2.googleapis.com/token", form, ct);
        if (!auth.IsSuccessStatusCode)
            throw new GmailDeliveryException("authorization", (int)auth.StatusCode);
        using var credentials = JsonDocument.Parse(await auth.Content.ReadAsByteArrayAsync(ct));
        if (!credentials.RootElement.TryGetProperty("access_token", out var field) ||
            string.IsNullOrWhiteSpace(field.GetString()))
            throw new GmailDeliveryException("authorization", (int)auth.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Post,
            "https://gmail.googleapis.com/gmail/v1/users/me/messages/send");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", field.GetString());
        request.Content = JsonContent.Create(new { raw = WebEncoders.Base64UrlEncode(Encoding.ASCII.GetBytes(message)) });
        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            throw new GmailDeliveryException("send", (int)response.StatusCode);
    }
}

// Only local stage names and HTTP status codes may reach delivery logs.
internal sealed class GmailDeliveryException(string stage, int status) : Exception
{
    public string Stage => stage;
    public int Status => status;
}

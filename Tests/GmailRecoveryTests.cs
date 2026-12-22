using Api.Services;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Tests;

public class GmailRecoveryTests
{
    private const string Settings = """
        {"from":"club@example.test","client_id":"desktop.test","client_secret":"secret + /","refresh_token":"refresh+/="}
        """;

    private sealed class Google(HttpStatusCode status = HttpStatusCode.OK, bool denyRefresh = false)
        : HttpMessageHandler, IHttpClientFactory
    {
        public int Calls { get; private set; }
        public string? Message { get; private set; }
        public HttpClient CreateClient(string name)
        {
            Assert.Equal("RecoveryMail", name);
            return new HttpClient(this, false);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.False(request.Headers.Contains("api-key"));
            if (Calls == 1)
            {
                Assert.Equal("https://oauth2.googleapis.com/token", request.RequestUri!.AbsoluteUri);
                Assert.Null(request.Headers.Authorization);
                var fields = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(ct));
                Assert.Equal(4, fields.Count);
                Assert.Equal("refresh_token", fields["grant_type"]);
                Assert.Equal("desktop.test", fields["client_id"]);
                Assert.Equal("secret + /", fields["client_secret"]);
                Assert.Equal("refresh+/=", fields["refresh_token"]);
                return denyRefresh ? new(HttpStatusCode.BadRequest) { Content = new StringContent("private response") }
                    : new(HttpStatusCode.OK) { Content = JsonContent.Create(new { access_token = "test-token" }) };
            }
            Assert.Equal(2, Calls);
            Assert.Equal("https://gmail.googleapis.com/gmail/v1/users/me/messages/send", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer test-token", request.Headers.Authorization!.ToString());
            var payload = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            var raw = payload.GetProperty("raw").GetString()!;
            Assert.Matches("^[a-zA-Z0-9_-]+$", raw);
            Message = Encoding.ASCII.GetString(WebEncoders.Base64UrlDecode(raw));
            return new(status) { Content = new StringContent("private response") };
        }
    }

    private static ResetMail Transport(Google google, string settings = Settings) => new(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Mail:GmailCredentials"] = settings,
            ["Mail:From"] = "previous@example.test",
            ["Mail:BrevoApiKey"] = "previous-key",
            ["RENDER_EXTERNAL_URL"] = "https://fourside.example.test/"
        }).Build(), google);

    [Fact]
    public async Task GmailUsesClubSenderAndSingleRecipientWithEncodedResetLink()
    {
        using var google = new Google();
        var mail = Transport(google);
        Assert.True(mail.Ready);
        await mail.Send("recipient+tag@example.test", "+/=sample");
        var parts = google.Message!.Split("\r\n\r\n");
        Assert.Equal(2, parts.Length);
        Assert.Contains("From: Fourside <club@example.test>", parts[0]);
        Assert.Contains("To: <recipient+tag@example.test>", parts[0]);
        Assert.Contains("Subject: Reset your Fourside password", parts[0]);
        Assert.DoesNotContain("previous", parts[0]);
        var body = Encoding.UTF8.GetString(Convert.FromBase64String(parts[1]));
        Assert.Contains("https://fourside.example.test/recover#email=recipient%2Btag%40example.test&token=%2B%2F%3Dsample", body);
        Assert.Contains("30 minutes", body);
    }

    [Theory]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData("{}")]
    [InlineData("{\"client_id\":\"test\",\"from\":\"club@example.test\"}")]
    public void BrokenGmailSettingsDoNotFallBackToBrevo(string settings)
    {
        using var google = new Google();
        Assert.False(Transport(google, settings).Ready);
    }

    [Theory]
    [InlineData(true, 400)]
    [InlineData(false, 403)]
    [InlineData(false, 429)]
    public async Task GoogleFailuresDoNotExposeResponsesOrResend(bool denyRefresh, int status)
    {
        using var google = new Google((HttpStatusCode)status, denyRefresh);
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => Transport(google).Send("player@example.test", "sample"));
        Assert.Equal("GmailDeliveryException", ex.GetType().Name);
        Assert.DoesNotContain("private response", ex.ToString());
        Assert.Equal(denyRefresh ? 1 : 2, google.Calls);
    }

    [Fact]
    public async Task CannotInjectAdditionalMailHeaders()
    {
        using var google = new Google();
        await Assert.ThrowsAsync<FormatException>(() => Transport(google).Send(
            "player@example.test\r\nBcc: someone@example.test", "sample"));
        Assert.Equal(0, google.Calls);
    }
}

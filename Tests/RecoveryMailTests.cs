using Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Api.Data;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Tests;

public partial class RegistrationTests
{
    private sealed class MailCapture : HttpMessageHandler
    {
        public TaskCompletionSource<(Uri? Uri, string Key, JsonElement Body)> Sent { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var json = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            Sent.TrySetResult((request.RequestUri, request.Headers.GetValues("api-key").Single(), json));
            return new HttpResponseMessage(HttpStatusCode.Created);
        }
    }

    [Fact]
    public async Task BrevoResetLinkWorksOnceWithoutSendingRealEmail()
    {
        var capture = new MailCapture();
        var key = Guid.NewGuid().ToString();
        await using var server = factory.WithWebHostBuilder(host =>
        {
            host.UseSetting("Mail:BrevoApiKey", key);
            host.UseSetting("Mail:From", "sender@example.test");
            host.UseSetting("RENDER_EXTERNAL_URL", "https://fourside.example.test/");
            host.ConfigureServices(services =>
            {
                services.AddDataProtection().SetApplicationName("Fourside.Production").PersistKeysToDbContext<AppDbContext>();
                services.AddSingleton<IResetMail>(sp => sp.GetRequiredService<RecoveryQueue>());
                services.AddHttpClient("RecoveryMail").ConfigurePrimaryHttpMessageHandler(() => capture);
            });
        });
        using var session = server.CreateClient();
        const string email = "admin@example.test";
        var missing = await session.PostAsJsonAsync("/api/auth/forgot", new { email = "nobody@example.test" });
        missing.EnsureSuccessStatusCode();
        Assert.False(capture.Sent.Task.IsCompleted);
        var known = await session.PostAsJsonAsync("/api/auth/forgot", new { email });
        Assert.Equal(missing.StatusCode, known.StatusCode);
        Assert.Equal(await missing.Content.ReadAsStringAsync(), await known.Content.ReadAsStringAsync());
        var sent = await capture.Sent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("https://api.brevo.com/v3/smtp/email", sent.Uri!.AbsoluteUri);
        Assert.Equal(key, sent.Key);
        Assert.Equal("sender@example.test", sent.Body.GetProperty("sender").GetProperty("email").GetString());
        Assert.Equal(email, sent.Body.GetProperty("to")[0].GetProperty("email").GetString());
        var link = new Uri(sent.Body.GetProperty("textContent").GetString()!.Split('\n').Single(s => s.StartsWith("https://")));
        Assert.Equal("https://fourside.example.test/recover", link.GetLeftPart(UriPartial.Path));
        Assert.Empty(link.Query);
        var fields = QueryHelpers.ParseQuery(link.Fragment[1..]);
        Assert.Equal(email, fields["email"].ToString());
        var input = new { email, token = fields["token"].ToString(), password = password + "7" };
        // A second host must be able to consume a token issued before a Render restart.
        await using var restarted = factory.WithWebHostBuilder(host => host.ConfigureServices(services =>
            services.AddDataProtection().SetApplicationName("Fourside.Production").PersistKeysToDbContext<AppDbContext>()));
        using var next = restarted.CreateClient();
        (await next.PostAsJsonAsync("/api/auth/reset", input)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await session.PostAsJsonAsync("/api/auth/reset", input)).StatusCode);
        (await session.PostAsJsonAsync("/api/auth/login", new { email, input.password })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/me")).StatusCode);
    }

    [Theory]
    [InlineData("", "sender@example.test", "https://example.test")]
    [InlineData("test", "", "https://example.test")]
    [InlineData("test", "sender@example.test", "http://public.example.test")]
    [InlineData("test", "sender@example.test", "https://example.test/unsafe")]
    public void RejectIncompleteMailSettings(string key, string from, string origin)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Mail:BrevoApiKey"] = key, ["Mail:From"] = from, ["Mail:WebUrl"] = origin
        }).Build();
        Assert.False(new ResetMail(config, factory.Services.GetRequiredService<IHttpClientFactory>()).Ready);
    }
}

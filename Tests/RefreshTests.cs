using System.Net;
using System.Net.Http.Json;
using Api.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Tests;

public partial class RegistrationTests
{
    private HttpClient Browser() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"), HandleCookies = false
    });

    private static string Cookie(HttpResponseMessage response) =>
        Assert.Single(response.Headers.GetValues("Set-Cookie")).Split(';')[0];

    private static Task<HttpResponseMessage> Refresh(HttpClient browser, string cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("Cookie", cookie);
        request.Headers.Add("X-Fourside-Refresh", "1");
        return browser.SendAsync(request);
    }

    private Task<HttpResponseMessage> SignIn(HttpClient browser) =>
        browser.PostAsJsonAsync("/api/auth/login", new { email = "admin@example.test", password });

    [Fact]
    public async Task RefreshRotatesPrivateCookieAndRejectsReplayForThatLogin()
    {
        using var browser = Browser();
        var login = await SignIn(browser);
        var header = Assert.Single(login.Headers.GetValues("Set-Cookie")).ToLowerInvariant();
        foreach (var flag in new[] { "httponly", "secure", "samesite=strict", "path=/api/auth", "expires=" })
            Assert.Contains(flag, header);
        var cookie = Cookie(login);
        var secret = cookie.Split('=')[1];
        Assert.DoesNotContain(secret, await login.Content.ReadAsStringAsync());
        var initial = (await login.Content.ReadFromJsonAsync<Api.TokenResponse>())!;
        var missingHeader = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        missingHeader.Headers.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.SendAsync(missingHeader)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(browser, "fourside.refresh=unknown")).StatusCode);

        var next = await Refresh(browser, cookie);
        next.EnsureSuccessStatusCode();
        Assert.True(next.Headers.CacheControl?.NoStore);
        var renewed = (await next.Content.ReadFromJsonAsync<Api.TokenResponse>())!;
        Assert.Equal(initial.SessionId, renewed.SessionId);
        Assert.NotEqual(initial.Token, renewed.Token);
        Assert.NotEqual(cookie, Cookie(next));
        browser.DefaultRequestHeaders.Authorization = new("Bearer", renewed.Token);
        (await browser.GetAsync("/api/me")).EnsureSuccessStatusCode();
        var other = Cookie(await SignIn(browser));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(browser, cookie)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(browser, Cookie(next))).StatusCode);
        (await Refresh(browser, other)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task LogoutRevokesAllRefreshCookiesAndClearsTheBrowser()
    {
        using var browser = Browser();
        var first = Cookie(await SignIn(browser));
        var second = Cookie(await SignIn(browser));
        var logout = await admin.PostAsync("/api/auth/logout-all", null);
        logout.EnsureSuccessStatusCode();
        Assert.Equal("fourside.refresh=", Cookie(logout));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(browser, first)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(browser, second)).StatusCode);
    }

    [Fact]
    public async Task RotationKeepsOriginalDeadlineAndRejectsExpiredAndRevokedSessions()
    {
        using var browser = Browser();
        var first = Cookie(await SignIn(browser));
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var deadline = DateTime.UtcNow.AddMinutes(2);
        await db.RefreshGrants.ExecuteUpdateAsync(s => s.SetProperty(g => g.ExpiresAt, deadline));
        var reply = await Refresh(browser, first);
        var access = (await reply.Content.ReadFromJsonAsync<Api.TokenResponse>())!;
        Assert.Equal(deadline, access.ExpiresAt);
        Assert.All(await db.RefreshGrants.ToListAsync(), g => Assert.Equal(deadline, g.ExpiresAt));
        await db.RefreshGrants.ExecuteUpdateAsync(s => s.SetProperty(g => g.ExpiresAt, deadline.AddHours(-1)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(browser, Cookie(reply))).StatusCode);
        var cookie = Cookie(await SignIn(browser));
        await db.Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.SecurityStamp, "changed"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(browser, cookie)).StatusCode);
    }
}

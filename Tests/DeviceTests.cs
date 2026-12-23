using System.Net;
using System.Net.Http.Json;
using Api;
using Api.Data;
using Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Tests;

public partial class RegistrationTests
{
    private const string SessionsPath = "/api/auth/sessions";

    private async Task<(TokenResponse Access, string Cookie)> DeviceLogin(HttpClient device, string agent)
    {
        device.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", agent);
        var response = await SignIn(device);
        response.EnsureSuccessStatusCode();
        var token = (await response.Content.ReadFromJsonAsync<TokenResponse>())!;
        device.DefaultRequestHeaders.Authorization = new("Bearer", token.Token);
        return (token, Cookie(response));
    }

    [Fact]
    public async Task PcLogoutLeavesPhoneAccessAndRefreshActive()
    {
        using var pc = Browser();
        using var phone = Browser();
        var desktop = await DeviceLogin(pc, "Windows NT Chrome/130 Edg/130");
        var mobile = await DeviceLogin(phone, "iPhone Mobile/1 Safari/1");
        var response = await pc.GetAsync(SessionsPath);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var sessions = (await response.Content.ReadFromJsonAsync<DeviceInfo[]>())!;
        Assert.Equal(3, sessions.Length); // includes the fixture admin
        Assert.True(sessions[0].Current);
        Assert.Equal(desktop.Access.SessionId, sessions[0].SessionId);
        Assert.Equal("Edge on Windows", sessions[0].Device);
        Assert.Contains(sessions, s => s.Device == "Safari on iPhone" && !s.Current && s.LastActiveAt != null);
        var logout = await pc.PostAsync("/api/auth/logout", null);
        logout.EnsureSuccessStatusCode();
        Assert.Equal("fourside.refresh=", Cookie(logout));
        Assert.Equal(HttpStatusCode.Unauthorized, (await pc.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(pc, desktop.Cookie)).StatusCode);
        (await phone.GetAsync("/api/me")).EnsureSuccessStatusCode();
        (await Refresh(phone, mobile.Cookie)).EnsureSuccessStatusCode();
        Assert.DoesNotContain((await phone.GetFromJsonAsync<DeviceInfo[]>(SessionsPath))!,
            s => s.SessionId == desktop.Access.SessionId);
    }

    [Fact]
    public async Task RemoteRevocationEndsRotatedLoginOnlyAndDoesNotExposeCookies()
    {
        using var phone = Browser();
        var login = await DeviceLogin(phone, "Android Chrome/1 injected-value");
        var refreshed = await Refresh(phone, login.Cookie);
        refreshed.EnsureSuccessStatusCode();
        var renewed = (await refreshed.Content.ReadFromJsonAsync<TokenResponse>())!;
        Assert.Equal(login.Access.SessionId, renewed.SessionId);
        var body = await admin.GetStringAsync(SessionsPath);
        Assert.DoesNotContain("injected-value", body);
        Assert.DoesNotContain("stamp", body.ToLowerInvariant());
        Assert.DoesNotContain("token", body.ToLowerInvariant());
        Assert.DoesNotContain(Cookie(refreshed).Split('=')[1], body);
        var devices = (await admin.GetFromJsonAsync<DeviceInfo[]>(SessionsPath))!;
        Assert.Equal(2, devices.Length);
        var path = SessionsPath + "/" + renewed.SessionId;
        Assert.Equal(HttpStatusCode.BadRequest, (await phone.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.DeleteAsync(path)).StatusCode);
        await AddMember("player", "outside");
        await Login(client, "outside");
        Assert.Single((await client.GetFromJsonAsync<DeviceInfo[]>(SessionsPath))!);
        (await client.DeleteAsync(path)).EnsureSuccessStatusCode();
        (await phone.GetAsync("/api/me")).EnsureSuccessStatusCode();
        var revoke = await admin.DeleteAsync(path);
        revoke.EnsureSuccessStatusCode();
        Assert.False(revoke.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/api/me")).StatusCode);
        phone.DefaultRequestHeaders.Authorization = new("Bearer", renewed.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(phone, Cookie(refreshed))).StatusCode);
        Assert.Single((await admin.GetFromJsonAsync<DeviceInfo[]>(SessionsPath))!);
    }

    [Fact]
    public async Task LegacyRefreshCookiesAcquireLabelsAndActivityWithoutExtendingDeadline()
    {
        using var pc = Browser();
        var login = await DeviceLogin(pc, "Windows NT Firefox/1");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var grants = db.RefreshGrants.Where(g => g.SessionId == login.Access.SessionId);
        await grants.ExecuteUpdateAsync(s => s.SetProperty(g => g.Device, (string?)null)
            .SetProperty(g => g.LastActiveAt, (DateTime?)null));
        var before = await grants.Select(g => g.ExpiresAt).SingleAsync();
        (await Refresh(pc, login.Cookie)).EnsureSuccessStatusCode();
        var prior = DateTime.UtcNow.AddMinutes(-10);
        await grants.ExecuteUpdateAsync(s => s.SetProperty(g => g.LastActiveAt, prior));
        var current = (await pc.GetFromJsonAsync<DeviceInfo[]>(SessionsPath))![0];
        Assert.Equal("Firefox on Windows", current.Device);
        Assert.True(current.LastActiveAt > prior);
        Assert.Equal(before.AddDays(-7), current.SignedInAt);
        var repeated = (await pc.GetFromJsonAsync<DeviceInfo[]>(SessionsPath))![0];
        Assert.Equal(current.LastActiveAt, repeated.LastActiveAt);
    }
}

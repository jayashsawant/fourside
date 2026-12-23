using System.Net;
using System.Net.Http.Json;
using Api.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Tests;

public partial class RegistrationTests
{
    [Theory]
    [InlineData("admin")]
    [InlineData("owner")]
    [InlineData("player")]
    [InlineData("ref")]
    public async Task LogoutInvalidatesAllSessionsForOnlyThatAccount(string name)
    {
        if (name == "ref") await CreateCounter();
        else
        {
            if (name != "admin") await AddMember(name, name);
            await Login(client, name);
        }
        using var other = factory.CreateClient();
        await Login(other, name);
        (await other.GetAsync("/api/me")).EnsureSuccessStatusCode();
        (await client.PostAsync("/api/auth/logout-all", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.GetAsync("/api/me")).StatusCode);
        if (name != "admin") (await admin.GetAsync("/api/me")).EnsureSuccessStatusCode();
        await Login(client, name);
        (await client.GetAsync("/api/me")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task VenueNetworkAllowsDistinctMembersAndLimitsRepeatedAccounts()
    {
        for (int i = 0; i < 6; i++) await AddMember("player", "Member" + i);
        for (int i = 0; i < 6; i++) await Login(client, "Member" + i);
        for (int i = 0; i < 4; i++) await Login(client, "Member0");
        var blocked = await client.PostAsJsonAsync("/api/auth/login", new { email = "MEMBER0@example.test", password });
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.Equal(TimeSpan.FromMinutes(1), blocked.Headers.RetryAfter?.Delta);
        await Login(client, "Member1");
    }

    [Fact]
    public async Task AnonymousLogoutDoesNotRevokeAnotherAccount()
    {
        var reply = await client.PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.Unauthorized, reply.StatusCode);
        (await admin.GetAsync("/api/me")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task RegistrationLimitIsSharedAcrossRolesButSeparateFromLogin()
    {
        (await Register("owner", "Team", "initial")).EnsureSuccessStatusCode();
        for (int i = 0; i < 4; i++)
        {
            var duplicate = await Register(i % 2 == 0 ? "player" : "owner", "Team", "unique-" + i);
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        }
        var blocked = await Register("player", "TEAM", "sixth");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.Equal(TimeSpan.FromMinutes(1), blocked.Headers.RetryAfter?.Delta);
        await Login(client, "Team");
        (await Register("player", "Other", "another")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task AdminRotationChangesExistingIdentityAndRejectsNonAdmins()
    {
        await AddMember("player", "Pat");
        using var scope = factory.Services.CreateScope();
        var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var seeder = scope.ServiceProvider.GetRequiredService<IdentitySeeder>();
        var replacement = "New!9" + Guid.NewGuid().ToString("N");
        config["Admin:Password"] = replacement;
        config["Admin:Email"] = "Pat@example.test";
        await Assert.ThrowsAsync<InvalidOperationException>(seeder.RotateAdminAsync);
        config["Admin:Email"] = "admin@example.test";
        await seeder.RotateAdminAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync("/api/me")).StatusCode);
        var email = config["Admin:Email"];
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/auth/login",
            new { email, password })).StatusCode);
        (await client.PostAsJsonAsync("/api/auth/login", new { email, password = replacement }))
            .EnsureSuccessStatusCode();
    }
}

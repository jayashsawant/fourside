using Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace Tests;

// These routes exist only inside the test server.
[ApiController]
public class ProbeController : ControllerBase
{
    [HttpGet("/probe/admin"), Authorize(Policy = "AdminOnly")]
    public IActionResult Admin() => Ok();

    [HttpGet("/probe/error")]
    public IActionResult ErrorProbe() => throw new Exception("private detail");
}

public class FoundationTests : IDisposable
{
    private readonly SqliteConnection database = new("Data Source=:memory:");
    private readonly string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
    private readonly WebApplicationFactory<Program> factory;
    private readonly HttpClient client;

    public FoundationTests()
    {
        database.Open();
        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.UseSetting("Jwt:Key", key);
            host.UseSetting("Cors:Origins:0", "https://example.test");
            // Exercise both network limit buckets at a small deterministic threshold.
            host.UseSetting("Limits:LoginsPerMinute", "5");
            host.UseSetting("Limits:RegistrationsPerMinute", "5");
            host.ConfigureServices(s =>
            {
                s.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                s.AddDbContext<AppDbContext>(o => o.UseSqlite(database));
                s.AddControllers().AddApplicationPart(typeof(ProbeController).Assembly);
            });
        });
        client = factory.CreateClient();
    }

    [Theory]
    [InlineData("http://localhost:5174", true)]
    [InlineData("http://localhost:5173", false)]
    [InlineData("https://example.test", true)]
    [InlineData("https://unknown.test", false)]
    public async Task HealthAndCors(string origin, bool allowed)
    {
        client.DefaultRequestHeaders.Add("Origin", origin);
        var response = await client.GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(allowed, response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.Equal(allowed, response.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    [Fact]
    public async Task ErrorsHideDetails()
    {
        var response = await client.GetAsync("/probe/error");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("private detail", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("login")]
    [InlineData("register-owner")]
    [InlineData("register-player")]
    public async Task SixthAttemptIsLimited(string action)
    {
        for (int i = 1; i <= 6; i++)
        {
            var response = await client.PostAsync("/api/auth/" + action, null);
            Assert.Equal(i == 6, response.StatusCode == HttpStatusCode.TooManyRequests);
        }
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/healthz")).StatusCode);
    }

    [Theory]
    [InlineData(null, 5, 401)]
    [InlineData("Admin", -5, 401)]
    [InlineData("Player", 5, 403)]
    [InlineData("Admin", 5, 200)]
    public async Task AdminPolicy(string? role, int minutes, int status)
    {
        if (role != null)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            var user = new AppUser { Id = Guid.NewGuid(), SecurityStamp = Guid.NewGuid().ToString() };
            var membership = new IdentityRole<Guid>(role) { Id = Guid.NewGuid() };
            db.Users.Add(user);
            db.Roles.Add(membership);
            db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = user.Id, RoleId = membership.Id });
            await db.SaveChangesAsync();
            var version = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user.SecurityStamp)));
            var sid = Guid.NewGuid();
            db.RefreshGrants.Add(new RefreshGrant
            {
                Id = Guid.NewGuid().ToString(), SessionId = sid, UserId = user.Id, Role = role,
                StampVersion = version, ExpiresAt = DateTime.UtcNow.AddDays(7)
            });
            await db.SaveChangesAsync();
            var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
            var token = new JwtSecurityToken("auction-api", "auction-web", [new Claim("role", role),
                new Claim("sub", user.Id.ToString()), new Claim("sessionVersion", version), new Claim("sid", sid.ToString())],
                expires: DateTime.UtcNow.AddMinutes(minutes),
                signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
                new JwtSecurityTokenHandler().WriteToken(token));
        }
        Assert.Equal(status, (int)(await client.GetAsync("/probe/admin")).StatusCode);
    }

    public void Dispose()
    {
        client.Dispose();
        factory.Dispose();
        database.Dispose();
    }
}

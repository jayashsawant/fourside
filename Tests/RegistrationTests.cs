using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Api.Data;
using Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkiaSharp;

namespace Tests;

public partial class RegistrationTests : IAsyncLifetime
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private readonly string password = "Test!" + Guid.NewGuid().ToString("N") + "2";
    private WebApplicationFactory<Program> factory = null!;
    private HttpClient admin = null!;
    private HttpClient client = null!;
    private byte[] png = [];

    public async Task InitializeAsync()
    {
        await connection.OpenAsync();
        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.UseSetting("Jwt:Key", Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)));
            host.UseSetting("Admin:Email", "admin@example.test");
            host.UseSetting("Admin:Password", password);
            host.ConfigureServices(services =>
            {
                services.AddSingleton<IResetMail>(outbox);
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(o => o.UseSqlite(connection));
            });
        });
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(db.Database.IsSqlite());
        await db.Database.EnsureCreatedAsync();
        await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync();
        admin = factory.CreateClient();
        client = factory.CreateClient();
        await Login(admin, "admin");
        using var bitmap = new SKBitmap(4, 4);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        png = data.ToArray();
        using var form = new MultipartFormDataContent { { new ByteArrayContent(png), "image", "qr.png" } };
        (await admin.PutAsync("/api/admin/settings/qr", form)).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync("/api/admin/settings", new
        {
            playerRegistrationFee = 100, ownerFranchiseFee = 500, squadSize = 6,
            playingTeamSize = 4, maxTeams = 16, paymentUpiId = "test@upi", registrationOpen = true
        })).EnsureSuccessStatusCode();
    }

    private async Task Login(HttpClient http, string name)
    {
        var response = await http.PostAsJsonAsync("/api/auth/login", new { email = name + "@example.test", password });
        response.EnsureSuccessStatusCode();
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private async Task<HttpResponseMessage> Register(string type, string name, string transaction, byte[]? image = null)
    {
        using var form = new MultipartFormDataContent
        {
            { new StringContent(name), "name" }, { new StringContent("9876543210"), "phone" },
            { new StringContent(name + "@example.test"), "email" }, { new StringContent(password), "password" },
            { new StringContent("Keeper"), "position" }, { new StringContent(transaction), "transactionId" },
            { new ByteArrayContent(image ?? png), "screenshot", "proof.png" }
        };
        return await client.PostAsync("/api/auth/register-" + type, form);
    }

    [Fact]
    public async Task DuplicateTransactionAcrossRolesAndDuplicateEmailAreRejected()
    {
        (await Register("player", "first", "ABC")).EnsureSuccessStatusCode();
        var duplicate = await Register("owner", "second", " abc ");
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Contains("Transaction ID", await duplicate.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await Register("owner", "FIRST", "XYZ")).StatusCode);
        (await Register("owner", "second", "XYZ")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task InvalidOrOversizedProofCannotCreateAnAccount()
    {
        foreach (var bytes in new[] { new byte[20], new byte[512001] })
            Assert.Equal(HttpStatusCode.BadRequest, (await Register("owner", "user", "ABC", bytes)).StatusCode);
        (await Register("owner", "user", "ABC")).EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData("owner", true)]
    [InlineData("owner", false)]
    [InlineData("player", true)]
    [InlineData("player", false)]
    public async Task ReviewControlsAccessAndCannotBeRepeated(string type, bool approve)
    {
        var response = await Register(type, "user", "A001");
        response.EnsureSuccessStatusCode();
        var receipt = await response.Content.ReadFromJsonAsync<JsonElement>();
        var url = "/api/admin/registrations/" + receipt.GetProperty("id").GetString();
        await Login(client, "user");
        var pending = await client.GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal("Pending", pending.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, pending.GetProperty("profile").ValueKind);
        Assert.Equal(JsonValueKind.Null, pending.GetProperty("franchise").ValueKind);
        const string team = "/api/owner/franchise";
        var edit = new { name = "City", ownerName = "Owner", ownerContactNumber = "9876543210" };
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(team)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(team, edit)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url + "/screenshot")).StatusCode);
        Assert.Equal(png, await admin.GetByteArrayAsync(url + "/screenshot"));
        var queue = await admin.GetFromJsonAsync<JsonElement[]>("/api/admin/registrations?status=Pending&type=" + type);
        Assert.Equal(type == "owner" ? 500 : 100, Assert.Single(queue!).GetProperty("amountDeclared").GetDecimal());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(url + "/reject", new { reason = " " })).StatusCode);
        var decision = approve ? await admin.PostAsync(url + "/approve", null)
            : await admin.PostAsJsonAsync(url + "/reject", new { reason = "Payment missing" });
        decision.EnsureSuccessStatusCode();
        var repeat = approve ? await admin.PostAsJsonAsync(url + "/reject", new { reason = "Late" })
            : await admin.PostAsync(url + "/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, repeat.StatusCode);
        var me = await client.GetFromJsonAsync<JsonElement>("/api/me");
        Assert.Equal(approve ? "Approved" : "Rejected", me.GetProperty("status").GetString());
        Assert.Equal(approve, me.GetProperty("profile").ValueKind == JsonValueKind.Object);
        if (!approve) Assert.Equal("Payment missing", me.GetProperty("rejectionReason").GetString());
        if (type == "owner" && approve)
        {
            (await client.PutAsJsonAsync(team, edit)).EnsureSuccessStatusCode();
            var details = await admin.GetFromJsonAsync<JsonElement>(url);
            var franchise = await admin.GetFromJsonAsync<JsonElement>("/api/admin/franchises/" + details.GetProperty("franchiseId"));
            Assert.Equal("City", franchise.GetProperty("name").GetString());
        }
        else Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(team)).StatusCode);
    }

    [Fact]
    public async Task PublicPagesAndSettingsReflectAdminChanges()
    {
        var page = new { title = "Rules", body = "Four players per side." };
        const string path = "/api/admin/pages/rules";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsJsonAsync(path, page)).StatusCode);
        (await admin.PutAsJsonAsync(path, page)).EnsureSuccessStatusCode();
        var published = await client.GetFromJsonAsync<JsonElement>("/api/public/pages/rules");
        Assert.Equal(page.body, published.GetProperty("body").GetString());
        var settings = await client.GetFromJsonAsync<JsonElement>("/api/public/settings");
        Assert.Equal(png, await client.GetByteArrayAsync(settings.GetProperty("paymentQrImageUrl").GetString()));
        (await admin.PutAsJsonAsync("/api/admin/settings", new
        {
            playerRegistrationFee = 100, ownerFranchiseFee = 500, squadSize = 6,
            playingTeamSize = 4, maxTeams = 8, registrationOpen = false
        })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Register("player", "user", "TEST")).StatusCode);
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Jpeg, "image/jpeg")]
    [InlineData(SKEncodedImageFormat.Webp, "image/webp")]
    public async Task DetectsImageContentDespiteFilename(SKEncodedImageFormat format, string mime)
    {
        using var bitmap = new SKBitmap(8, 8);
        using var data = bitmap.Encode(format, 90);
        var response = await Register("owner", "user", "TEST", data.ToArray());
        response.EnsureSuccessStatusCode();
        var receipt = await response.Content.ReadFromJsonAsync<JsonElement>();
        var proof = await admin.GetAsync("/api/admin/registrations/" + receipt.GetProperty("id") + "/screenshot");
        Assert.Equal(mime, proof.Content.Headers.ContentType?.MediaType);
    }

    private async Task<Guid> AddMember(string type, string name, bool approved = true)
    {
        var registration = await Register(type, name, "TX-" + name);
        registration.EnsureSuccessStatusCode();
        var receipt = await registration.Content.ReadFromJsonAsync<JsonElement>();
        var path = "/api/admin/registrations/" + receipt.GetProperty("id").GetString();
        if (approved) (await admin.PostAsync(path + "/approve", null)).EnsureSuccessStatusCode();
        var details = await admin.GetFromJsonAsync<JsonElement>(path);
        return details.GetProperty("registration").GetProperty("userId").GetGuid();
    }

    [Fact]
    public async Task DirectoryAndWorkbookRespectFiltersAndApprovedTotals()
    {
        var player = await AddMember("player", "Lena");
        await AddMember("player", "Lee", false);
        await AddMember("owner", "Pat");
        await Login(client, "Lee");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/me/entry")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/members/export")).StatusCode);
        var totals = await admin.GetFromJsonAsync<Api.Overview>("/api/admin/overview");
        Assert.Equal(new Api.Totals(2, 1, 1, 0, 100), totals!.Players);
        Assert.Equal(500, totals.Owners.Fees);

        var players = await admin.GetFromJsonAsync<JsonElement>("/api/admin/members?type=Player");
        var numbers = players.GetProperty("members").EnumerateArray()
            .Select(r => r.GetProperty("auctionNumber").GetInt32()).Distinct().ToList();
        Assert.Equal(2, numbers.Count);
        (await admin.PutAsJsonAsync("/api/admin/members/" + player,
            new { name = "Lena Smith", phone = "9876543210", position = "Keeper" })).EnsureSuccessStatusCode();
        const string filters = "?type=Player&status=Approved&search=SMITH";
        var empty = await admin.GetFromJsonAsync<JsonElement>("/api/admin/members" + filters + "&page=2");
        Assert.Equal(1, empty.GetProperty("total").GetInt32());
        Assert.Empty(empty.GetProperty("members").EnumerateArray());
        var bytes = await admin.GetByteArrayAsync("/api/admin/members/export" + filters);
        using var workbook = new ClosedXML.Excel.XLWorkbook(new MemoryStream(bytes));
        var sheet = workbook.Worksheet(1);
        Assert.Equal(2, sheet.LastRowUsed()!.RowNumber());
        Assert.Equal("Lena Smith", sheet.Cell("A2").GetString());
    }

    [Fact]
    public async Task SquadsEnforceApprovalCapacityAndImageOwnership()
    {
        var owner = await AddMember("owner", "Omar");
        var player = await AddMember("player", "Alex");
        var other = await AddMember("player", "Roy");
        var pending = await AddMember("player", "Pat", false);
        (await admin.PutAsJsonAsync("/api/admin/settings", new
        {
            squadSize = 2, playingTeamSize = 1, maxTeams = 8, registrationOpen = false
        })).EnsureSuccessStatusCode();
        var squads = await admin.GetFromJsonAsync<Api.TeamList>("/api/admin/squads");
        var id = Assert.Single(squads!.Squads).Id;
        Task<HttpResponseMessage> Assign(Guid user, Guid? team) =>
            admin.PutAsJsonAsync($"/api/admin/members/{user}/squad", new { franchiseId = team });
        Assert.Equal(HttpStatusCode.Conflict, (await Assign(pending, id)).StatusCode);
        (await Assign(player, id)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Assign(other, id)).StatusCode);
        await Login(client, "Alex");
        var mine = await client.GetFromJsonAsync<Api.MyEntry>("/api/me/entry");
        Assert.Equal(player, Assert.Single(mine!.Team!.Players, p => !p.IsOwner).UserId);
        Assert.Equal(owner, Assert.Single(mine.Team.Players, p => p.IsOwner).UserId);
        Assert.Equal(mine.Team.Capacity, mine.Team.Players.Count);
        foreach (var user in new[] { owner, player })
        {
            var url = $"/api/admin/members/{user}/image";
            using var form = new MultipartFormDataContent { { new ByteArrayContent(png), "image", "logo.png" } };
            (await admin.PutAsync(url, form)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url)).StatusCode);
            Assert.Equal(png, await admin.GetByteArrayAsync(url));
        }
        Assert.Equal(png, await client.GetByteArrayAsync("/api/me/entry/image"));
        (await Assign(player, null)).EnsureSuccessStatusCode();
        (await Assign(other, id)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task AuctionBudgetMustCoverTheFullSquad()
    {
        const string path = "/api/admin/auction-settings";
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PutAsJsonAsync(path, new Api.AuctionRules(499, 100, 10))).StatusCode);
        var rules = new Api.AuctionRules(500, 100, 10);
        (await admin.PutAsJsonAsync(path, rules)).EnsureSuccessStatusCode();
        Assert.Equal(rules, await admin.GetFromJsonAsync<Api.AuctionRules>(path));
    }
    [Fact]
    public async Task AuctionProtectsBidsReservesAndFinalResults()
    {
        await AddMember("owner", "Home");
        await AddMember("owner", "Away");
        await AddMember("player", "Keeper");
        await AddMember("player", "Sub");
        await Login(client, "Home");
        using var rival = factory.CreateClient();
        await Login(rival, "Away");
        const string path = "/api/auction";
        (await admin.PutAsJsonAsync("/api/admin/auction-settings", new Api.AuctionRules(550, 100, 50))).EnsureSuccessStatusCode();
        var pool = await admin.GetFromJsonAsync<Api.Services.Candidate[]>(path + "/players");
        var pick = new Api.Services.StartLot(pool![0].Id, 30);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path + "/start", pick)).StatusCode);
        (await admin.PostAsJsonAsync(path + "/start", pick)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/start", pick)).StatusCode);
        using var viewer = factory.CreateClient();
        async Task<Api.Services.AuctionView> Read() => (await viewer.GetFromJsonAsync<Api.Services.AuctionView>(path,
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }))!;
        var lot = (await Read()).Current!;
        var command = new Api.Services.LotCommand(lot.Id, 0);
        Task<HttpResponseMessage> Bid(HttpClient bidder, int price) =>
            bidder.PostAsJsonAsync(path + "/bid", command with { ExpectedPrice = price });
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bid(viewer, 0)).StatusCode);
        (await admin.PostAsJsonAsync(path + "/pause", command)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Bid(client, 0)).StatusCode);
        (await admin.PostAsJsonAsync(path + "/resume", command)).EnsureSuccessStatusCode();
        (await Bid(client, 0)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Bid(rival, 0)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Bid(client, 100)).StatusCode);
        (await Bid(rival, 100)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await Bid(client, 150)).StatusCode);
        (await admin.PostAsJsonAsync(path + "/close", command with { ExpectedPrice = 150 })).EnsureSuccessStatusCode();
        var result = await Read();
        Assert.Null(result.Current);
        var sale = Assert.Single(result.History);
        Assert.Equal(Api.Data.LotState.Sold, sale.State);
        Assert.Equal(2, sale.Bids.Count);
        var winner = result.Teams.Single(t => t.Id == sale.LeaderId);
        Assert.Equal(400, winner.Balance);
        var squads = await admin.GetFromJsonAsync<Api.TeamList>("/api/admin/squads");
        var squad = squads!.Squads.Single(s => s.Id == winner.Id);
        Assert.Equal(winner.Balance, squad.Balance);
        Assert.Equal(150, squad.Spent);
        Assert.Equal(150, Assert.Single(squad.Players, p => !p.IsOwner).SalePrice);
        Assert.Equal(4, winner.Places);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(path + "/start", pick)).StatusCode);
        (await admin.PostAsJsonAsync(path + "/start", pick with { PlayerId = pool[1].Id })).EnsureSuccessStatusCode();
        var second = (await Read()).Current!;
        (await admin.PostAsJsonAsync(path + "/close", new Api.Services.LotCommand(second.Id, 0))).EnsureSuccessStatusCode();
        Assert.Equal(Api.Data.LotState.Unsold, (await Read()).History.First().State);
    }
    [Fact]
    public async Task PlayingOwnerReservesOnePlaceAndCanStartCaptainOrSitOut()
    {
        var owner = await AddMember("owner", "Nova");
        var rival = await AddMember("owner", "Rival");
        var player = await AddMember("player", "Freya");
        await Login(client, "Nova");
        async Task<Api.Squad> Read() => (await client.GetFromJsonAsync<Api.MyEntry>("/api/me/entry"))!.Team!;
        var team = await Read();
        var only = Assert.Single(team.Players);
        Assert.True(only.IsOwner);
        Assert.Null(only.AuctionNumber);
        Assert.Null(only.SalePrice);
        Assert.Equal(6, team.Capacity);
        (await admin.PutAsJsonAsync($"/api/admin/members/{player}/squad", new { franchiseId = team.Id }))
            .EnsureSuccessStatusCode();
        var path = $"/api/me/entry/squads/{team.Id}/lineup";
        var start = new Api.LineupEdit(team.LineupVersion, [owner, player], owner);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PutAsJsonAsync(path, start with { Starters = [rival], CaptainId = rival })).StatusCode);
        (await client.PutAsJsonAsync(path, start)).EnsureSuccessStatusCode();
        team = await Read();
        Assert.True(team.Players.Single(p => p.IsOwner) is { IsStarter: true, IsCaptain: true });
        var settings = new { squadSize = 6, playingTeamSize = 1, maxTeams = 8, registrationOpen = false };
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync("/api/admin/settings", settings)).StatusCode);
        var bench = new Api.LineupEdit(team.LineupVersion, [player], player);
        (await client.PutAsJsonAsync(path, bench)).EnsureSuccessStatusCode();
        team = await Read();
        Assert.True(team.Players.Single(p => p.IsOwner) is { IsStarter: false, IsCaptain: false });
        (await admin.PutAsJsonAsync("/api/admin/settings", settings)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PutAsJsonAsync(path, start with { Version = team.LineupVersion })).StatusCode);
    }

    [Fact]
    public async Task LineupsRespectOwnershipLimitsTransfersAndConflicts()
    {
        await AddMember("owner", "Green");
        await AddMember("owner", "Blue");
        var first = await AddMember("player", "Max");
        var second = await AddMember("player", "Joe");
        await Login(client, "Green");
        using var other = factory.CreateClient();
        await Login(other, "Blue");
        using var member = factory.CreateClient();
        await Login(member, "Max");

        var teams = (await admin.GetFromJsonAsync<Api.TeamList>("/api/admin/squads"))!.Squads;
        var green = teams.Single(t => t.Name == "Green FC");
        var blue = teams.Single(t => t.Name == "Blue FC");
        async Task Assign(Guid user, Guid team)
        {
            (await admin.PutAsJsonAsync($"/api/admin/members/{user}/squad", new { franchiseId = team }))
                .EnsureSuccessStatusCode();
        }
        await Assign(first, green.Id);
        var path = $"/api/me/entry/squads/{green.Id}/lineup";
        var edit = new Api.LineupEdit(green.LineupVersion, [first], first);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PutAsJsonAsync(path, edit)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PutAsJsonAsync(path, edit)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(path, edit with { Starters = [second] })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(path, edit with { CaptainId = second })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(path, edit with { Starters = [first, first] })).StatusCode);
        (await client.PutAsJsonAsync(path, edit)).EnsureSuccessStatusCode();
        var entry = (await member.GetFromJsonAsync<Api.MyEntry>("/api/me/entry"))!;
        Assert.True(Assert.Single(entry.Team!.Players, p => !p.IsOwner).IsCaptain);
        var adminPath = $"/api/admin/squads/{green.Id}/lineup";
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(adminPath, edit)).StatusCode);
        await Assign(second, green.Id);
        var both = edit with { Version = entry.Team.LineupVersion, Starters = [first, second] };
        (await admin.PutAsJsonAsync(adminPath, both)).EnsureSuccessStatusCode();
        var settings = new { squadSize = 3, playingTeamSize = 1, maxTeams = 8, registrationOpen = false };
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync("/api/admin/settings", settings)).StatusCode);
        await Assign(first, blue.Id);
        var moved = Assert.Single((await member.GetFromJsonAsync<Api.MyEntry>("/api/me/entry"))!.Team!.Players,
            p => !p.IsOwner);
        Assert.False(moved.IsCaptain);
        Assert.False(moved.IsStarter);
        (await admin.PutAsJsonAsync("/api/admin/settings", settings)).EnsureSuccessStatusCode();
        await Assign(first, green.Id);
        var fresh = (await client.GetFromJsonAsync<Api.MyEntry>("/api/me/entry"))!.Team!;
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PutAsJsonAsync(path, both with { Version = fresh.LineupVersion })).StatusCode);
    }
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(8)]
    public void EveryPairMeetsExactlyOnceAndNoTeamPlaysTwicePerRound(int count)
    {
        var teams = Enumerable.Range(1, count).Select(i => new FixtureTeam(Guid.NewGuid(), $"Team {i}")).ToList();
        var games = FixtureService.RoundRobin(teams).ToList();
        Assert.Equal(count * (count - 1) / 2, games.Count);
        foreach (var team in teams)
        {
            var matches = games.Where(g => g.Home == team || g.Away == team).ToList();
            Assert.Equal(count - 1, matches.Select(g => g.Round).Distinct().Count());
            var opponents = matches.Select(g => g.Home == team ? g.Away : g.Home).ToList();
            Assert.DoesNotContain(team, opponents);
            Assert.Equal(count - 1, opponents.Distinct().Count());
        }
    }

    [Fact]
    public async Task FixturePreviewPublicationReschedulingAndCompletion()
    {
        const string path = "/api/admin/fixtures";
        const string list = "/api/public/fixtures";
        var start = new DateTimeOffset(2025, 1, 5, 17, 30, 0, TimeSpan.FromHours(5.5));
        var schedule = new ScheduleRequest(start, "Main Field", 20, 5, 3);
        async Task<FixturePlan> Preview(ScheduleRequest input)
        {
            var response = await admin.PostAsJsonAsync(path + "/preview", input);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<FixturePlan>())!;
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(path + "/preview", schedule)).StatusCode);
        await AddMember("owner", "One");
        await AddMember("owner", "Two");
        var stale = await Preview(schedule);
        await AddMember("owner", "Three");
        await AddMember("owner", "Four");
        await Login(client, "One");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path + "/preview", schedule)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/publish",
            new PublishRequest(schedule, stale.PreviewKey))).StatusCode);
        var plan = await Preview(schedule);
        using var visitor = factory.CreateClient();
        Assert.Empty((await visitor.GetFromJsonAsync<FixtureList>(list))!.Matches);
        var publish = new PublishRequest(schedule, plan.PreviewKey);
        (await admin.PostAsJsonAsync(path + "/publish", publish)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/publish", publish)).StatusCode);
        var games = (await visitor.GetFromJsonAsync<FixtureList>(list))!.Matches;
        Assert.Equal(6, games.Count);
        Assert.Equal(start.UtcDateTime.AddMinutes(25), games[1].Kickoff);
        Assert.Equal(start.UtcDateTime.AddDays(1), games[3].Kickoff);
        var match = games[0];
        var filtered = await visitor.GetFromJsonAsync<FixtureList>(list + "?teamId=" + match.Home.Id);
        Assert.Equal(3, filtered!.Matches.Count);
        var url = path + "/" + match.Id;
        var edit = new RescheduleRequest(match.Version, games[1].Kickoff.AddMinutes(1), " main   FIELD ", 20);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(url, edit)).StatusCode);
        var teamConflict = edit with { Kickoff = games[2].Kickoff.AddMinutes(-10), Venue = "East" };
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(url, teamConflict)).StatusCode);
        (await admin.PutAsJsonAsync(url, edit with { Venue = "East" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(url, edit)).StatusCode);
        var fresh = (await visitor.GetFromJsonAsync<FixtureList>(list))!.Matches.Single(m => m.Id == match.Id);
        (await admin.PutAsJsonAsync(url + "/completion", new CompletionRequest(fresh.Version, true))).EnsureSuccessStatusCode();
        var final = (await visitor.GetFromJsonAsync<FixtureList>(list))!.Matches.Single(m => m.Id == match.Id);
        Assert.True(final.Completed);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(url, edit with { Version = final.Version })).StatusCode);
        await AddMember("owner", "Late");
        var extra = await Preview(schedule with { FirstKickoff = start.AddDays(3) });
        Assert.Equal(4, extra.Matches.Count);
    }
    public async Task DisposeAsync()
    {
        admin?.Dispose();
        client?.Dispose();
        await factory.DisposeAsync();
        await connection.DisposeAsync();
    }
}

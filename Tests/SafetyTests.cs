using System.Net;
using System.Net.Http.Json;
using Api.Data;
using Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Tests;

public partial class RegistrationTests
{
    private static readonly System.Text.Json.JsonSerializerOptions Wire = new(System.Text.Json.JsonSerializerDefaults.Web)
        { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    [Fact]
    public async Task ChangingCounterAssignmentImmediatelyLimitsScoringToOneCup()
    {
        (await admin.PostAsJsonAsync(Counters,new NewCounter("desk@example.test",password))).EnsureSuccessStatusCode();
        var account = Assert.Single((await admin.GetFromJsonAsync<CounterRow[]>(Counters))!);
        Assert.True(account.AssignedHere);
        await Login(client,"desk");
        var create = await admin.PostAsJsonAsync("/api/admin/cups",new NewCup("Winter",true));
        var prefix = "/cup/" + await create.Content.ReadFromJsonAsync<Guid>();
        var path = "/api/scoring/"+Guid.NewGuid()+"/players";
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(prefix+path)).StatusCode);
        (await admin.PutAsync(prefix+Counters+"/"+account.Id+"/assign",null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(path)).StatusCode);
        Assert.True(Assert.Single((await admin.GetFromJsonAsync<CounterRow[]>(prefix+Counters))!).AssignedHere);
        Assert.False(Assert.Single((await admin.GetFromJsonAsync<CounterRow[]>(Counters))!).AssignedHere);
    }

    [Fact]
    public async Task EmailConfirmationRequiresValidIdentityLink()
    {
        var id = await AddMember("player","Verify",false);
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<AppUser>>();
        var user = (await users.FindByIdAsync(id.ToString()))!;
        Assert.False(user.EmailConfirmed);
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        const string path = "/api/auth/verify";
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync(path,new {id,token="invalid"})).StatusCode);
        (await client.PostAsJsonAsync(path,new {id,token})).EnsureSuccessStatusCode();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(await db.Users.AnyAsync(u=>u.Id==id && u.EmailConfirmed));
    }

    [Fact]
    public async Task TwoStepLoginRequiresAValidSecondFactorAndConsumesRecoveryCode()
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<AppUser>>();
        var user = (await users.FindByEmailAsync("admin@example.test"))!;
        Assert.True((await users.SetTwoFactorEnabledAsync(user,true)).Succeeded);
        var code = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user,1))!.Single();
        using var browser = Browser();
        Assert.Equal(HttpStatusCode.Unauthorized,(await SignIn(browser)).StatusCode);
        var input = new {email = user.Email,password,code};
        (await browser.PostAsJsonAsync("/api/auth/login",input)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized,(await browser.PostAsJsonAsync("/api/auth/login",input)).StatusCode);
    }

    [Fact]
    public async Task SameRefreshAttemptCanRecoverOneLostResponse()
    {
        using var browser = Browser();
        var cookie = Cookie(await SignIn(browser));
        browser.DefaultRequestHeaders.Add("X-Refresh-Attempt",Guid.NewGuid().ToString());
        var successor = Cookie(await Refresh(browser,cookie));
        Assert.Equal(successor,Cookie(await Refresh(browser,cookie)));
        browser.DefaultRequestHeaders.Remove("X-Refresh-Attempt");
        Assert.Equal(HttpStatusCode.Unauthorized,(await Refresh(browser,cookie)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await Refresh(browser,successor)).StatusCode);
    }

    [Fact]
    public async Task AutomaticBidTieAndPausedUndoPreserveWinningLimit()
    {
        await AddMember("owner","East");
        await AddMember("owner","West");
        await AddMember("player","Keeper");
        await Login(client,"East");
        using var other = factory.CreateClient();
        await Login(other,"West");
        const string path = "/api/auction";
        (await admin.PutAsJsonAsync("/api/admin/auction-settings",new Api.AuctionRules(1500,100,50))).EnsureSuccessStatusCode();
        var pool = await admin.GetFromJsonAsync<Candidate[]>(path + "/players");
        (await admin.PostAsJsonAsync(path+"/start",new StartLot(pool![0].Id,120))).EnsureSuccessStatusCode();
        async Task<LotView> Current() => (await client.GetFromJsonAsync<AuctionView>(path+"/live", Wire))!.Current!;
        var id = (await Current()).Id;
        Task<HttpResponseMessage> Act(HttpClient c,string op,int price,int? limit=null) =>
            c.PostAsJsonAsync(path+"/"+op,new LotCommand(id,price,limit));
        Assert.Equal(HttpStatusCode.BadRequest,(await Act(client,"bid",0,1500)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await Act(client,"bid",0,175)).StatusCode);
        (await Act(client,"bid",0,400)).EnsureSuccessStatusCode();
        Assert.Equal(100,(await Current()).Price);
        Assert.DoesNotContain("ceiling",await client.GetStringAsync(path),StringComparison.OrdinalIgnoreCase);
        (await Act(other,"bid",100,400)).EnsureSuccessStatusCode();
        Assert.Equal("East FC",(await Current()).Leader);
        Assert.Equal(400,(await Current()).Price);
        Assert.Equal(HttpStatusCode.Conflict,(await Act(admin,"undo",400)).StatusCode);
        (await Act(admin,"pause",400)).EnsureSuccessStatusCode();
        (await Act(admin,"undo",400)).EnsureSuccessStatusCode();
        (await Act(admin,"resume",100)).EnsureSuccessStatusCode();
        (await Act(other,"bid",100)).EnsureSuccessStatusCode();
        Assert.Equal(200,(await Current()).Price);
        (await Act(other,"bid",200,450)).EnsureSuccessStatusCode();
        Assert.Equal("West FC",(await Current()).Leader);
        Assert.Equal(450,(await Current()).Price);
    }

    [Fact]
    public async Task AuthenticatorSetupRequiresPasswordAndDoesNotSignOutBeforeConfirmation()
    {
        const string path = "/api/auth/authenticator";
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.PostAsJsonAsync(path,new { password })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await admin.PostAsJsonAsync(path,new {password = "wrong"})).StatusCode);
        (await admin.PostAsJsonAsync(path,new { password })).EnsureSuccessStatusCode();
        (await admin.GetAsync("/api/auth/safety")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest,(await admin.PostAsJsonAsync(path,new {password,code = "abc"})).StatusCode);
    }

    [Fact]
    public async Task RetentionExcludesPendingAndRequiresConfirmation()
    {
        var id = await AddMember("player","Keep");
        await AddMember("player","Pending",false);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var old = DateTime.UtcNow.AddDays(-100);
        await db.Registrations.ExecuteUpdateAsync(u=>u.SetProperty(r=>r.ReviewedAt,old));
        const string path = "/api/admin/privacy/proofs";
        Assert.Equal(1,await admin.GetFromJsonAsync<int>(path+"?days=90"));
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync(path,new {days=90,count=2,confirmation="REMOVE"})).StatusCode);
        Assert.Equal(1,await admin.GetFromJsonAsync<int>(path+"?days=90"));
        (await admin.PostAsJsonAsync(path,new {days=90,count=1,confirmation="REMOVE"})).EnsureSuccessStatusCode();
        Assert.Empty((await db.Registrations.SingleAsync(r=>r.UserId==id)).ScreenshotBytes);
        Assert.NotEmpty((await db.Registrations.SingleAsync(r=>r.UserId!=id)).ScreenshotBytes);
    }

    [Fact]
    public async Task OnlyRejectedSignupsCanBeDeletedByAdmin()
    {
        var r = await Register("owner","Old","OLD");
        var id = (await r.Content.ReadFromJsonAsync<Api.RegistrationReceipt>(Wire))!.Id;
        var path = "/api/admin/privacy/rejected/"+id;
        var input = new {email="Old@example.test",confirmation="DELETE"};
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync(path,input)).StatusCode);
        (await admin.PostAsJsonAsync("/api/admin/registrations/"+id+"/reject",new {reason="test"})).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized,(await client.PostAsJsonAsync(path,input)).StatusCode);
        (await admin.PostAsJsonAsync(path,input)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound,(await admin.GetAsync("/api/admin/registrations/"+id)).StatusCode);
    }

    [Fact]
    public async Task NewProofIsSanitizedAndAccessAudited()
    {
        var response = await Register("player","Sample","SAMPLE",[..png, 1, 2, 3, 4]);
        var receipt = await response.Content.ReadFromJsonAsync<Api.RegistrationReceipt>(Wire);
        var path = "/api/admin/registrations/" + receipt!.Id + "/screenshot";
        Assert.Equal(png,await admin.GetByteArrayAsync(path));
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(await db.Audit.AnyAsync(a => a.Action == "GET " + path && a.CupId == Guid.Empty));
    }
}

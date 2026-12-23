using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api;
using Api.Data;
using Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Tests;

public partial class RegistrationTests
{
    private sealed class EventClock(DateTime at) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => at;
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task LateFinishKeepsBreakAndNextDayOrWarnsWithoutPartialChanges(bool enabled, bool overflow)
    {
        await AddMember("owner","HomeClub");
        await AddMember("owner","AwayClub");
        (await admin.PutAsJsonAsync("/api/admin/controls", new Controls(enabled, DateTimeOffset.UtcNow.AddHours(1)))).EnsureSuccessStatusCode();
        using var scope=factory.Services.CreateScope();
        var services=scope.ServiceProvider;
        var db=services.GetRequiredService<AppDbContext>();
        var teams=await db.Franchises.OrderBy(t=>t.Name).ToListAsync();
        var season=await db.Tournaments.SingleAsync();
        var start = new DateTime(2026,12,16,overflow?17:8,overflow?44:0,0,DateTimeKind.Utc);
        var tomorrow = start.AddDays(1);
        season.Calendar=new FixtureCalendar(2,10,5,"Arena",[start,start.AddMinutes(15),start.AddMinutes(30),tomorrow]);
        var first = new Fixture { HomeId=teams[0].Id, AwayId=teams[1].Id, TournamentId=season.Id, Kickoff=start,
            StartedAt=start, RunningSince=start, EndsAt=start.AddMinutes(10), Venue="Arena" };
        var second = new Fixture { HomeId=teams[1].Id, AwayId=teams[0].Id, TournamentId=season.Id, Kickoff=start.AddMinutes(15),
            EndsAt=start.AddMinutes(25), Venue="Arena" };
        db.AddRange(first,second);
        await db.SaveChangesAsync();
        var scorer=ActivatorUtilities.CreateInstance<ScoringService>(services,new EventClock(start.AddMinutes(18)));
        await scorer.Control(first.Id,"finish",new ClockCommand(first.Version),Guid.NewGuid(),true);
        db.ChangeTracker.Clear();
        Assert.True((await db.Fixtures.SingleAsync(f=>f.Id==first.Id)).Completed);
        var moved = enabled && !overflow;
        Assert.Equal(start.AddMinutes(moved?23:15),(await db.Fixtures.SingleAsync(f=>f.Id==second.Id)).Kickoff);
        var plan=(await db.Tournaments.SingleAsync()).Calendar!;
        Assert.Equal(start.AddMinutes(moved?38:30),plan.Kickoffs[2]);
        Assert.Equal(tomorrow,plan.Kickoffs[3]);
        Assert.Equal(overflow && enabled,(await db.Settings.SingleAsync()).DelayWarning!=null);
        await Login(client,"HomeClub");
        var alerts=(await client.GetFromJsonAsync<JsonElement>("/api/me/inbox")).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(moved,alerts.Any(i=>i.GetProperty("kind").GetString()=="Schedule"));
        Assert.Contains(alerts,i=>i.GetProperty("kind").GetString()=="Auction");
    }

    [Fact]
    public async Task IndependentTournamentSharesLoginButNoRegistrationsOrFees()
    {
        await AddMember("player","Oli");
        await AddMember("owner","Anna");
        await Login(client,"Oli");
        var create = await admin.PostAsJsonAsync("/api/admin/cups",new { name="January", demo=true });
        create.EnsureSuccessStatusCode();
        var prefix = "/cup/"+(await create.Content.ReadFromJsonAsync<Guid>())+"/api";
        var settings = prefix+"/admin/settings";
        (await admin.PutAsJsonAsync(settings, new SettingsEdit(300,500,6,4,10,null,true))).EnsureSuccessStatusCode();
        var setup = await admin.GetFromJsonAsync<JsonElement>(prefix+"/admin/readiness");
        Assert.Empty(setup.GetProperty("teams").EnumerateArray());
        Assert.Equal(0,setup.GetProperty("available").GetInt32());
        var me = await client.GetFromJsonAsync<JsonElement>(prefix+"/me");
        Assert.Equal(JsonValueKind.Null,me.GetProperty("status").ValueKind);
        using var form = new MultipartFormDataContent
        {
            { new StringContent("Oliver"),"name" }, { new StringContent("9876543210"),"phone" },
            { new StringContent("Oli@example.test"),"email" }, { new StringContent("true"),"join" },
            { new StringContent("Keeper"),"position" }, { new StringContent("TX-Oli"),"transactionId" },
            { new ByteArrayContent(png),"screenshot","proof.png" }
        };
        var join = await client.PostAsync(prefix+"/auth/register-player",form);
        join.EnsureSuccessStatusCode();
        var id = (await join.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound,(await admin.GetAsync("/api/admin/registrations/"+id)).StatusCode);
        (await admin.PostAsync(prefix+"/admin/registrations/"+id+"/approve",null)).EnsureSuccessStatusCode();
        var finance = await admin.GetFromJsonAsync<JsonElement>(prefix+"/admin/finance");
        Assert.True(finance.GetProperty("demo").GetBoolean());
        Assert.Equal(300,finance.GetProperty("players").GetDecimal());
        Assert.Equal(0,finance.GetProperty("owners").GetDecimal());
        Assert.Equal(600,(await admin.GetFromJsonAsync<JsonElement>("/api/admin/finance")).GetProperty("net").GetDecimal());
        Assert.Equal("Oli",(await client.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("profile").GetProperty("fullName").GetString());
        Assert.Equal("Oliver",(await client.GetFromJsonAsync<JsonElement>(prefix+"/me")).GetProperty("profile").GetProperty("fullName").GetString());
    }

    [Fact]
    public async Task PaymentsExcludeTestFeesAndPreventDuplicateOrExcessRefunds()
    {
        const string url = "/api/admin/finance";
        await AddMember("player","Ana");
        var id = (await admin.GetFromJsonAsync<JsonElement>(url)).GetProperty("rows")[0].GetProperty("id").GetGuid();
        (await admin.PutAsJsonAsync(url+"/classify",new Classify([id],true))).EnsureSuccessStatusCode();
        Assert.Equal(0,(await admin.GetFromJsonAsync<JsonElement>("/api/admin/overview")).GetProperty("players").GetProperty("fees").GetDecimal());
        var refund = new LedgerInput(Guid.NewGuid(),"Refund","Partial",70,id);
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync(url,refund)).StatusCode);
        (await admin.PutAsJsonAsync(url+"/classify",new Classify([id],false))).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync(url,refund)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync(url,refund)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await admin.PostAsJsonAsync(url,refund with { RequestId=Guid.NewGuid() })).StatusCode);
        (await admin.PostAsJsonAsync(url,new LedgerInput(Guid.NewGuid(),"Sponsor","Banner",50,null))).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync(url,new LedgerInput(Guid.NewGuid(),"Expense","Ground",12.50m,null))).EnsureSuccessStatusCode();
        Assert.Equal(67.50m,(await admin.GetFromJsonAsync<JsonElement>(url)).GetProperty("net").GetDecimal());
        await Login(client,"Ana");
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task CommunityPostsKitPollAndReadReceiptsAreScoped()
    {
        await AddMember("owner","Club");
        await AddMember("player","Jo");
        await Login(client,"Club");
        var kit = new Kit("#001122","#ffeeaa","Sash");
        (await client.PutAsJsonAsync("/api/owner/kit",kit)).EnsureSuccessStatusCode();
        Assert.Equal(kit,await client.GetFromJsonAsync<Kit>("/api/owner/kit"));
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PutAsJsonAsync("/api/owner/kit",kit with { Shirt="Blue" })).StatusCode);
        using var scope = factory.Services.CreateScope();
        var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var player=await db.Players.SingleAsync();
        player.FranchiseId=(await db.Franchises.SingleAsync()).Id;
        await db.SaveChangesAsync();
        for(var i=0;i<2;i++) (await client.PutAsync("/api/me/vote/"+player.Id,null)).EnsureSuccessStatusCode();
        Assert.Equal(1,(await client.GetFromJsonAsync<JsonElement>("/api/public/poll"))[0].GetProperty("votes").GetInt32());
        using var visitor = factory.CreateClient();
        var pollPath="/api/fans/choice";
        Assert.Equal(HttpStatusCode.Forbidden,(await visitor.PutAsync(pollPath+"/"+player.Id,null)).StatusCode);
        (await visitor.GetAsync(pollPath)).EnsureSuccessStatusCode();
        for(var i=0;i<2;i++) (await visitor.PutAsync(pollPath+"/"+player.Id,null)).EnsureSuccessStatusCode();
        Assert.Equal(2,(await visitor.GetFromJsonAsync<JsonElement>("/api/public/poll"))[0].GetProperty("votes").GetInt32());
        foreach(var kind in new[]{"Announcement","Sponsor","Highlight"})
        {
            using var body=new MultipartFormDataContent{{new StringContent(kind),"kind"},{new StringContent("Matchday"),"text"}};
            if(kind!="Announcement") body.Add(new ByteArrayContent(png),"image","image.png");
            (await admin.PostAsync("/api/admin/posts",body)).EnsureSuccessStatusCode();
        }
        var posts=await client.GetFromJsonAsync<JsonElement>("/api/public/posts");
        Assert.Equal(3,posts.GetArrayLength());
        var id=posts[0].GetProperty("id").GetGuid();
        (await client.GetAsync("/api/public/posts/"+id+"/image")).EnsureSuccessStatusCode();
        (await admin.DeleteAsync("/api/admin/posts/"+id)).EnsureSuccessStatusCode();
        var inbox=await client.GetFromJsonAsync<JsonElement>("/api/me/inbox");
        Assert.Contains(inbox.GetProperty("items").EnumerateArray(),x=>x.GetProperty("kind").GetString()=="Announcement");
        (await client.PutAsJsonAsync("/api/me/inbox",inbox.GetProperty("now").GetDateTimeOffset())).EnsureSuccessStatusCode();
        Assert.All((await client.GetFromJsonAsync<JsonElement>("/api/me/inbox")).GetProperty("items").EnumerateArray(),
            x=>Assert.False(x.GetProperty("unread").GetBoolean()));
    }
}

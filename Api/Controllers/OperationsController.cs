using Api.Services;
using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;

namespace Api.Controllers;

[ApiController, ResponseCache(NoStore = true), Authorize(Policy = "AdminOnly")]
public class OperationsController(OperationsService ops, CommunityService community) : ControllerBase
{
    [HttpPost("/api/admin/cups")]
    public Task<Guid> Create(NewCup input) => ops.Create(input);

    [HttpGet("/api/admin/readiness")]
    public Task<object> Readiness() => ops.Readiness();

    [HttpPut("/api/admin/controls")]
    public Task Configure(Controls input) => ops.Configure(input);

    [HttpGet("/api/admin/finance")]
    public Task<object> Finance() => ops.Accounts();

    [HttpPut("/api/admin/finance/classify")]
    public Task Classify(Classify input) => ops.ClassifyEntries(input);

    [HttpPost("/api/admin/finance")]
    public Task Record(LedgerInput input) => ops.Record(input);

    [HttpPost("/api/admin/posts"), RequestSizeLimit(600 * 1024)]
    public Task Publish([FromForm] string kind, [FromForm] string text, IFormFile? image) => community.Publish(kind,text,image);

    [HttpDelete("/api/admin/posts/{id:guid}")]
    public Task Remove(Guid id) => community.Remove(id);
}

[ApiController, ResponseCache(NoStore = true)]
public class CommunityController(OperationsService ops, CommunityService community,
    IDataProtectionProvider protection, AccountLimits limits) : ControllerBase
{
    private Guid Account => Guid.Parse(User.FindFirst("sub")!.Value);

    [HttpGet("/api/public/cups")]
    public Task<object> Cups() => ops.Cups();

    [HttpGet("/api/public/posts")]
    public Task<object> Feed() => community.Feed();

    [HttpGet("/api/public/posts/{id:guid}/image")]
    public async Task<IActionResult> Picture(Guid id)
    {
        var data = await community.Picture(id);
        return File(data.Bytes,data.ContentType);
    }

    [HttpGet("/api/public/vote-policy")]
    public object Policy([FromServices] IConfiguration config) => new { verifiedOnly = config.GetValue<bool>("Fans:VerifiedOnly") };

    [HttpGet("/api/public/poll")]
    public Task<object> Poll([FromServices] PublicViews views, [FromServices] Api.Data.AppDbContext db) => views.Get(db.CupId,"poll",community.Poll);

    // A guest poll is informal. Give each browser a random, signed identity scoped
    // to this competition. It is never accepted as an account or session token.
    private Guid? Visitor(bool create)
    {
        const string key = "fourside.fan";
        var path = (HttpContext.Items["cup"] is Guid cup ? "/cup/" + cup : "") + "/api/fans";
        var protector = protection.CreateProtector("Fourside.FanVote.v1", path);
        if (Request.Cookies[key] is string cookie)
        {
            try
            {
                if (Guid.TryParse(protector.Unprotect(cookie),out var voter)) return voter;
            }
            catch (CryptographicException) { /* Reissue on the next poll view. */ }
        }
        if (!create) return null;
        var id = Guid.NewGuid();
        Response.Cookies.Append(key,protector.Protect(id.ToString()),new CookieOptions {
            HttpOnly=true, SameSite=SameSiteMode.Strict, Path=path,
            Secure=Request.IsHttps || Request.Host.Host!="localhost", MaxAge=TimeSpan.FromDays(30)
        });
        return id;
    }

    [HttpGet("/api/fans/choice")]
    public async Task<object> GuestChoice() => new { player = await community.Vote(Visitor(true)!.Value,null) };

    [HttpPut("/api/fans/choice/{id:guid}")]
    public Task<Guid?> GuestVote(Guid id)
    {
        var guest = Visitor(false) ?? throw new RequestError("Enable cookies and reload the fan zone before voting.",403);
        limits.Check("poll",guest.ToString());
        return community.Vote(guest,id,guest:true);
    }

    [Authorize, HttpGet("/api/me/vote")]
    public async Task<object> Choice() => new { player = await community.Vote(Account,null) };

    [Authorize, HttpPut("/api/me/vote/{id:guid}")]
    public Task<Guid?> Vote(Guid id) => community.Vote(Account,id);

    [Authorize, HttpGet("/api/me/inbox")]
    public Task<object> Inbox() => community.Inbox(Account);

    [Authorize, HttpPut("/api/me/inbox")]
    public Task Read([FromBody] DateTimeOffset through) => community.Mark(Account, through);

    [Authorize(Roles = "Owner"), HttpGet("/api/owner/kit")]
    public Task<Kit> Kit() => community.Uniform(Account,null);

    [Authorize(Roles = "Owner"), HttpPut("/api/owner/kit")]
    public Task<Kit> Update(Kit kit) => community.Uniform(Account,kit);
}

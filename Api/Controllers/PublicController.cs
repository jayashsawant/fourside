using Api.Data;
using Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController, Route("api/public")]
public class PublicController(SiteService site) : ControllerBase
{
    [HttpGet("registration-check")]
    public object Check([FromServices] UploadChallenge check, [FromServices] AccountSafety safety) =>
        new { check.SiteKey, safety.Verify };

    [HttpGet("settings")]
    public Task<SettingsDto> Settings() => site.Settings();

    [HttpGet("settings/qr"), ResponseCache(NoStore = true)]
    public async Task<IActionResult> Qr()
    {
        var image = await site.Qr();
        return File(image.Bytes, image.ContentType);
    }

    [HttpGet("pages/{slug}")]
    public Task<PageDto> Page(string slug) => site.Page(slug);
}

[ApiController, Route("api/public/statistics")]
public class StatisticsController(StatisticsService service) : ControllerBase
{
    [HttpGet]
    public Task<List<PlayerStats>> Read([FromServices] PublicViews views, [FromServices] AppDbContext db) => views.Get(db.CupId,"statistics",service.Leaders);
}

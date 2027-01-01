using Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;

namespace Api.Controllers;

[ApiController, ResponseCache(NoStore = true)]
public class ClubController(ClubService service) : ControllerBase
{
    [HttpGet("/api/public/clubs")]
    public Task<object> Clubs([FromServices] PublicViews views, [FromServices] Api.Data.AppDbContext db) => views.Get(db.CupId,"clubs",service.Clubs);

    [HttpGet("/api/public/clubs/{id:guid}/image")]
    public async Task<IActionResult> Image(Guid id)
    {
        var image = await service.Image(id);
        return this.Revalidate(image);
    }

    [Authorize(Roles = "Owner,Player"), HttpGet("/api/me/visibility")]
    public Task<bool> Visibility() => service.Visibility(Guid.Parse(User.FindFirst("sub")!.Value),null);

    [Authorize(Roles = "Owner,Player"), HttpPut("/api/me/visibility")]
    public Task<bool> Update([FromBody] bool publish) => service.Visibility(Guid.Parse(User.FindFirst("sub")!.Value),publish);
}

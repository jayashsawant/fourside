using Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController, ResponseCache(NoStore = true)]
public class StandingsController(StandingsService service) : ControllerBase
{
    [HttpGet("/api/public/standings"), AllowAnonymous]
    public Task<TableView> Read() => service.Read();

    [HttpPost("/api/admin/playoffs"), Authorize(Roles = Roles.Admin)]
    public Task Publish(PlayoffRequest request) => service.Publish(request);
}

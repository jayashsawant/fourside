using Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController, Route("api/admin/fixtures"), Authorize(Roles = Roles.Admin)]
public class FixturesController(FixtureService service) : ControllerBase
{
    [HttpGet("/api/public/fixtures"), AllowAnonymous]
    public Task<FixtureList> List(Guid? teamId, [FromServices] PublicViews views, [FromServices] Api.Data.AppDbContext db) =>
        views.Get(db.CupId,"fixtures:" + teamId, () => service.List(teamId));

    [HttpPost("preview")]
    public Task<FixturePlan> Preview(ScheduleRequest schedule) => service.Preview(schedule);

    [HttpPost("publish")]
    public Task Publish(PublishRequest request) => service.Publish(request);

    [HttpPut("{id:guid}")]
    public Task Reschedule(Guid id, RescheduleRequest request) => service.Reschedule(id, request);

    public record DelayEdit(Guid Version, [System.ComponentModel.DataAnnotations.Range(1, 240)] int Minutes);

    [HttpPut("{id:guid}/delay")]
    public Task Delay(Guid id, DelayEdit request) => service.Delay(id, request.Version, request.Minutes);

    [HttpPut("{id:guid}/completion")]
    public Task Complete(Guid id, CompletionRequest request) => service.SetCompletion(id, request);
}

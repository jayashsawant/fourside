using Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController, Route("api/scoring/{id:guid}"), Authorize(Roles = Roles.Admin + "," + Roles.ScoreCounter)]
[ResponseCache(NoStore = true)]
public class ScoringController(ScoringService service) : ControllerBase
{
    private Guid Actor => Guid.Parse(User.FindFirst("sub")!.Value);

    [AllowAnonymous, HttpGet("/api/public/scores/{id:guid}")]
    public Task<Scoreboard> Read(Guid id) => service.Read(id);

    [HttpGet("players")]
    public Task<List<SquadOption>> Players(Guid id) => service.Players(id);

    [HttpPost("clock/{actionName}")]
    public Task Control(Guid id, string actionName, ClockCommand command) =>
        service.Control(id, actionName, command, Actor, User.IsInRole(Roles.Admin));

    public record AwardChoice(Guid Version, Guid? PlayerId);

    [HttpPut("award")]
    public Task Award(Guid id, AwardChoice command) => service.Award(id, command.Version, command.PlayerId);

    [HttpPost("events")]
    public Task Record(Guid id, PlayCommand command) => service.Record(id, command.Version, Actor, null, command);

    [HttpPut("events/{eventId:guid}")]
    public Task Correct(Guid id, Guid eventId, PlayCommand command) =>
        service.Record(id, command.Version, Actor, eventId, command);

    [HttpPost("events/{eventId:guid}/void")]
    public Task VoidEvent(Guid id, Guid eventId, ClockCommand command) =>
        service.Record(id, command.Version, Actor, eventId, null);
}

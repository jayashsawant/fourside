using Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController, Route("api/admin/score-counters"), Authorize(Roles = Roles.Admin)]
[ResponseCache(NoStore = true)]
public class ScoreCountersController(ScoreCounterService service) : ControllerBase
{
    [HttpGet]
    public Task<List<CounterRow>> List() => service.List();

    [HttpPut("{id:guid}/assign")]
    public Task Assign(Guid id) => service.Assign(id);

    [HttpPost]
    public Task Create(NewCounter input) => service.Create(input);

    [HttpPut("{id:guid}/access")]
    public Task Access(Guid id, CounterAccess input) => service.Access(id, input.Enabled!.Value);

    [HttpPut("{id:guid}/password")]
    public Task Password(Guid id, CounterPassword input) => service.Password(id, input);
}

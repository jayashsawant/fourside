using Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController, Authorize(Roles = "Admin,Owner"), ResponseCache(NoStore = true)]
public class MatchDayController(MatchDayService service) : ControllerBase
{
    private Guid? Owner => User.IsInRole(Roles.Admin) ? null : Guid.Parse(User.FindFirst("sub")!.Value);
    [HttpGet("/api/admin/attendance"), Authorize(Roles = "Admin")]
    public Task<object> Attendance() => service.Attendance();
    [HttpPut("/api/admin/attendance/{id:guid}"), Authorize(Roles = "Admin")]
    public Task CheckIn(Guid id, [FromBody] bool present) => service.CheckIn(id, present);
    [HttpPost("/api/admin/replace"), Authorize(Roles = "Admin")]
    public Task Replace(Replacement input) => service.Replace(input);
    [HttpGet("/api/lineups/{id:guid}/{team:guid}")]
    public Task<object> Sheet(Guid id, Guid team) => service.Sheet(id, team, Owner);
    [HttpPut("/api/lineups/{id:guid}/{team:guid}")]
    public Task<object> Save(Guid id, Guid team, MatchSelection edit) => service.Sheet(id, team, Owner, edit);
}

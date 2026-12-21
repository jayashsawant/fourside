using System.ComponentModel.DataAnnotations;
using Api.Data;
using Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Api.Controllers;

[ApiController, Route("api/admin"), Authorize(Roles = Roles.Admin)]
[ResponseCache(NoStore = true)]
public class ManagementController(DirectoryService directory, SquadService squads) : ControllerBase
{
    [HttpGet("overview")]
    public Task<Overview> Overview() => directory.Summary();

    [HttpGet("members")]
    public Task<MemberPage> Members(RegistrationType type, RegistrationStatus? status, string? search,
        [Range(1, 1000000)] int page = 1) => directory.List(type, status, search, page);

    [HttpGet("members/export")]
    public async Task<IActionResult> Export(RegistrationType type, RegistrationStatus? status, string? search)
    {
        var rows = await directory.Members(type, status, search).ToListAsync();
        return File(RosterWorkbook.Create(type, rows),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{type}s.xlsx");
    }

    [HttpPut("members/{id:guid}")]
    public Task Edit(Guid id, MemberEdit edit) => directory.Edit(id, edit);

    [HttpGet("members/{id:guid}/image")]
    public async Task<IActionResult> Image(Guid id)
    {
        var image = await directory.Image(id);
        return File(image.Bytes, image.ContentType);
    }

    [HttpPut("members/{id:guid}/image"), RequestSizeLimit(600 * 1024)]
    public Task Upload(Guid id, [FromForm] ImageUpload data) => directory.Upload(id, data.Image);

    [HttpPut("squads/{id:guid}/lineup")]
    public Task Lineup(Guid id, LineupEdit edit) => squads.SaveLineup(id, null, edit);

    [HttpGet("squads")]
    public Task<TeamList> Teams() => squads.Teams();

    [HttpPut("members/{id:guid}/squad")]
    public Task Assign(Guid id, Assignment assignment) => squads.Assign(id, assignment.FranchiseId);

    [HttpGet("auction-settings")]
    public Task<object> Rules() => squads.Rules();

    [HttpPut("auction-settings")]
    public Task Save(AuctionRules rules) => squads.SaveRules(rules);
}

[ApiController, Route("api/me/entry"), Authorize(Roles = Roles.Player + "," + Roles.Owner)]
[ResponseCache(NoStore = true)]
public class EntryController(DirectoryService directory, SquadService squads) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirst("sub")!.Value);

    [HttpGet]
    public async Task<MyEntry> Get()
    {
        await squads.RequireApproval(UserId);
        return await squads.Entry(UserId);
    }

    [Authorize(Roles = Roles.Owner), HttpPut("squads/{id:guid}/lineup")]
    public Task Lineup(Guid id, LineupEdit edit) => squads.SaveLineup(id, UserId, edit);

    [HttpGet("image")]
    public async Task<IActionResult> Image()
    {
        await squads.RequireApproval(UserId);
        var image = await directory.Image(UserId);
        return File(image.Bytes, image.ContentType);
    }

    [HttpPut("image"), RequestSizeLimit(600 * 1024)]
    public async Task Upload([FromForm] ImageUpload data)
    {
        await squads.RequireApproval(UserId);
        await directory.Upload(UserId, data.Image);
    }
}

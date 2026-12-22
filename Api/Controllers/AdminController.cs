using Api.Data;
using Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController, Route("api/admin")]
[Authorize(Roles = Roles.Admin)]
public class AdminController(SiteService site, FranchiseService teams) : ControllerBase
{
    [HttpGet("settings")]
    public Task<SettingsDto> Settings() => site.Settings();

    [HttpPut("settings")]
    public Task<SettingsDto> UpdateSettings(SettingsEdit edit) => site.Update(edit);

    [RequestSizeLimit(600 * 1024)]
    [HttpPut("settings/with-qr")]
    public Task<SettingsDto> UpdateWithQr([FromForm] SettingsEdit edit, [FromForm] ImageUpload upload) =>
        site.Update(edit, upload.Image);

    [RequestSizeLimit(600 * 1024)]
    [HttpPut("settings/qr")]
    public Task<SettingsDto> Upload([FromForm] ImageUpload upload) => site.Upload(upload.Image);

    [HttpGet("pages/{slug}")]
    public Task<PageDto> Page(string slug) => site.Page(slug);

    [HttpPut("pages/{slug}")]
    public Task<PageDto> UpdatePage(string slug, PageEdit edit) => site.Page(slug, edit);

    [HttpGet("franchises/{id:guid}")]
    public Task<FranchiseDto> Franchise(Guid id) => teams.ForAdmin(id);

    [HttpPut("franchises/{id:guid}")]
    public Task<FranchiseDto> UpdateFranchise(Guid id, AdminEdit edit) => teams.ForAdmin(id, edit);
}

using System.ComponentModel.DataAnnotations;
using System.Text;
using Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

public record NewSeason(Guid Current, [Required, MaxLength(120)] string Name, [Required] string Confirmation);
public class PaymentCorrection
{
    [Required, MaxLength(100)] public string TransactionId { get; set; } = "";
    [Required] public IFormFile Screenshot { get; set; } = null!;
}

[ApiController, ResponseCache(NoStore = true)]
public class SeasonController(SeasonService service, AuctionService auction, RegistrationService registrations) : ControllerBase
{
    [HttpGet("/api/admin/seasons"), Authorize(Roles = Roles.Admin)]
    public Task<object> Seasons() => service.List();

    [HttpGet("/api/admin/seasons/{id:guid}"), Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> Download(Guid id) =>
        File(Encoding.UTF8.GetBytes(await service.Archive(id)), "application/json", $"season-{id}.json");

    [HttpPost("/api/admin/seasons"), Authorize(Roles = Roles.Admin)]
    public Task Next(NewSeason input) => service.Next(input.Current, input.Name, input.Confirmation);

    [HttpPost("/api/admin/sales/{id:guid}/reverse"), Authorize(Roles = Roles.Admin)]
    public Task Reverse(Guid id) => auction.Reverse(id);

    [HttpPost("/api/me/resubmit"), Authorize(Roles = Roles.Player + "," + Roles.Owner), RequestSizeLimit(600 * 1024)]
    public Task Submit([FromForm] PaymentCorrection input) =>
        registrations.Resubmit(Guid.Parse(User.FindFirst("sub")!.Value), input.TransactionId, input.Screenshot);
}

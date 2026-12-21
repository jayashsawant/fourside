using Api.Data;
using Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController, Route("api/admin/registrations")]
[Authorize(Roles = Roles.Admin)]
public class RegistrationsController(RegistrationService service) : ControllerBase
{
    [HttpGet]
    public Task<List<ReviewDto>> List(RegistrationStatus? status, RegistrationType? type) =>
        service.List(status, type);

    [HttpGet("{id:guid}")]
    public Task<ReviewDetails> Details(Guid id) => service.Details(id);

    [HttpGet("{id:guid}/screenshot"), ResponseCache(NoStore = true)]
    public async Task<IActionResult> Screenshot(Guid id)
    {
        var image = await service.Screenshot(id);
        return File(image.Bytes, image.ContentType);
    }

    [HttpPost("{id:guid}/approve")]
    public Task<RegistrationReceipt> Approve(Guid id) =>
        service.Review(id, Guid.Parse(User.FindFirst("sub")!.Value), null);

    [HttpPost("{id:guid}/reject")]
    public Task<RegistrationReceipt> Reject(Guid id, RejectRequest request) =>
        service.Review(id, Guid.Parse(User.FindFirst("sub")!.Value), request.Reason);
}

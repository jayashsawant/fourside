using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

public record HealthResponse(string Status);

[ApiController]
public class HealthController : ControllerBase
{
    [HttpGet("/healthz")]
    [AllowAnonymous]
    public async Task<ActionResult<HealthResponse>> Get([FromServices] Api.Data.AppDbContext db)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
        deadline.CancelAfter(TimeSpan.FromSeconds(4));
        return await db.Database.CanConnectAsync(deadline.Token)
            ? Ok(new HealthResponse("ok")) : StatusCode(503, new HealthResponse("unavailable"));
    }
}

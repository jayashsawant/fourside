using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

public record HealthResponse(string Status);

[ApiController]
public class HealthController : ControllerBase
{
    [HttpGet("/healthz")]
    [AllowAnonymous]
    public HealthResponse Get() => new("ok");
}

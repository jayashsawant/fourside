using Api.Data;
using Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController, Route("api/auth")]
public class AuthController(AccountService accounts, RegistrationService registrations, IWebHostEnvironment env) : ControllerBase
{
    private const string CookieName = "fourside.refresh";

    private CookieOptions RefreshOptions() => new()
    {
        HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/api/auth",
        Secure = Request.IsHttps || !env.IsDevelopment() || Request.Host.Host != "localhost"
    };

    private TokenResponse SetSession(IssuedSession session)
    {
        var options = RefreshOptions();
        options.Expires = session.RefreshExpiresAt;
        Response.Cookies.Append(CookieName, session.RefreshToken, options);
        return session.Access;
    }

    [RequestSizeLimit(600 * 1024)]
    [HttpPost("register-player")]
    public Task<RegistrationReceipt> Player([FromForm] RegistrationForm form) =>
        accounts.Register(form, RegistrationType.Player, User.Identity?.IsAuthenticated == true ? AccountId : null);

    [RequestSizeLimit(600 * 1024)]
    [HttpPost("register-owner")]
    public Task<RegistrationReceipt> Owner([FromForm] RegistrationForm form) =>
        accounts.Register(form, RegistrationType.Owner, User.Identity?.IsAuthenticated == true ? AccountId : null);

    private Guid AccountId => Guid.Parse(User.FindFirst("sub")!.Value);
    private Guid SessionId => Guid.Parse(User.FindFirst("sid")!.Value);

    [Authorize, HttpGet("sessions"), ResponseCache(NoStore = true)]
    public Task<DeviceInfo[]> Sessions() => accounts.Devices(User);

    [Authorize, HttpDelete("sessions/{id:guid}")]
    public async Task Revoke(Guid id)
    {
        if (id == SessionId) throw new RequestError("Use Log out for this device.");
        await accounts.Logout(AccountId, id);
    }

    [Authorize, HttpPost("logout")]
    public async Task Logout()
    {
        await accounts.Logout(AccountId, SessionId);
        Response.Cookies.Delete(CookieName, RefreshOptions());
    }

    [Authorize, HttpPost("logout-all")]
    public async Task LogoutAll()
    {
        await accounts.LogoutAll(AccountId);
        Response.Cookies.Delete(CookieName, RefreshOptions());
    }

    [ResponseCache(NoStore = true)]
    [HttpPost("login")]
    public async Task<TokenResponse> Login(LoginRequest request) =>
        SetSession(await accounts.Login(request, Request.Headers.UserAgent.ToString(), Request.Cookies[CookieName]));

    [ResponseCache(NoStore = true)]
    [HttpPost("refresh")]
    public async Task<ActionResult<TokenResponse>> Refresh()
    {
        // A cross-origin browser must pass the allowlisted CORS preflight to send this header.
        if (Request.Headers["X-Fourside-Refresh"] != "1") return StatusCode(403);
        var session = await accounts.Refresh(Request.Cookies[CookieName], Request.Headers.UserAgent.ToString(),
            Guid.TryParse(Request.Headers["X-Refresh-Attempt"], out var retryId) ? retryId : Guid.Empty);
        if (session == null) return Unauthorized();
        return SetSession(session);
    }

    [Authorize, HttpGet("/api/me")]
    public Task<MeDto> Me() => registrations.Me(Guid.Parse(User.FindFirst("sub")!.Value),
        User.FindFirst("email")!.Value, User.FindFirst("role")!.Value);
}

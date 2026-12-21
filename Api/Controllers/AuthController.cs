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
        accounts.Register(form, RegistrationType.Player);

    [RequestSizeLimit(600 * 1024)]
    [HttpPost("register-owner")]
    public Task<RegistrationReceipt> Owner([FromForm] RegistrationForm form) =>
        accounts.Register(form, RegistrationType.Owner);

    [Authorize, HttpPost("logout")]
    public async Task Logout()
    {
        await accounts.Logout(Guid.Parse(User.FindFirst("sub")!.Value));
        Response.Cookies.Delete(CookieName, RefreshOptions());
    }

    [ResponseCache(NoStore = true)]
    [HttpPost("login")]
    public async Task<TokenResponse> Login(LoginRequest request) => SetSession(await accounts.Login(request));

    [ResponseCache(NoStore = true)]
    [HttpPost("refresh")]
    public async Task<ActionResult<TokenResponse>> Refresh()
    {
        // A cross-origin browser must pass the allowlisted CORS preflight to send this header.
        if (Request.Headers["X-Fourside-Refresh"] != "1") return StatusCode(403);
        var session = await accounts.Refresh(Request.Cookies[CookieName]);
        if (session == null) return Unauthorized();
        return SetSession(session);
    }

    [Authorize, HttpGet("/api/me")]
    public Task<MeDto> Me() => registrations.Me(Guid.Parse(User.FindFirst("sub")!.Value),
        User.FindFirst("email")!.Value, User.FindFirst("role")!.Value);
}

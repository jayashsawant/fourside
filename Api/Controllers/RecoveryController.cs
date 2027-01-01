using System.ComponentModel.DataAnnotations;
using Api.Data;
using Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Api.Controllers;

public record Forgot([Required, EmailAddress, MaxLength(256)] string Email);
public record Reset([Required, EmailAddress, MaxLength(256)] string Email,
    [Required, MaxLength(4096)] string Token, [Required, MaxLength(256)] string Password);

[ApiController, ResponseCache(NoStore = true)]
public class RecoveryController(RecoveryService recovery, AppDbContext db) : ControllerBase
{
    [HttpPost("/api/auth/forgot")]
    public Task Forgot(Forgot input) => recovery.Request(input.Email);

    [HttpPost("/api/auth/reset")]
    public Task Reset(Reset input) => recovery.Reset(input.Email, input.Token, input.Password);

    [Authorize(Roles = Roles.Admin), HttpGet("/api/admin/audit")]
    public async Task<object> Audit([Range(1, 1000000)] int page = 1) =>
        await (from a in db.Audit join u in db.Users on a.Actor equals u.Id
            where a.CupId == db.CupId
            orderby a.Id descending select new { a.Id, a.At, a.Action, u.Email })
            .Skip((page - 1) * 30).Take(31).ToListAsync();
}

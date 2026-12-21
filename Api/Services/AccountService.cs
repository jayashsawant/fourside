using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace Api.Services;

public record IssuedSession(TokenResponse Access, string RefreshToken, DateTime RefreshExpiresAt);

public class AccountService(AppDbContext db, UserManager<AppUser> users, IConfiguration config,
    AccountLimits limits, TimeProvider clock)
{
    public async Task<RegistrationReceipt> Register(RegistrationForm form, RegistrationType type)
    {
        limits.Check("registration", form.Email);
        if (type == RegistrationType.Player && string.IsNullOrWhiteSpace(form.Position))
            throw new RequestError("Position is required for players.");

        var settings = await db.Settings.Select(s => new { s.RegistrationOpen, s.PlayerRegistrationFee, s.OwnerFranchiseFee })
            .SingleAsync();
        if (!settings.RegistrationOpen) throw new RequestError("Registration is closed.", 409);
        var email = form.Email.Trim();
        var transactionId = form.TransactionId.Trim().ToUpperInvariant();
        if (await users.FindByEmailAsync(email) != null)
            throw new RequestError("Email already registered.", 409);
        if (await db.Registrations.AnyAsync(r => r.TransactionId == transactionId))
            throw new RequestError("Transaction ID already used.", 409);

        var image = await Images.Read(form.Screenshot);
        // Identity saves immediately. Include those writes in the same transaction as payment proof.
        await using var transaction = await db.Database.BeginTransactionAsync();
        var user = new AppUser { Email = email, UserName = email };
        var result = await users.CreateAsync(user, form.Password);
        if (!result.Succeeded)
            throw new RequestError(string.Join(" ", result.Errors.Select(e => e.Description)));
        if (!(await users.AddToRoleAsync(user, type.ToString())).Succeeded)
            throw new InvalidOperationException("Registration role unavailable.");

        if (type == RegistrationType.Player)
        {
            var player = new PlayerProfile { UserId = user.Id, FullName = form.Name.Trim(),
                Phone = form.Phone.Trim(), Position = form.Position!.Trim(), JerseySize = form.JerseySize };
            // SQLite test databases only support identity on the primary key.
            if (!db.Database.IsNpgsql())
                player.AuctionNumber = (await db.Players.MaxAsync(p => (int?)p.AuctionNumber) ?? 0) + 1;
            db.Players.Add(player);
        }
        else
            db.Owners.Add(new OwnerProfile { UserId = user.Id, FullName = form.Name.Trim(), Phone = form.Phone.Trim() });

        var registration = new Registration
        {
            UserId = user.Id, Type = type, Status = RegistrationStatus.Pending,
            TransactionId = transactionId, ScreenshotBytes = image.Bytes, ScreenshotContentType = image.ContentType,
            AmountDeclared = type == RegistrationType.Player ? settings.PlayerRegistrationFee : settings.OwnerFranchiseFee
        };
        db.Registrations.Add(registration);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return new(registration.Id, registration.Status);
    }

    // Identity changes the stamp on password reset. Never expose its raw value in a JWT.
    private static string Version(string stamp) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stamp)));

    public async Task<bool> IsCurrent(ClaimsPrincipal principal)
    {
        if (!Guid.TryParse(principal.FindFirst("sub")?.Value, out var id)) return false;
        var role = principal.FindFirst("role")?.Value;
        var current = await (from u in db.Users
                             join membership in db.UserRoles on u.Id equals membership.UserId
                             join r in db.Roles on membership.RoleId equals r.Id
                             where u.Id == id && r.Name == role
                             select new { u.SecurityStamp, u.ScoringSession }).SingleOrDefaultAsync();
        if (current?.SecurityStamp == null ||
            principal.FindFirst("sessionVersion")?.Value != Version(current.SecurityStamp)) return false;

        return role != Roles.ScoreCounter ||
            (Guid.TryParse(principal.FindFirst("session")?.Value, out var session)
                && session == current.ScoringSession);
    }

    public async Task Logout(Guid id)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var user = await users.FindByIdAsync(id.ToString());
        if (user == null) throw new RequestError("Session expired.", 401);
        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded)
            throw new RequestError("Unable to sign out all devices. Please retry.", 409);
        await db.RefreshGrants.Where(g => g.UserId == id).ExecuteDeleteAsync();
        await tx.CommitAsync();
    }

    public async Task<IssuedSession> Login(LoginRequest request)
    {
        limits.Check("login", request.Email);
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user == null || !await users.CheckPasswordAsync(user, request.Password))
            throw new RequestError("Invalid email or password.", 401);

        var role = (await users.GetRolesAsync(user)).Single();
        var now = clock.GetUtcNow().UtcDateTime;
        await db.RefreshGrants.Where(g => g.ExpiresAt <= now).ExecuteDeleteAsync();
        return await Issue(user, role, Guid.NewGuid(), now.AddDays(7));
    }

    public async Task<IssuedSession?> Refresh(string? secret)
    {
        if (secret?.Length != 64) return null;
        var key = Version(secret);
        var now = clock.GetUtcNow().UtcDateTime;
        await using var tx = await db.Database.BeginTransactionAsync();
        var grant = await db.RefreshGrants.AsNoTracking().SingleOrDefaultAsync(g => g.Id == key && g.ExpiresAt > now);
        if (grant == null) return null;

        // Atomic consumption prevents two requests from issuing successors to the same cookie.
        var consumed = await db.RefreshGrants.Where(g => g.Id == key && !g.Consumed)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.Consumed, true));
        var user = await users.FindByIdAsync(grant.UserId.ToString());
        if (consumed != 1 || user?.SecurityStamp == null || Version(user.SecurityStamp) != grant.StampVersion ||
            user.ScoringSession != grant.ScoringSession || !await users.IsInRoleAsync(user, grant.Role))
        {
            await db.RefreshGrants.Where(g => g.SessionId == grant.SessionId).ExecuteDeleteAsync();
            await tx.CommitAsync();
            return null;
        }
        var next = await Issue(user, grant.Role, grant.SessionId, grant.ExpiresAt);
        await tx.CommitAsync();
        return next;
    }

    private async Task<IssuedSession> Issue(AppUser user, string role, Guid sessionId, DateTime refreshExpiresAt)
    {
        var version = Version(user.SecurityStamp!);
        var claims = new List<Claim>
        {
            new("sub", user.Id.ToString()), new("role", role), new("email", user.Email!),
            new("sessionVersion", version), new("jti", Guid.NewGuid().ToString())
        };
        if (role == Roles.ScoreCounter)
        {
            if (user.ScoringSession == null) throw new RequestError("Scoring access disabled.", 403);
            claims.Add(new Claim("session", user.ScoringSession.Value.ToString()));
        }
        var expires = clock.GetUtcNow().UtcDateTime.AddMinutes(15);
        if (expires > refreshExpiresAt) expires = refreshExpiresAt;
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:Key"]!));
        var token = new JwtSecurityToken(config["Jwt:Issuer"], config["Jwt:Audience"],
            claims,
            expires: expires, signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        db.RefreshGrants.Add(new RefreshGrant
        {
            Id = Version(secret), SessionId = sessionId, UserId = user.Id, Role = role,
            StampVersion = version, ScoringSession = user.ScoringSession, ExpiresAt = refreshExpiresAt
        });
        await db.SaveChangesAsync();
        return new(new TokenResponse(new JwtSecurityTokenHandler().WriteToken(token), expires, role, sessionId),
            secret, refreshExpiresAt);
    }
}

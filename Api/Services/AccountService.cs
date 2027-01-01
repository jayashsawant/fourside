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
public record DeviceInfo(Guid SessionId, string Device, DateTime? LastActiveAt, DateTime SignedInAt, bool Current);

public class AccountService(AppDbContext db, UserManager<AppUser> users, IConfiguration config,
    AccountLimits limits, TimeProvider clock, AccountSafety safety, UploadChallenge challenge)
{
    private const int SessionDays = 7;

    public async Task<RegistrationReceipt> Register(RegistrationForm form, RegistrationType type, Guid? signedIn = null)
    {
        limits.Check("registration", form.Email);
        await challenge.Check(form.Challenge);
        if (type == RegistrationType.Player && string.IsNullOrWhiteSpace(form.Position))
            throw new RequestError("Position is required for players.");

        var settings = await db.Settings.Select(s => new { s.RegistrationOpen, s.Demo, s.PlayerRegistrationFee, s.OwnerFranchiseFee })
            .SingleAsync();
        if (!settings.RegistrationOpen) throw new RequestError("Registration is closed.", 409);
        var email = form.Email.Trim();
        var transactionId = form.TransactionId.Trim().ToUpperInvariant();
        if (form.Join && signedIn == null) throw new RequestError("Sign in before joining.",401);
        var existing = await users.FindByEmailAsync(email);
        if (!form.Join && string.IsNullOrWhiteSpace(form.Password)) throw new RequestError("Password is required.");
        if (existing != null && (!form.Join || existing.Id != signedIn || !await users.IsInRoleAsync(existing, type.ToString())
            || await db.Registrations.AnyAsync(r => r.UserId == existing.Id)))
        {
            if (!form.Join) _ = users.PasswordHasher.HashPassword(new AppUser(),form.Password!);
            throw new RequestError("Unable to register these details. If you already have an account, sign in to join.", 409);
        }
        if (form.Join && existing == null)
            throw new RequestError("Use the email of your signed-in account.", 409);
        if (await db.Registrations.AnyAsync(r => r.TransactionId == transactionId))
            throw new RequestError("Transaction ID already used.", 409);

        // A per-tournament ceiling prevents unlimited pending upload storage even across IPs.
        var pendingLimit = Math.Clamp(config.GetValue("Limits:PendingRegistrations",500),1,5000);
        if (await db.Registrations.CountAsync(r=>r.Status==RegistrationStatus.Pending) >= pendingLimit)
            throw new RequestError("The registration queue is full. Please contact the organiser.",409);
        var image = await Images.Read(form.Screenshot);
        // Identity saves immediately. Include those writes in the same transaction as payment proof.
        await using var transaction = await db.Database.BeginTransactionAsync();
        var user = existing ?? new AppUser { Email = email, UserName = email };
        if (existing == null)
        {
            var result = await users.CreateAsync(user, form.Password!);
            if (!result.Succeeded)
                throw new RequestError(string.Join(" ", result.Errors.Select(e => e.Description)));
            if (!(await users.AddToRoleAsync(user, type.ToString())).Succeeded)
                throw new InvalidOperationException("Registration role unavailable.");
        }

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
            UserId = user.Id, Type = type, IsDemo = settings.Demo, Status = RegistrationStatus.Pending,
            TransactionId = transactionId, ScreenshotBytes = image.Bytes, ScreenshotContentType = image.ContentType,
            AmountDeclared = type == RegistrationType.Player ? settings.PlayerRegistrationFee : settings.OwnerFranchiseFee
        };
        db.Registrations.Add(registration);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        if (safety.Verify && !settings.Demo) await safety.Invite(user);
        return new(registration.Id, registration.Status);
    }

    // Identity changes the stamp on password reset. Never expose its raw value in a JWT.
    private static string Version(string stamp) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stamp)));

    public async Task<bool> IsCurrent(ClaimsPrincipal principal)
    {
        if (!Guid.TryParse(principal.FindFirst("sub")?.Value, out var id) ||
            !Guid.TryParse(principal.FindFirst("sid")?.Value, out var sid)) return false;
        var now = clock.GetUtcNow().UtcDateTime;
        var role = principal.FindFirst("role")?.Value;
        var current = await (from u in db.Users
                             join membership in db.UserRoles on u.Id equals membership.UserId
                             join r in db.Roles on membership.RoleId equals r.Id
                             join g in db.RefreshGrants on u.Id equals g.UserId
                             where u.Id == id && r.Name == role && g.Role == role &&
                                   g.SessionId == sid && !g.Consumed && g.ExpiresAt > now
                             select new { u.SecurityStamp, u.ScoringSession, g.LastActiveAt }).SingleOrDefaultAsync();
        if (current?.SecurityStamp == null ||
            principal.FindFirst("sessionVersion")?.Value != Version(current.SecurityStamp)) return false;

        if (role == Roles.ScoreCounter && (!Guid.TryParse(principal.FindFirst("session")?.Value, out var session)
            || session != current.ScoringSession)) return false;

        // Polling dashboards should not write on every authenticated request.
        var cutoff = now.AddMinutes(-1);
        if (current.LastActiveAt == null || current.LastActiveAt < cutoff)
            await db.RefreshGrants.Where(g => g.UserId == id && g.SessionId == sid && !g.Consumed &&
                    (g.LastActiveAt == null || g.LastActiveAt < cutoff))
                .ExecuteUpdateAsync(u => u.SetProperty(g => g.LastActiveAt, now));
        return true;
    }

    public async Task<DeviceInfo[]> Devices(ClaimsPrincipal principal)
    {
        var id = Guid.Parse(principal.FindFirst("sub")!.Value);
        var sid = Guid.Parse(principal.FindFirst("sid")!.Value);
        var version = principal.FindFirst("sessionVersion")!.Value;
        var role = principal.FindFirst("role")!.Value;
        Guid? scoring = Guid.TryParse(principal.FindFirst("session")?.Value, out var s) ? s : null;
        var now = clock.GetUtcNow().UtcDateTime;
        var active = await db.RefreshGrants.AsNoTracking()
            .Where(g => g.UserId == id && !g.Consumed && g.ExpiresAt > now && g.Role == role &&
                        g.StampVersion == version && g.ScoringSession == scoring)
            .OrderByDescending(g => g.SessionId == sid).ThenByDescending(g => g.LastActiveAt ?? DateTime.MinValue)
            .Select(g => new { g.SessionId, g.Device, g.LastActiveAt, g.ExpiresAt }).ToArrayAsync();
        // The deadline is fixed at login and never moves during refresh.
        return active.Select(g => new DeviceInfo(g.SessionId, g.Device ?? "Earlier browser session",
            g.LastActiveAt, g.ExpiresAt.AddDays(-SessionDays), g.SessionId == sid)).ToArray();
    }

    // Rotation inserts a successor. Serialize it with revocation on a stable row so a
    // concurrent logout can't miss the just-issued cookie. SQLite serializes writers.
    private async Task LockAccount(Guid id)
    {
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM \"AspNetUsers\" WHERE \"Id\" = {id} FOR UPDATE");
    }

    public async Task Logout(Guid id, Guid sid)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await LockAccount(id);
        await db.RefreshGrants.Where(g => g.UserId == id && g.SessionId == sid).ExecuteDeleteAsync();
        await tx.CommitAsync();
    }

    public async Task LogoutAll(Guid id)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await LockAccount(id);
        var user = await users.FindByIdAsync(id.ToString());
        if (user == null) throw new RequestError("Session expired.", 401);
        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded)
            throw new RequestError("Unable to sign out all devices. Please retry.", 409);
        await db.RefreshGrants.Where(g => g.UserId == id).ExecuteDeleteAsync();
        await tx.CommitAsync();
    }

    public async Task<IssuedSession> Login(LoginRequest request, string agent, string? previous)
    {
        limits.Check("login", request.Email);
        var user = await users.FindByEmailAsync(request.Email.Trim());
        await safety.Validate(user, request);
        if (user == null) throw new RequestError("Invalid email or password.",401);

        var role = (await users.GetRolesAsync(user)).Single();
        var now = clock.GetUtcNow().UtcDateTime;
        await db.RefreshGrants.Where(g => g.ExpiresAt <= now).ExecuteDeleteAsync();
        if (previous?.Length == 64)
        {
            var key = Version(previous);
            var replaced = await db.RefreshGrants.Where(g => g.UserId == user.Id && g.Id == key)
                .Select(g => (Guid?)g.SessionId).SingleOrDefaultAsync();
            if (replaced.HasValue) await Logout(user.Id, replaced.Value);
        }
        return await Issue(user, role, Guid.NewGuid(), now.AddDays(SessionDays), DeviceName(agent));
    }

    public async Task<IssuedSession?> Refresh(string? secret, string agent, Guid retryId = default)
    {
        if (secret?.Length != 64) return null;
        var key = Version(secret);
        var now = clock.GetUtcNow().UtcDateTime;
        await using var tx = await db.Database.BeginTransactionAsync();
        var grant = await db.RefreshGrants.AsNoTracking().SingleOrDefaultAsync(g => g.Id == key && g.ExpiresAt > now);
        if (grant == null) return null;
        await LockAccount(grant.UserId);

        // Atomic consumption prevents two requests from issuing successors to the same cookie.
        var consumed = await db.RefreshGrants.Where(g => g.Id == key && !g.Consumed)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.Consumed, true));
        var user = await users.FindByIdAsync(grant.UserId.ToString());
        var valid = user?.SecurityStamp != null && Version(user.SecurityStamp) == grant.StampVersion &&
            user.ScoringSession == grant.ScoringSession && await users.IsInRoleAsync(user, grant.Role);
        if (valid && consumed == 0 && safety.Retry(key, retryId) is { } prior)
        {
            var successor = Version(prior.RefreshToken);
            if (await db.RefreshGrants.AnyAsync(g => g.Id == successor && !g.Consumed && g.SessionId == grant.SessionId && g.ExpiresAt > now))
                return prior;
        }
        if (consumed != 1 || !valid || user == null)
        {
            await db.RefreshGrants.Where(g => g.UserId == grant.UserId && g.SessionId == grant.SessionId).ExecuteDeleteAsync();
            await tx.CommitAsync();
            return null;
        }
        var next = await Issue(user, grant.Role, grant.SessionId, grant.ExpiresAt, grant.Device ?? DeviceName(agent));
        await tx.CommitAsync();
        safety.Remember(key, retryId, next);
        return next;
    }

    private static string DeviceName(string agent)
    {
        bool Has(string token) => agent.Contains(token, StringComparison.OrdinalIgnoreCase);
        var platform = Has("iPhone") ? "iPhone" : Has("iPad") || Has("Macintosh") && Has("Mobile/") ? "iPad" :
            Has("Android") ? "Android" : Has("Windows") ? "Windows" : Has("CrOS") ? "ChromeOS" :
            Has("Macintosh") ? "macOS" : Has("Linux") ? "Linux" : "unknown device";
        var browser = Has("Edg/") || Has("EdgA/") || Has("EdgiOS/") ? "Edge" :
            Has("SamsungBrowser/") ? "Samsung Internet" : Has("OPR/") ? "Opera" :
            Has("Firefox/") || Has("FxiOS/") ? "Firefox" : Has("Chrome/") || Has("CriOS/") ? "Chrome" :
            Has("Safari/") ? "Safari" : "Browser";
        return $"{browser} on {platform}";
    }

    private async Task<IssuedSession> Issue(AppUser user, string role, Guid sessionId, DateTime refreshExpiresAt, string device)
    {
        var version = Version(user.SecurityStamp!);
        var claims = new List<Claim>
        {
            new("sub", user.Id.ToString()), new("role", role), new("email", user.Email!),
            new("sessionVersion", version), new("sid", sessionId.ToString()), new("jti", Guid.NewGuid().ToString())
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
            Device = device, LastActiveAt = clock.GetUtcNow().UtcDateTime,
            StampVersion = version, ScoringSession = user.ScoringSession, ExpiresAt = refreshExpiresAt
        });
        await db.SaveChangesAsync();
        return new(new TokenResponse(new JwtSecurityTokenHandler().WriteToken(token), expires, role, sessionId),
            secret, refreshExpiresAt);
    }
}

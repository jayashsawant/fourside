using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

public class RegistrationService(AppDbContext db, StandingsCache cache, AccountSafety safety, RecoveryQueue queue)
{
    // Project only the queue fields so the list never loads payment images.
    private IQueryable<ReviewDto> Queue(Guid? id = null, RegistrationStatus? status = null, RegistrationType? type = null) =>
        from r in db.Registrations
        join u in db.Users on r.UserId equals u.Id
        where (!id.HasValue || r.Id == id) && (!status.HasValue || r.Status == status)
            && (!type.HasValue || r.Type == type)
        orderby r.SubmittedAt descending
        select new ReviewDto(r.Id, r.UserId, u.Email!, r.Type, r.Status, r.TransactionId,
            r.AmountDeclared, r.SubmittedAt, r.ReviewedAt, r.ReviewedByUserId, r.RejectionReason, r.IsDemo, u.EmailConfirmed, r.ScreenshotContentType != "");

    public Task<List<ReviewDto>> List(RegistrationStatus? status, RegistrationType? type) =>
        Queue(status: status, type: type).ToListAsync();

    private Task<ProfileDto> Profile(Guid id, RegistrationType type) =>
        type == RegistrationType.Player
        ? db.Players.Where(p => p.UserId == id).Select(p =>
            new ProfileDto(p.FullName, p.Phone, p.Position, p.JerseySize)).SingleAsync()
        : db.Owners.Where(o => o.UserId == id).Select(o =>
            new ProfileDto(o.FullName, o.Phone, null, null)).SingleAsync();

    public async Task<ReviewDetails> Details(Guid id)
    {
        var row = await Queue(id).SingleOrDefaultAsync() ?? throw Missing();
        var franchiseId = await db.Franchises.Where(f => f.OwnerUserId == row.UserId)
            .Select(f => (Guid?)f.Id).SingleOrDefaultAsync();
        return new(row, await Profile(row.UserId, row.Type), franchiseId, $"/api/admin/registrations/{id}/screenshot");
    }

    public async Task<ImageData> Screenshot(Guid id) =>
        await db.Registrations.Where(r => r.Id == id && r.ScreenshotContentType != "")
            .Select(r => new ImageData(r.ScreenshotBytes, r.ScreenshotContentType)).SingleOrDefaultAsync()
            ?? throw Missing();

    public async Task<RegistrationReceipt> Review(Guid id, Guid admin, string? reason)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Settings.ExecuteUpdateAsync(s => s.SetProperty(x => x.UpdatedAt, DateTime.UtcNow));
        var row = await db.Registrations.AsNoTracking().Where(r => r.Id == id)
            .Select(r => new Registration { Id = r.Id, UserId = r.UserId, CupId = r.CupId, Type = r.Type, Status = r.Status, IsDemo = r.IsDemo })
            .SingleOrDefaultAsync() ?? throw Missing();
        db.Attach(row);
        var user = await db.Users.Where(u => u.Id == row.UserId).Select(u => new { u.Email, u.EmailConfirmed }).SingleAsync();
        if (reason == null && !row.IsDemo && safety.Verify && !user.EmailConfirmed)
            throw new RequestError("Email verification pending. Ask the participant to use Verify email on the login page.",409);
        if (row.Status != RegistrationStatus.Pending)
            throw new RequestError("Registration already reviewed.", 409);

        row.Status = reason == null ? RegistrationStatus.Approved : RegistrationStatus.Rejected;
        row.RejectionReason = reason?.Trim();
        row.ReviewedAt = DateTime.UtcNow;
        row.ReviewedByUserId = admin;
        if (row.Status == RegistrationStatus.Approved && row.Type == RegistrationType.Owner)
        {
            var max = await db.Settings.Select(s => s.MaxTeams).SingleAsync();
            if (await db.Franchises.CountAsync() >= max)
                throw new RequestError("Team limit reached. Review the maximum in Settings before approving another owner.", 409);
            var owner = await Profile(row.UserId, row.Type);
            db.Franchises.Add(new Franchise { OwnerUserId = row.UserId, Name = owner.FullName + " FC",
                OwnerName = owner.FullName, OwnerContactNumber = owner.Phone });
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        if (row.Type == RegistrationType.Owner) cache.Invalidate();
        if (safety.Notices && !row.IsDemo && user.EmailConfirmed && user.Email != null)
            queue.Notify(user.Email, "Fourside registration update", $"Your registration was {row.Status.ToString().ToLowerInvariant()}. Sign in for details.");
        return new(row.Id, row.Status);
    }

    public async Task Resubmit(Guid user, string transactionId, IFormFile file)
    {
        var row = await db.Registrations.SingleOrDefaultAsync(r => r.UserId == user) ?? throw Missing();
        if (row.Status != RegistrationStatus.Rejected) throw new RequestError("Only rejected entries can be resubmitted.", 409);
        var code = transactionId.Trim().ToUpperInvariant();
        if (await db.Registrations.AnyAsync(r => r.Id != row.Id && r.TransactionId == code))
            throw new RequestError("Transaction ID already used.", 409);
        var proof = await Images.Read(file);
        row.TransactionId = code;
        row.ScreenshotBytes = proof.Bytes;
        row.ScreenshotContentType = proof.ContentType;
        row.RejectionReason = null;
        row.ReviewedAt = null;
        row.ReviewedByUserId = null;
        row.SubmittedAt = DateTime.UtcNow;
        row.Status = RegistrationStatus.Pending;
        await db.SaveChangesAsync();
    }

    public async Task<MeDto> Me(Guid id, string email, string role)
    {
        var row = await db.Registrations.Where(r => r.UserId == id)
            .Select(r => new { r.Status, r.Type, r.RejectionReason }).SingleOrDefaultAsync();
        var me = new MeDto(id, email, role, row?.Status, row?.RejectionReason, null, null);
        // Read status on every request so approval takes effect with the current JWT.
        if (row?.Status != RegistrationStatus.Approved || row.Type.ToString() != role) return me;
        var franchise = role == Roles.Owner ? await db.Franchises.Where(f => f.OwnerUserId == id)
            .Select(f => new FranchiseDto(f.Id, f.Name, f.OwnerName, f.OwnerContactNumber, f.LogoUrl, f.OwnerUserId))
            .SingleOrDefaultAsync() : null;
        return me with { Profile = await Profile(id, row.Type), Franchise = franchise };
    }

    private static RequestError Missing() => new("Registration not found.", 404);
}

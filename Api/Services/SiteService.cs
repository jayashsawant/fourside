using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

public class SiteService(AppDbContext db)
{
    private static SettingsDto ToDto(TournamentSettings s) => new(s.PlayerRegistrationFee,
        s.OwnerFranchiseFee, s.SquadSize, s.PlayingTeamSize, s.MaxTeams, s.PaymentUpiId,
        s.RegistrationOpen, s.PaymentQrImage == null ? null : "/api/public/settings/qr", s.Demo);

    public Task<SettingsDto> Settings() => db.Settings.Select(s => new SettingsDto(
        s.PlayerRegistrationFee, s.OwnerFranchiseFee, s.SquadSize, s.PlayingTeamSize, s.MaxTeams,
        s.PaymentUpiId, s.RegistrationOpen, s.PaymentQrImage == null ? null : "/api/public/settings/qr",
        s.Demo)).SingleAsync();

    public async Task<SettingsDto> Update(SettingsEdit edit, IFormFile? qr = null)
    {
        // Validate the upload before locking the row, then publish all payment details together.
        var image = qr == null ? null : await Images.Read(qr);
        // Hold the same row lock as squad and budget updates while checking capacity.
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Settings.ExecuteUpdateAsync(set => set.SetProperty(s => s.UpdatedAt, DateTime.UtcNow));
        var s = await db.Settings.SingleAsync();
        if (edit.SquadSize != s.SquadSize && await db.Lots.AnyAsync(l => l.ClosedAt == null || l.State == LotState.Sold))
            throw new RequestError("Squad size is locked during bidding and after the first sale.", 409);
        var playerSlots = edit.SquadSize - 1;
        if (s.BasePrice * (long)playerSlots > s.TeamBudget)
            throw new RequestError("Increase the auction budget before increasing squad size.");
        if (await db.Players.Where(p => p.FranchiseId != null).GroupBy(p => p.FranchiseId)
            .AnyAsync(g => g.Count() > playerSlots))
            throw new RequestError("A squad exceeds this size including its playing owner.");
        if (edit.PlayingTeamSize < s.PlayingTeamSize && await db.Franchises.AnyAsync(f =>
            db.Players.Count(p => p.FranchiseId == f.Id && p.IsStarter) + (f.OwnerIsStarter ? 1 : 0) > edit.PlayingTeamSize))
            throw new RequestError("Reduce existing starting lineups before lowering the playing team size.", 409);
        if (edit.SquadSize < edit.PlayingTeamSize)
            throw new RequestError("Squad size must cover the playing team.");
        if (!s.Demo && edit.RegistrationOpen && string.IsNullOrWhiteSpace(edit.PaymentUpiId))
            throw new RequestError("Enter a UPI ID before opening registration.");
        if (!s.Demo && edit.RegistrationOpen && image == null && s.PaymentQrImage == null)
            throw new RequestError("Choose a payment QR image before opening registration.");
        s.PlayerRegistrationFee = edit.PlayerRegistrationFee;
        s.OwnerFranchiseFee = edit.OwnerFranchiseFee;
        s.SquadSize = edit.SquadSize;
        s.PlayingTeamSize = edit.PlayingTeamSize;
        if (edit.MaxTeams < await db.Franchises.CountAsync())
            throw new RequestError("Maximum teams cannot be lower than the number of approved owners.");
        s.MaxTeams = edit.MaxTeams;
        if (image != null)
        {
            s.PaymentQrImage = image.Bytes;
            s.PaymentQrContentType = image.ContentType;
        }
        s.PaymentUpiId = edit.PaymentUpiId?.Trim() ?? "";
        s.RegistrationOpen = edit.RegistrationOpen;
        s.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return ToDto(s);
    }

    public async Task<ImageData> Qr()
    {
        var s = await db.Settings.SingleAsync();
        if (s.PaymentQrImage == null) throw new RequestError("QR image not configured.", 404);
        return new(s.PaymentQrImage, s.PaymentQrContentType!);
    }

    public async Task<SettingsDto> Upload(IFormFile file)
    {
        var image = await Images.Read(file);
        var s = await db.Settings.SingleAsync();
        s.PaymentQrImage = image.Bytes;
        s.PaymentQrContentType = image.ContentType;
        s.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return ToDto(s);
    }

    public async Task<PageDto> Page(string slug, PageEdit? edit = null)
    {
        var page = await db.Pages.SingleOrDefaultAsync(p => p.Slug == slug)
            ?? throw new RequestError("Page not found.", 404);
        if (edit != null)
        {
            page.Title = edit.Title.Trim();
            page.Body = edit.Body;
            page.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        return new(page.Slug, page.Title, page.Body);
    }
}

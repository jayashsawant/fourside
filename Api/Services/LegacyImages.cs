using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Services;

// One explicitly selected tournament, one row in memory at a time. Roll back if any image fails.
public static class LegacyImages
{
    public static async Task Run(AppDbContext db, Guid cup, bool apply)
    {
        db.CupId = cup;
        if (!await db.Settings.AnyAsync()) throw new InvalidOperationException("Tournament unavailable.");
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        var count = 0;
        async Task<ImageData> Clean(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes);
            count++;
            return await Images.Read(new FormFile(stream,0,bytes.Length,"image","upload"));
        }
        foreach (var id in await db.Players.Where(p=>p.Photo != null).Select(p=>p.Id).ToListAsync())
        {
            var p = await db.Players.SingleAsync(p=>p.Id==id);
            var image = await Clean(p.Photo!);
            p.Photo = image.Bytes;
            p.PhotoType = image.ContentType;
            p.UpdatedAt = DateTime.UtcNow;
            if (apply) await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
        foreach (var id in await db.Franchises.Where(f=>f.Logo != null).Select(f=>f.Id).ToListAsync())
        {
            var team = await db.Franchises.SingleAsync(f=>f.Id==id);
            var image = await Clean(team.Logo!);
            team.Logo = image.Bytes;
            team.LogoType = image.ContentType;
            team.UpdatedAt = DateTime.UtcNow;
            if (apply) await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
        foreach (var id in await db.Registrations.Where(r=>r.ScreenshotContentType!="").Select(r=>r.Id).ToListAsync())
        {
            var r = await db.Registrations.SingleAsync(r=>r.Id==id);
            var image = await Clean(r.ScreenshotBytes);
            r.ScreenshotBytes = image.Bytes;
            r.ScreenshotContentType = image.ContentType;
            if (apply) await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
        var settings = await db.Settings.SingleAsync();
        if (settings.PaymentQrImage != null)
        {
            var image = await Clean(settings.PaymentQrImage);
            settings.PaymentQrImage = image.Bytes;
            settings.PaymentQrContentType = image.ContentType;
            if (apply) await db.SaveChangesAsync();
        }
        if (apply) await tx.CommitAsync();
        Console.WriteLine($"{(apply ? "Updated" : "Checked")} {count} images.");
    }
}

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SkiaSharp;

namespace Api.Services;

public class RequestError(string message, int status = 400) : Exception(message)
{
    public int Status => status;
}

public class RequestErrorFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        var error = context.Exception switch
        {
            RequestError e => e,
            DbUpdateConcurrencyException => new RequestError("Registration already reviewed.", 409),
            DbUpdateException { InnerException: PostgresException { SqlState: "23505" } pg } =>
                new RequestError(pg.ConstraintName switch
                {
                    "IX_FanVote_SeasonId_UserId" or "IX_Votes_SeasonId_UserId" => "Refresh to see your vote.",
                    "IX_Ledger_CupId_RequestId" => "Ledger entry already saved.",
                    "IX_Registrations_CupId_TransactionId" => "Transaction ID already used.",
                    "IX_Franchises_CupId_OwnerUserId" => "Owner already has a franchise.",
                    _ => "Email already registered."
                }, 409),
            _ => null
        };
        if (error == null) return;
        if (error.Status == 429) context.HttpContext.Response.Headers.RetryAfter = "60";
        context.Result = new ObjectResult(new ProblemDetails { Status = error.Status, Detail = error.Message })
            { StatusCode = error.Status };
        context.ExceptionHandled = true;
    }
}

public static class Images
{
    public static async Task<ImageData> Read(IFormFile file)
    {
        if (file.Length is <= 0 or > 500 * 1024)
            throw new RequestError("Upload an image up to 500 KB.");

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        var bytes = buffer.ToArray();
        // Decode the content instead of trusting the supplied MIME type or extension.
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        var mime = codec?.EncodedFormat switch
        {
            SKEncodedImageFormat.Jpeg => "image/jpeg",
            SKEncodedImageFormat.Png => "image/png",
            SKEncodedImageFormat.Webp => "image/webp",
            _ => throw new RequestError("Upload a JPEG, PNG or WebP image.")
        };
        if ((long)codec.Info.Width * codec.Info.Height > 12_000_000)
            throw new RequestError("Image exceeds 12 megapixels.");
        using var bitmap = new SKBitmap(codec.Info);
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            throw new RequestError("Invalid image.");
        return new(bytes, mime);
    }
}

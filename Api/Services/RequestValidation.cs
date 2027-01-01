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
            DbUpdateConcurrencyException => new RequestError("This record changed. Refresh and try again.", 409),
            DbUpdateException { InnerException: PostgresException { SqlState: "23505" } pg } =>
                new RequestError(pg.ConstraintName switch
                {
                    "IX_FanVote_SeasonId_UserId" or "IX_Votes_SeasonId_UserId" => "Refresh to see your vote.",
                    "IX_Ledger_CupId_RequestId" => "Ledger entry already saved.",
                    "IX_Registrations_CupId_TransactionId" => "Transaction ID already used.",
                    "IX_Franchises_CupId_OwnerUserId" => "Owner already has a franchise.",
                    _ => "This entry conflicts with an existing record. Check your details."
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
    private static readonly SemaphoreSlim Slots = new(2, 2);
    public static async Task<ImageData> Read(IFormFile file)
    {
        if (!await Slots.WaitAsync(TimeSpan.FromSeconds(2))) throw new RequestError("Uploads busy. Retry shortly.", 429);
        try { return await Decode(file); }
        finally { Slots.Release(); }
    }

    private static async Task<ImageData> Decode(IFormFile file)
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
        if ((long)codec.Info.Width * codec.Info.Height > 6_000_000 || codec.Info.Width > 6000 || codec.Info.Height > 6000)
            throw new RequestError("Use up to 6 megapixels and 6000 pixels per side.");
        using var bitmap = new SKBitmap(codec.Info);
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            throw new RequestError("Invalid image.");
        // Apply EXIF orientation to the pixels, then discard the container and its metadata.
        var orientation = (int)codec.EncodedOrigin;
        int w = bitmap.Width, h = bitmap.Height;
        using var clean = new SKBitmap(orientation >= 5 ? h : w, orientation >= 5 ? w : h);
        using var canvas = new SKCanvas(clean);
        var matrix = orientation switch
        {
            2 => new SKMatrix(-1,0,w, 0,1,0, 0,0,1),
            3 => new SKMatrix(-1,0,w, 0,-1,h, 0,0,1),
            4 => new SKMatrix(1,0,0, 0,-1,h, 0,0,1),
            5 => new SKMatrix(0,1,0, 1,0,0, 0,0,1),
            6 => new SKMatrix(0,-1,h, 1,0,0, 0,0,1),
            7 => new SKMatrix(0,-1,h, -1,0,w, 0,0,1),
            8 => new SKMatrix(0,1,0, -1,0,w, 0,0,1),
            _ => SKMatrix.Identity
        };
        canvas.Clear(SKColors.Transparent);
        canvas.SetMatrix(matrix);
        using var image = SKImage.FromBitmap(bitmap);
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions());
        using var encoded = clean.Encode(codec.EncodedFormat, 90);
        if (encoded == null || encoded.Size > 500 * 1024) throw new RequestError("Choose a smaller image.");
        return new(encoded.ToArray(), mime);
    }
}

using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace Api.Controllers;

internal static class PublicImages
{
    public static IActionResult Revalidate(this ControllerBase controller, ImageData image)
    {
        var tag = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(image.Bytes));
        controller.Response.Headers.CacheControl = "private, no-cache, must-revalidate";
        return new FileContentResult(image.Bytes,image.ContentType) { EntityTag = new EntityTagHeaderValue("\"" + tag + "\"") };
    }
}

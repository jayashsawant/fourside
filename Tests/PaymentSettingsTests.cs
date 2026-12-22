using System.Net;
using System.Net.Http.Json;
using Api;
using Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Tests;

public partial class RegistrationTests
{
    private const string WithQr = "/api/admin/settings/with-qr";

    private static MultipartFormDataContent QrSettings(byte[] bytes, string upi = "club@example") => new()
    {
        { new StringContent("120.50"), "playerRegistrationFee" },
        { new StringContent("650"), "ownerFranchiseFee" },
        { new StringContent("6"), "squadSize" },
        { new StringContent("4"), "playingTeamSize" },
        { new StringContent("10"), "maxTeams" },
        { new StringContent(upi), "paymentUpiId" },
        { new StringContent("true"), "registrationOpen" },
        { new ByteArrayContent(bytes), "image", "payment.png" }
    };

    [Fact]
    public async Task SaveSettingsCanOpenRegistrationWithFirstQrInOneRequest()
    {
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Settings.SingleAsync();
            row.PaymentQrImage = null;
            row.PaymentQrContentType = null;
            row.RegistrationOpen = false;
            row.PaymentUpiId = "";
            await db.SaveChangesAsync();
        }
        var missing = await admin.PutAsJsonAsync("/api/admin/settings", new SettingsEdit(100,500,6,4,10,"club@example",true));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("QR image", await missing.Content.ReadAsStringAsync());
        using var form = QrSettings(png, " club@example ");
        (await admin.PutAsync(WithQr, form)).EnsureSuccessStatusCode();
        var current = await client.GetFromJsonAsync<SettingsDto>("/api/public/settings");
        Assert.True(current!.RegistrationOpen);
        Assert.Equal("club@example", current.PaymentUpiId);
        Assert.Equal(120.50m, current.PlayerRegistrationFee);
        Assert.Equal(10, current.MaxTeams);
        Assert.Equal(png, await client.GetByteArrayAsync(current.PaymentQrImageUrl));
    }

    [Fact]
    public async Task InvalidQrOrSettingsCannotPartiallyReplacePublishedPaymentDetails()
    {
        var before = await client.GetFromJsonAsync<SettingsDto>("/api/public/settings");
        using var bad = QrSettings([1,2,3]);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync(WithQr, bad)).StatusCode);
        using var missingUpi = QrSettings(png, "  ");
        var response = await admin.PutAsync(WithQr, missingUpi);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("UPI ID", await response.Content.ReadAsStringAsync());
        using var denied = QrSettings(png);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsync(WithQr, denied)).StatusCode);
        Assert.Equal(before, await client.GetFromJsonAsync<SettingsDto>("/api/public/settings"));
        Assert.Equal(png, await client.GetByteArrayAsync(before!.PaymentQrImageUrl));
    }
}

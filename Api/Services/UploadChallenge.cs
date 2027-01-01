namespace Api.Services;

public class UploadChallenge(IConfiguration config, IHttpClientFactory clients)
{
    public string? SiteKey => config["Turnstile:SiteKey"];

    public async Task Check(string? token)
    {
        var key = config["Turnstile:Secret"];
        if (string.IsNullOrWhiteSpace(key) && string.IsNullOrWhiteSpace(SiteKey)) return;
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(SiteKey))
            throw new RequestError("Registration verification is unavailable. Contact the organiser.",503);
        if (string.IsNullOrWhiteSpace(token)) throw new RequestError("Complete the registration check.");
        try
        {
            using var client = clients.CreateClient("RecoveryMail");
            client.Timeout = TimeSpan.FromSeconds(8);
            using var response = await client.PostAsync("https://challenges.cloudflare.com/turnstile/v0/siteverify",
                new FormUrlEncodedContent(new Dictionary<string,string> { ["secret"] = key, ["response"] = token }));
            response.EnsureSuccessStatusCode();
            var result = await response.Content.ReadFromJsonAsync<CheckResult>();
            if (result?.Success != true || result.Action != "register" ||
                (config["Turnstile:Hostname"] is string host && !host.Equals(result.Hostname,StringComparison.OrdinalIgnoreCase)))
                throw new RequestError("Please complete the registration check again.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            throw new RequestError("Unable to check registration. Retry shortly.",503);
        }
    }
    private sealed record CheckResult(bool Success, string? Action, string? Hostname);
}

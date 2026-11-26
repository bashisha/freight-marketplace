using System.Net.Http.Headers;
using System.Net.Http.Json;
using Freight.Api.Shared;

namespace Freight.Api.IntegrationTests;

public record TokenResponse(string AccessToken, string RefreshToken, Guid UserId, bool IsNewUser);

public static class TestAuth
{
    private static int _counter = 100000;

    /// <summary>A unique, valid Ethio telecom number for each call.</summary>
    public static string NewPhone() => $"+2519{Interlocked.Increment(ref _counter):D8}";

    public static async Task<TokenResponse> SignInTokensAsync(ApiFactory f, string phone)
    {
        var anon = f.CreateClient();
        (await anon.PostAsJsonAsync("/auth/otp", new { phone })).EnsureSuccessStatusCode();
        PhoneNumber.TryNormalize(phone, out var e164);
        var res = await anon.PostAsJsonAsync("/auth/verify", new { phone, code = f.Sms.LastCodeFor(e164) });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<TokenResponse>())!;
    }

    public static async Task<(HttpClient Client, Guid UserId)> SignInAsync(ApiFactory f, string? phone = null)
    {
        var tokens = await SignInTokensAsync(f, phone ?? NewPhone());
        return (Bearer(f, tokens.AccessToken), tokens.UserId);
    }

    public static HttpClient Bearer(ApiFactory f, string accessToken)
    {
        var client = f.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }
}

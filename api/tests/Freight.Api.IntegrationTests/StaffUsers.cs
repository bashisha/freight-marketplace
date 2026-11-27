using System.Net.Http.Json;
using System.Security.Cryptography;
using Freight.Api.Modules.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Freight.Api.IntegrationTests;

public record StaffUser(Guid Id, string Email, string Password, string? TotpKey);

public static class StaffUsers
{
    public static async Task<StaffUser> CreateAsync(ApiFactory f, string role, bool enableTotp)
    {
        using var scope = f.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var email = $"staff-{Guid.NewGuid():N}@example.test";
        var password = "Staff-Password-1!" + Guid.NewGuid().ToString("N")[..8]; // always a digit and a symbol
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
        Check(await users.CreateAsync(user, password));
        Check(await users.AddToRoleAsync(user, role));
        string? key = null;
        if (enableTotp)
        {
            Check(await users.ResetAuthenticatorKeyAsync(user));
            key = await users.GetAuthenticatorKeyAsync(user);
            Check(await users.SetTwoFactorEnabledAsync(user, true));
        }
        return new StaffUser(user.Id, email, password, key);
    }

    public static async Task<HttpClient> SignInAsync(ApiFactory f, string role) => (await SignInWithUserAsync(f, role)).Client;

    public static async Task<(HttpClient Client, StaffUser User)> SignInWithUserAsync(ApiFactory f, string role)
    {
        var staff = await CreateAsync(f, role, enableTotp: true);
        var res = await f.CreateClient().PostAsJsonAsync("/staff/auth/login",
            new { email = staff.Email, password = staff.Password, totpCode = Totp.Code(staff.TotpKey!, f.Clock.GetUtcNow()) });
        res.EnsureSuccessStatusCode();
        var tokens = (await res.Content.ReadFromJsonAsync<TokenResponse>())!;
        return (TestAuth.Bearer(f, tokens.AccessToken), staff);
    }

    private static void Check(IdentityResult r)
    {
        if (!r.Succeeded) throw new InvalidOperationException(string.Join("; ", r.Errors.Select(e => e.Description)));
    }
}

/// <summary>RFC 6238 TOTP (SHA1, 6 digits, 30 s) — what an authenticator app computes from the setup key.</summary>
public static class Totp
{
    public static string Code(string base32Key, DateTimeOffset at)
    {
        var counter = at.ToUnixTimeSeconds() / 30;
        var msg = BitConverter.GetBytes(counter);
        if (BitConverter.IsLittleEndian) Array.Reverse(msg);
        var hash = new HMACSHA1(Base32(base32Key)).ComputeHash(msg);
        var o = hash[^1] & 0xf;
        var bin = ((hash[o] & 0x7f) << 24) | (hash[o + 1] << 16) | (hash[o + 2] << 8) | hash[o + 3];
        return (bin % 1_000_000).ToString("D6");
    }

    private static byte[] Base32(string s)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        s = s.TrimEnd('=').ToUpperInvariant().Replace(" ", "");
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in s)
        {
            buffer = (buffer << 5) | alphabet.IndexOf(c);
            bits += 5;
            if (bits >= 8) { bytes.Add((byte)(buffer >> (bits - 8))); bits -= 8; }
        }
        return bytes.ToArray();
    }
}

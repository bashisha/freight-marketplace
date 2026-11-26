using System.Security.Cryptography;
using System.Text;
using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Accounts;

public interface IOtpService
{
    Task RequestAsync(string phone, OtpPurpose purpose);
    Task<bool> VerifyAsync(string phone, string code, OtpPurpose purpose);
}

public class OtpService(AppDbContext db, ISmsSender sms, TimeProvider clock) : IOtpService
{
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);
    public const int MaxAttempts = 5;
    public const int MaxRequestsPerWindow = 3;
    public static readonly TimeSpan RequestWindow = TimeSpan.FromMinutes(15);

    public async Task RequestAsync(string phone, OtpPurpose purpose)
    {
        var e164 = PhoneNumber.NormalizeOrThrow(phone);
        var now = clock.GetUtcNow();
        var since = now - RequestWindow;
        if (await db.OtpCodes.CountAsync(o => o.Phone == e164 && o.CreatedAt > since) >= MaxRequestsPerWindow)
            throw new DomainException("otp_rate_limited", "Too many codes requested. Try again in a few minutes.", StatusCodes.Status429TooManyRequests);

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var otp = new OtpCode { Phone = e164, Purpose = purpose, ExpiresAt = now + Ttl, CreatedAt = now };
        otp.CodeHash = Hash(otp.Id, purpose, code);
        db.OtpCodes.Add(otp);
        await db.SaveChangesAsync();

        // TODO(owner): Tigrinya wording for this message.
        await sms.SendAsync(e164, $"Your verification code is {code}. It expires in 5 minutes.");
    }

    public async Task<bool> VerifyAsync(string phone, string code, OtpPurpose purpose)
    {
        if (!PhoneNumber.TryNormalize(phone, out var e164) || string.IsNullOrWhiteSpace(code)) return false;
        var now = clock.GetUtcNow();
        var otp = await db.OtpCodes
            .Where(o => o.Phone == e164 && o.Purpose == purpose && o.ConsumedAt == null)
            .OrderByDescending(o => o.CreatedAt).FirstOrDefaultAsync();
        if (otp is null || otp.ExpiresAt <= now || otp.Attempts >= MaxAttempts) return false;

        otp.Attempts++;
        var ok = CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(otp.CodeHash), Encoding.ASCII.GetBytes(Hash(otp.Id, purpose, code.Trim())));
        if (ok) otp.ConsumedAt = now;
        await db.SaveChangesAsync();
        return ok;
    }

    private static string Hash(Guid id, OtpPurpose purpose, string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{id:N}:{purpose}:{code}")));
}

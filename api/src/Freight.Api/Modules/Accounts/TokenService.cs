using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Freight.Api.Modules.Accounts;

public class JwtOptions
{
    public string Issuer { get; set; } = "";
    public string Audience { get; set; } = "";
    public string SigningKey { get; set; } = "";
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(15);
    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromDays(30);

    public SymmetricSecurityKey Key() => new(Encoding.UTF8.GetBytes(SigningKey));
}

public record TokenPair(string AccessToken, string RefreshToken, Guid UserId, bool IsNewUser = false);

public interface ITokenService
{
    Task<TokenPair> IssueAsync(AppUser user, bool isNewUser = false);
    Task<TokenPair> RefreshAsync(string refreshToken);
    Task RevokeFamilyOfAsync(string refreshToken);
    Task RevokeAllForUserAsync(Guid userId);
}

public class TokenService(AppDbContext db, IOptions<JwtOptions> options, TimeProvider clock,
    Microsoft.AspNetCore.Identity.UserManager<AppUser> users) : ITokenService
{
    private static DomainException Invalid() =>
        new("refresh_invalid", "Please sign in again.", StatusCodes.Status401Unauthorized);

    public Task<TokenPair> IssueAsync(AppUser user, bool isNewUser = false) => IssueAsync(user, Guid.NewGuid(), isNewUser);

    private async Task<TokenPair> IssueAsync(AppUser user, Guid familyId, bool isNewUser)
    {
        var o = options.Value;
        var now = clock.GetUtcNow();
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
        };
        if (user.PhoneNumber is not null) claims.Add(new("phone", user.PhoneNumber));
        foreach (var role in await users.GetRolesAsync(user)) claims.Add(new("role", role));

        var access = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = o.Issuer,
            Audience = o.Audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = (now + o.AccessTokenLifetime).UtcDateTime,
            SigningCredentials = new SigningCredentials(o.Key(), SecurityAlgorithms.HmacSha256),
        });

        var refresh = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        db.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id, FamilyId = familyId, TokenHash = Hash(refresh), ExpiresAt = now + o.RefreshTokenLifetime,
        });
        await db.SaveChangesAsync();
        return new TokenPair(access, refresh, user.Id, isNewUser);
    }

    public async Task<TokenPair> RefreshAsync(string refreshToken)
    {
        var now = clock.GetUtcNow();
        var token = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == Hash(refreshToken ?? ""));
        if (token is null) throw Invalid();
        if (await db.Users.AnyAsync(u => u.Id == token.UserId && u.AccessBlocked))
        {
            await RevokeFamilyAsync(token.FamilyId);
            throw new DomainException("access_revoked", "This account was disabled. Contact support.", StatusCodes.Status401Unauthorized);
        }
        if (token.UsedAt is not null || token.RevokedAt is not null)
        {
            // Reuse of a spent token means it may have been stolen: kill the whole sign-in.
            await RevokeFamilyAsync(token.FamilyId);
            throw Invalid();
        }
        if (token.ExpiresAt <= now) throw Invalid();

        var user = await db.Users.SingleAsync(u => u.Id == token.UserId);
        if (user.AccessBlocked)
        {
            await RevokeFamilyAsync(token.FamilyId);
            throw Invalid();
        }
        token.UsedAt = now;
        await db.SaveChangesAsync();
        return await IssueAsync(user, token.FamilyId, false);
    }

    public async Task RevokeFamilyOfAsync(string refreshToken)
    {
        var token = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == Hash(refreshToken ?? ""));
        if (token is not null) await RevokeFamilyAsync(token.FamilyId);
    }

    public async Task RevokeAllForUserAsync(Guid userId)
    {
        var now = clock.GetUtcNow();
        await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now));
    }

    private async Task RevokeFamilyAsync(Guid familyId)
    {
        var now = clock.GetUtcNow();
        await db.RefreshTokens.Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now));
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

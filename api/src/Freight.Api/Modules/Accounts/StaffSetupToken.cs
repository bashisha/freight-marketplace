using System.Security.Cryptography;
using System.Text;
using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Freight.Api.Modules.Accounts;

/// <summary>One-time link a new (or reset) staff member uses to set a password. Only the hash is stored.</summary>
public class StaffSetupToken : Entity
{
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }

    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Creates a token row (not yet saved) and returns the raw token to put in the link.</summary>
    public static (StaffSetupToken Row, string Token) Create(Guid userId, DateTimeOffset now)
    {
        var token = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        return (new StaffSetupToken { UserId = userId, TokenHash = Hash(token), CreatedAt = now, ExpiresAt = now + Lifetime }, token);
    }

    private static string Base64UrlEncode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

public class StaffSetupTokenConfig : IEntityTypeConfiguration<StaffSetupToken>
{
    public void Configure(EntityTypeBuilder<StaffSetupToken> b)
    {
        b.Property(x => x.TokenHash).HasMaxLength(64);
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => x.UserId);
    }
}

/// <summary>Staff names for messages such as "Already handled by Selam".</summary>
public interface IStaffDirectory
{
    Task<string> NameOfAsync(Guid userId);
}

public class StaffDirectory(AppDbContext db) : IStaffDirectory
{
    public async Task<string> NameOfAsync(Guid userId) =>
        await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.DisplayName ?? u.Email).SingleOrDefaultAsync()
        ?? "another staff member";
}

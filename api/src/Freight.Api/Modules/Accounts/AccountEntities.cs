using Freight.Api.Shared;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Freight.Api.Modules.Accounts;

public class AppUser : IdentityUser<Guid>
{
    public string? DisplayName { get; set; }
    public bool IsSuspended { get; set; }
    /// <summary>Lock-out: sign-in and refresh refused, staff requests rejected. Used to disable staff and (Task 4) for fraud.</summary>
    public bool AccessBlocked { get; set; }
    public DateTimeOffset? LastSignInAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public enum OtpPurpose { SignIn, PayoutAccountChange }

public class OtpCode : Entity
{
    public string Phone { get; set; } = "";
    public OtpPurpose Purpose { get; set; }
    public string CodeHash { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
}

public class RefreshToken : Entity
{
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public Guid FamilyId { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

public class AccountEntitiesConfig :
    IEntityTypeConfiguration<AppUser>, IEntityTypeConfiguration<OtpCode>, IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<AppUser> b)
    {
        b.Property(x => x.DisplayName).HasMaxLength(100);
        b.HasIndex(x => x.PhoneNumber).IsUnique().HasFilter("[PhoneNumber] IS NOT NULL");
    }

    public void Configure(EntityTypeBuilder<OtpCode> b)
    {
        b.Property(x => x.Phone).HasMaxLength(16);
        b.Property(x => x.CodeHash).HasMaxLength(64);
        b.Property(x => x.Purpose).HasConversion<string>().HasMaxLength(30);
        b.HasIndex(x => new { x.Phone, x.CreatedAt });
    }

    public void Configure(EntityTypeBuilder<RefreshToken> b)
    {
        b.Property(x => x.TokenHash).HasMaxLength(64);
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => x.FamilyId);
        b.HasIndex(x => x.UserId);
    }
}

using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Freight.Api.Modules.Verification;

public class Document : Entity
{
    public DocumentType Type { get; set; }
    /// <summary>The person the document belongs to (or who uploaded it, for truck and business documents).</summary>
    public Guid OwnerUserId { get; set; }
    public Guid? CarrierId { get; set; }
    public Guid? TruckId { get; set; }
    public string FileKey { get; set; } = "";
    public DateOnly? ExpiresOn { get; set; }
    public DocStatus Status { get; set; }
    public string? RejectReason { get; set; }
    public Guid? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    [System.ComponentModel.DataAnnotations.Timestamp] public byte[] RowVersion { get; set; } = [];
}

public enum PayoutKind { Telebirr, Bank }

public class PayoutAccount : Entity
{
    public Guid CarrierId { get; set; }
    public PayoutKind Kind { get; set; }
    /// <summary>Chapa bank code; "telebirr" for telebirr wallets.</summary>
    public string? BankCode { get; set; }
    public string AccountNumber { get; set; } = "";
    public string AccountName { get; set; } = "";
    public DocStatus Status { get; set; }
    public string? RejectReason { get; set; }
    /// <summary>When payouts may start using this account (approval time, or approval + hold for a replacement).</summary>
    public DateTimeOffset? ActiveFrom { get; set; }
    public Guid? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    [System.ComponentModel.DataAnnotations.Timestamp] public byte[] RowVersion { get; set; } = [];
}

public class VerificationEntitiesConfig : IEntityTypeConfiguration<Document>, IEntityTypeConfiguration<PayoutAccount>
{
    public void Configure(EntityTypeBuilder<Document> b)
    {
        b.Property(x => x.Type).HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.FileKey).HasMaxLength(300);
        b.Property(x => x.RejectReason).HasMaxLength(500);
        b.HasIndex(x => x.OwnerUserId);
        b.HasIndex(x => x.TruckId);
        b.HasIndex(x => new { x.Status, x.CreatedAt });
    }

    public void Configure(EntityTypeBuilder<PayoutAccount> b)
    {
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.BankCode).HasMaxLength(40);
        b.Property(x => x.AccountNumber).HasMaxLength(40);
        b.Property(x => x.AccountName).HasMaxLength(120);
        b.Property(x => x.RejectReason).HasMaxLength(500);
        b.HasIndex(x => x.CarrierId);
    }
}

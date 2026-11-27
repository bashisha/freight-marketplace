using System.ComponentModel.DataAnnotations;
using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Freight.Api.Modules.Payments;

public enum OrphanedPaymentStatus { Open, Resolved }

/// <summary>
/// Money Chapa collected that funds no load (an expired or replaced checkout paid late) or arrived with the wrong
/// amount. Staff refund it in the Chapa dashboard and mark it resolved here; the app moves no money for it.
/// </summary>
public class OrphanedPayment : Entity
{
    public string TxRef { get; set; } = "";
    public Guid? LoadId { get; set; }
    public decimal Amount { get; set; }
    public string Reason { get; set; } = "";
    public OrphanedPaymentStatus Status { get; set; }
    public string? Note { get; set; }
    public Guid? HandledByUserId { get; set; }
    public DateTimeOffset? HandledAt { get; set; }
    [Timestamp] public byte[] RowVersion { get; set; } = [];
}

public class OrphanedPaymentConfig : IEntityTypeConfiguration<OrphanedPayment>
{
    public void Configure(EntityTypeBuilder<OrphanedPayment> b)
    {
        b.Property(x => x.TxRef).HasMaxLength(100);
        b.HasIndex(x => x.TxRef).IsUnique();
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Reason).HasMaxLength(30);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Note).HasMaxLength(1000);
        b.HasIndex(x => x.Status);
    }
}

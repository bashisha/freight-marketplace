using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Freight.Api.Modules.Payments;

public enum LedgerEntryType { Collection, Commission, CollectionFee, TransferFee, Payout, Refund, PlatformFeeAbsorbed }

/// <summary>Append-only record of every money movement for a load. Never updated or deleted.</summary>
public class LedgerEntry : Entity
{
    public Guid LoadId { get; set; }
    public LedgerEntryType Type { get; set; }
    public decimal Amount { get; set; }
    public string? ExternalRef { get; set; }
}

public class LedgerEntryConfig : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> b)
    {
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Type).HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.ExternalRef).HasMaxLength(200);
        b.HasIndex(x => x.LoadId);
        // The same external transaction can't be recorded twice for the same purpose (duplicate webhooks, retries).
        b.HasIndex(x => new { x.LoadId, x.Type, x.ExternalRef }).IsUnique().HasFilter("[ExternalRef] IS NOT NULL");
    }
}

public interface ILedger
{
    Task AppendAsync(Guid loadId, LedgerEntryType type, decimal amount, string? externalRef);
    /// <summary>Money collected for the load that hasn't yet left as commission, fees, payout or refund.</summary>
    Task<decimal> HeldAsync(Guid loadId);
    Task<bool> ReconcilesAsync(Guid loadId);
}

public class Ledger(AppDbContext db) : ILedger
{
    public async Task AppendAsync(Guid loadId, LedgerEntryType type, decimal amount, string? externalRef)
    {
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount), "Ledger amounts are non-negative; the type gives the direction.");
        db.LedgerEntries.Add(new LedgerEntry { LoadId = loadId, Type = type, Amount = amount, ExternalRef = externalRef });
        await db.SaveChangesAsync();
    }

    public async Task<decimal> HeldAsync(Guid loadId)
    {
        var sums = await db.LedgerEntries.Where(e => e.LoadId == loadId)
            .GroupBy(e => e.Type).Select(g => new { g.Key, Total = g.Sum(e => e.Amount) }).ToListAsync();
        decimal Sum(LedgerEntryType t) => sums.FirstOrDefault(s => s.Key == t)?.Total ?? 0m;
        // PlatformFeeAbsorbed is a reporting-only cost entry and does not move held funds.
        return Sum(LedgerEntryType.Collection)
            - (Sum(LedgerEntryType.Commission) + Sum(LedgerEntryType.CollectionFee) + Sum(LedgerEntryType.TransferFee)
               + Sum(LedgerEntryType.Payout) + Sum(LedgerEntryType.Refund));
    }

    public async Task<bool> ReconcilesAsync(Guid loadId) =>
        await db.LedgerEntries.AnyAsync(e => e.LoadId == loadId) && await HeldAsync(loadId) == 0m;
}

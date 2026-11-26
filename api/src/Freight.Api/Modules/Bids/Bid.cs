using Freight.Api.Shared;
using Freight.Api.Shared.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Freight.Api.Modules.Bids;

public enum BidStatus { Active, Withdrawn, Awarded, Lost }

public class Bid : Entity
{
    public Guid LoadId { get; set; }
    public Guid CarrierId { get; set; }
    public Guid PlacedByUserId { get; set; }
    public Guid DriverUserId { get; set; }
    public Guid TruckId { get; set; }
    public decimal Amount { get; set; }
    public string? Note { get; set; }
    public BidStatus Status { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    /// <summary>Concurrency token: an award and a bid edit/withdraw can't both win.</summary>
    public byte[] RowVersion { get; set; } = [];
}

public class BidConfig : IEntityTypeConfiguration<Bid>
{
    public void Configure(EntityTypeBuilder<Bid> b)
    {
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Note).HasMaxLength(500);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.RowVersion).IsRowVersion();
        // One active bid per carrier per load, enforced by the database too.
        b.HasIndex(x => new { x.LoadId, x.CarrierId }).IsUnique().HasFilter("[Status] = 'Active'");
        b.HasIndex(x => new { x.LoadId, x.Status });
        b.HasIndex(x => x.DriverUserId);
    }
}

public record FeeRates(decimal CommissionPercent, decimal CollectionFeePercent, decimal TransferFeePercent, decimal TransferFeeFlat)
{
    public static FeeRates From(PlatformSettings s) => new(s.CommissionPercent, s.CollectionFeePercent, s.TransferFeePercent, s.TransferFeeFlat);
}

public record PayoutBreakdown(decimal Bid, decimal Commission, decimal CollectionFee, decimal TransferFee, decimal Payout);

/// <summary>Splits a bid into platform commission, payment-gateway fees and the carrier's payout. All fees come out of the carrier's side.</summary>
public static class PayoutCalculator
{
    public static PayoutBreakdown Calculate(decimal bid, FeeRates rates)
    {
        if (bid <= 0) throw new DomainException("bid_invalid", "Enter a bid above zero.", StatusCodes.Status422UnprocessableEntity);
        static decimal R(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
        var commission = R(bid * rates.CommissionPercent / 100m);
        var collectionFee = R(bid * rates.CollectionFeePercent / 100m);
        var transferFee = R(bid * rates.TransferFeePercent / 100m) + rates.TransferFeeFlat;
        var payout = bid - commission - collectionFee - transferFee;
        if (payout <= 0)
            throw new DomainException("bid_too_low", "After fees you would receive nothing. Raise your bid.", StatusCodes.Status422UnprocessableEntity);
        return new PayoutBreakdown(bid, commission, collectionFee, transferFee, payout);
    }
}

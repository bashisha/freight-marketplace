using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NetTopologySuite.Geometries;

namespace Freight.Api.Modules.Loads;

public enum LoadStatus
{
    Draft, Open, AwardedPaymentPending, AwardedPaid, InTransit, Delivered, Completed, Cancelled, Expired, Disputed, Refunded,
}

public static class LoadStateMachine
{
    private static readonly Dictionary<LoadStatus, LoadStatus[]> Next = new()
    {
        [LoadStatus.Draft] = [LoadStatus.Open, LoadStatus.Cancelled],
        [LoadStatus.Open] = [LoadStatus.AwardedPaymentPending, LoadStatus.Cancelled, LoadStatus.Expired],
        [LoadStatus.AwardedPaymentPending] = [LoadStatus.AwardedPaid, LoadStatus.Open],
        [LoadStatus.AwardedPaid] = [LoadStatus.InTransit, LoadStatus.Disputed],
        [LoadStatus.InTransit] = [LoadStatus.Delivered, LoadStatus.Disputed],
        [LoadStatus.Delivered] = [LoadStatus.Completed, LoadStatus.Disputed],
        [LoadStatus.Disputed] = [LoadStatus.Completed, LoadStatus.Refunded],
    };

    public static bool CanTransition(LoadStatus from, LoadStatus to) => Next.TryGetValue(from, out var allowed) && allowed.Contains(to);
}

public class CargoType
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Active { get; set; } = true;
}

public class Load : Entity
{
    public Guid ShipperOrgId { get; set; }
    public Guid PostedByUserId { get; set; }
    public Point Pickup { get; set; } = null!;
    public string PickupLandmark { get; set; } = "";
    public Point Dropoff { get; set; } = null!;
    public string DropoffLandmark { get; set; } = "";
    public double DistanceKm { get; set; }
    public Guid CargoTypeId { get; set; }
    public CargoType? CargoType { get; set; }
    public string? CargoOther { get; set; }
    public decimal WeightTonnes { get; set; }
    public Guid RequiredTruckTypeId { get; set; }
    public Carriers.TruckType? RequiredTruckType { get; set; }
    public DateTimeOffset PickupWindowStart { get; set; }
    public DateTimeOffset PickupWindowEnd { get; set; }
    public decimal? TargetPrice { get; set; }
    public DateTimeOffset BidDeadline { get; set; }
    public string? Notes { get; set; }
    public List<string> PhotoKeys { get; set; } = [];
    public LoadStatus Status { get; set; }
    public Guid? AwardedBidId { get; set; }

    // Rates locked at award time so later settings changes don't alter an agreed deal.
    public decimal? LockedCommissionPercent { get; set; }
    public decimal? LockedCollectionFeePercent { get; set; }
    public decimal? LockedTransferFeePercent { get; set; }
    public decimal? LockedTransferFeeFlat { get; set; }

    public DateTimeOffset? AwardedAt { get; set; }
    public DateTimeOffset? PaidAt { get; set; }
    public DateTimeOffset? PickedUpAt { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }

    public byte[] RowVersion { get; set; } = [];

    public void TransitionTo(LoadStatus to, DateTimeOffset now)
    {
        if (!LoadStateMachine.CanTransition(Status, to))
            throw new DomainException("invalid_transition", $"This load is {Status} and can't become {to}.");
        Status = to;
        switch (to)
        {
            case LoadStatus.AwardedPaymentPending: AwardedAt = now; break;
            case LoadStatus.AwardedPaid: PaidAt = now; break;
            case LoadStatus.InTransit: PickedUpAt = now; break;
            case LoadStatus.Delivered: DeliveredAt = now; break;
            case LoadStatus.Completed: CompletedAt = now; break;
        }
    }
}

public class LoadEntitiesConfig : IEntityTypeConfiguration<Load>, IEntityTypeConfiguration<CargoType>
{
    public static readonly (Guid Id, string Code, string Name)[] SeedCargoTypes =
    [
        (Guid.Parse("7c000000-0000-4000-8000-000000000001"), "grain", "Grain"),
        (Guid.Parse("7c000000-0000-4000-8000-000000000002"), "cement", "Cement"),
        (Guid.Parse("7c000000-0000-4000-8000-000000000003"), "building_materials", "Building materials"),
        (Guid.Parse("7c000000-0000-4000-8000-000000000004"), "livestock", "Livestock"),
        (Guid.Parse("7c000000-0000-4000-8000-000000000005"), "fuel", "Fuel"),
        (Guid.Parse("7c000000-0000-4000-8000-000000000006"), "household_goods", "Household goods"),
        (Guid.Parse("7c000000-0000-4000-8000-000000000007"), "other", "Other"),
    ];

    public void Configure(EntityTypeBuilder<Load> b)
    {
        b.Property(x => x.Pickup).HasColumnType("geography");
        b.Property(x => x.Dropoff).HasColumnType("geography");
        b.Property(x => x.PickupLandmark).HasMaxLength(300);
        b.Property(x => x.DropoffLandmark).HasMaxLength(300);
        b.Property(x => x.CargoOther).HasMaxLength(120);
        b.Property(x => x.Notes).HasMaxLength(1000);
        b.Property(x => x.WeightTonnes).HasPrecision(8, 2);
        b.Property(x => x.TargetPrice).HasPrecision(18, 2);
        b.Property(x => x.LockedCommissionPercent).HasPrecision(5, 2);
        b.Property(x => x.LockedCollectionFeePercent).HasPrecision(5, 2);
        b.Property(x => x.LockedTransferFeePercent).HasPrecision(5, 2);
        b.Property(x => x.LockedTransferFeeFlat).HasPrecision(18, 2);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasIndex(x => new { x.Status, x.BidDeadline });
        b.HasIndex(x => x.ShipperOrgId);
        b.HasOne(x => x.CargoType).WithMany().HasForeignKey(x => x.CargoTypeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.RequiredTruckType).WithMany().HasForeignKey(x => x.RequiredTruckTypeId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<CargoType> b)
    {
        b.Property(x => x.Code).HasMaxLength(40);
        b.Property(x => x.Name).HasMaxLength(80);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasData(SeedCargoTypes.Select(c => new CargoType { Id = c.Id, Code = c.Code, Name = c.Name }));
    }
}

using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NetTopologySuite.Geometries;

namespace Freight.Api.Modules.Carriers;

public class Carrier : Entity
{
    public string Name { get; set; } = "";
    public bool IsCompany { get; set; }
    public Guid OwnerUserId { get; set; }
    /// <summary>Staff suspension: can't bid or be awarded. Awarded jobs continue.</summary>
    public bool IsSuspended { get; set; }
    public List<CarrierMember> Members { get; set; } = [];
    public List<Truck> Trucks { get; set; } = [];
}

/// <summary>A person in a carrier. One carrier per person in v1 (unique UserId).</summary>
public class CarrierMember : Entity
{
    public Guid CarrierId { get; set; }
    public Carrier? Carrier { get; set; }
    public Guid UserId { get; set; }
    public bool IsOwner { get; set; }
    public bool IsDriver { get; set; }
    /// <summary>Owners can always bid; for drivers this is the owner-granted permission.</summary>
    public bool CanBid { get; set; }
    public bool MayBid => IsOwner || CanBid;
}

public class TruckType
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Active { get; set; } = true;
}

public class Truck : Entity
{
    public Guid CarrierId { get; set; }
    public string PlateNumber { get; set; } = "";
    public Guid TruckTypeId { get; set; }
    public TruckType? TruckType { get; set; }
    public decimal CapacityTonnes { get; set; }
    /// <summary>Staff suspension: can't be used in bids or awards.</summary>
    public bool IsSuspended { get; set; }
    public Point? LastKnownLocation { get; set; }
    public DateTimeOffset? LastLocationAt { get; set; }
}

public class Invitation : Entity
{
    public Guid CarrierId { get; set; }
    public string Phone { get; set; } = "";
    public bool CanBid { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
}

public class CarrierEntitiesConfig :
    IEntityTypeConfiguration<Carrier>, IEntityTypeConfiguration<CarrierMember>, IEntityTypeConfiguration<TruckType>,
    IEntityTypeConfiguration<Truck>, IEntityTypeConfiguration<Invitation>
{
    public static readonly (Guid Id, string Code, string Name)[] SeedTruckTypes =
    [
        (Guid.Parse("7a000000-0000-4000-8000-000000000001"), "flatbed", "Flatbed"),
        (Guid.Parse("7a000000-0000-4000-8000-000000000002"), "box", "Box / covered"),
        (Guid.Parse("7a000000-0000-4000-8000-000000000003"), "tipper", "Tipper / dump"),
        (Guid.Parse("7a000000-0000-4000-8000-000000000004"), "tanker", "Tanker"),
        (Guid.Parse("7a000000-0000-4000-8000-000000000005"), "refrigerated", "Refrigerated"),
        (Guid.Parse("7a000000-0000-4000-8000-000000000006"), "livestock", "Livestock"),
    ];

    public void Configure(EntityTypeBuilder<Carrier> b)
    {
        b.Property(x => x.Name).HasMaxLength(120);
        b.HasMany(x => x.Members).WithOne(m => m.Carrier).HasForeignKey(m => m.CarrierId);
        b.HasMany(x => x.Trucks).WithOne().HasForeignKey(t => t.CarrierId);
    }

    public void Configure(EntityTypeBuilder<CarrierMember> b)
    {
        b.HasIndex(x => x.UserId).IsUnique();
        b.Ignore(x => x.MayBid);
    }

    public void Configure(EntityTypeBuilder<TruckType> b)
    {
        b.Property(x => x.Code).HasMaxLength(40);
        b.Property(x => x.Name).HasMaxLength(80);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasData(SeedTruckTypes.Select(t => new TruckType { Id = t.Id, Code = t.Code, Name = t.Name }));
    }

    public void Configure(EntityTypeBuilder<Truck> b)
    {
        b.Property(x => x.PlateNumber).HasMaxLength(20);
        b.HasIndex(x => x.PlateNumber).IsUnique();
        b.Property(x => x.CapacityTonnes).HasPrecision(8, 2);
        b.Property(x => x.LastKnownLocation).HasColumnType("geography");
    }

    public void Configure(EntityTypeBuilder<Invitation> b)
    {
        b.Property(x => x.Phone).HasMaxLength(16);
        b.HasIndex(x => x.Phone);
    }
}

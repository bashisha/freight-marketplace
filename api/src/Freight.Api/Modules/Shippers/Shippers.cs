using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Freight.Api.Modules.Shippers;

/// <summary>
/// The party that posts loads. An individual is an organisation of one; businesses can have more members later
/// (Phase 3), so loads and permissions hang off the organisation, not the user.
/// </summary>
public class ShipperOrg : Entity
{
    public string Name { get; set; } = "";
    public bool IsBusiness { get; set; }
}

public class ShipperMember : Entity
{
    public Guid ShipperOrgId { get; set; }
    public Guid UserId { get; set; }
}

public class ShipperEntitiesConfig : IEntityTypeConfiguration<ShipperOrg>, IEntityTypeConfiguration<ShipperMember>
{
    public void Configure(EntityTypeBuilder<ShipperOrg> b) => b.Property(x => x.Name).HasMaxLength(120);

    public void Configure(EntityTypeBuilder<ShipperMember> b)
    {
        b.HasIndex(x => new { x.ShipperOrgId, x.UserId }).IsUnique();
        b.HasIndex(x => x.UserId);
    }
}

public interface IShipperService
{
    /// <summary>The user's shipper organisation, created (as an individual) on first use.</summary>
    Task<Guid> GetOrCreateForUserAsync(Guid userId);
    Task<bool> IsMemberAsync(Guid shipperOrgId, Guid userId);
    Task<IReadOnlyList<Guid>> MemberUserIdsAsync(Guid shipperOrgId);
}

public class ShipperService(AppDbContext db) : IShipperService
{
    public async Task<Guid> GetOrCreateForUserAsync(Guid userId)
    {
        var existing = await db.ShipperMembers.Where(m => m.UserId == userId).Select(m => (Guid?)m.ShipperOrgId).FirstOrDefaultAsync();
        if (existing is { } id) return id;
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        var org = new ShipperOrg { Name = user.DisplayName ?? user.PhoneNumber ?? "Shipper" };
        db.ShipperOrgs.Add(org);
        db.ShipperMembers.Add(new ShipperMember { ShipperOrgId = org.Id, UserId = userId });
        await db.SaveChangesAsync();
        return org.Id;
    }

    public Task<bool> IsMemberAsync(Guid shipperOrgId, Guid userId) =>
        db.ShipperMembers.AnyAsync(m => m.ShipperOrgId == shipperOrgId && m.UserId == userId);

    public async Task<IReadOnlyList<Guid>> MemberUserIdsAsync(Guid shipperOrgId) =>
        await db.ShipperMembers.Where(m => m.ShipperOrgId == shipperOrgId).Select(m => m.UserId).ToListAsync();
}

using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Carriers;

public interface ICarrierService
{
    /// <summary>The caller's carrier membership (with Carrier loaded), or null.</summary>
    Task<CarrierMember?> MembershipAsync(Guid userId);
    /// <summary>The caller's membership; 404 if they're not in a carrier.</summary>
    Task<CarrierMember> RequireMemberAsync(Guid userId);
    /// <summary>The caller's membership; 404 if not in a carrier, 403 if not the owner.</summary>
    Task<CarrierMember> RequireOwnerAsync(Guid userId);
}

public class CarrierService(AppDbContext db) : ICarrierService
{
    public Task<CarrierMember?> MembershipAsync(Guid userId) =>
        db.CarrierMembers.Include(m => m.Carrier).SingleOrDefaultAsync(m => m.UserId == userId);

    public async Task<CarrierMember> RequireMemberAsync(Guid userId) =>
        await MembershipAsync(userId) ?? throw new NotFoundException("You're not part of a carrier yet.");

    public async Task<CarrierMember> RequireOwnerAsync(Guid userId)
    {
        var m = await RequireMemberAsync(userId);
        return m.IsOwner ? m : throw new ForbiddenException("Only the carrier owner can do this.");
    }

    public static string NormalizePlate(string plate) =>
        new string((plate ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
}

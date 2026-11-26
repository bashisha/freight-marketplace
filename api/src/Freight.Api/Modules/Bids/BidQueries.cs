using Freight.Api.Modules.Carriers;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Shippers;
using Freight.Api.Modules.Verification;
using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Bids;

public record BidTruckView(string Type, decimal CapacityTonnes, string Plate);
public record BidDriverView(Guid UserId, string? DisplayName, bool Verified, int CompletedLoads);
public record BidCarrierView(Guid Id, string Name, int CompletedLoads);
public record BidView(Guid BidId, decimal Amount, string? Note, BidTruckView Truck, BidDriverView Driver, BidCarrierView Carrier,
    DateTimeOffset CreatedAt, string Status);

public interface IBidQueries
{
    /// <summary>All live bids on the load, for its shipper. 404 for anyone else.</summary>
    Task<IReadOnlyList<BidView>> ForShipperAsync(Guid loadId, Guid userId, string? sort);
    /// <summary>The caller's carrier's latest non-withdrawn bid on the load, or null.</summary>
    Task<BidView?> MineAsync(Guid loadId, Guid userId);
}

public class BidQueries(AppDbContext db, IShipperService shippers, ICarrierService carriers, TimeProvider clock) : IBidQueries
{
    public async Task<IReadOnlyList<BidView>> ForShipperAsync(Guid loadId, Guid userId, string? sort)
    {
        var load = await db.Loads.AsNoTracking().SingleOrDefaultAsync(l => l.Id == loadId) ?? throw new NotFoundException();
        if (!await shippers.IsMemberAsync(load.ShipperOrgId, userId)) throw new NotFoundException();
        var bids = await Project(db.Bids.Where(b => b.LoadId == loadId && (b.Status == BidStatus.Active || b.Status == BidStatus.Awarded)));
        return sort?.ToLowerInvariant() switch
        {
            "completed" => bids.OrderByDescending(b => b.Driver.CompletedLoads).ThenBy(b => b.Amount).ToList(),
            _ => bids.OrderBy(b => b.Amount).ThenBy(b => b.CreatedAt).ToList(),
        };
    }

    public async Task<BidView?> MineAsync(Guid loadId, Guid userId)
    {
        var member = await carriers.MembershipAsync(userId);
        if (member is null) return null;
        var bids = await Project(db.Bids.Where(b => b.LoadId == loadId && b.CarrierId == member.CarrierId && b.Status != BidStatus.Withdrawn));
        return bids.OrderByDescending(b => b.CreatedAt).FirstOrDefault();
    }

    private async Task<List<BidView>> Project(IQueryable<Bid> bids)
    {
        var today = LocalDate.Today(clock);
        var completedLoads = db.Loads.Where(l => l.Status == LoadStatus.Completed);
        return await (from b in bids.AsNoTracking()
                      join t in db.Trucks on b.TruckId equals t.Id
                      join tt in db.TruckTypes on t.TruckTypeId equals tt.Id
                      join c in db.Carriers on b.CarrierId equals c.Id
                      join u in db.Users on b.DriverUserId equals u.Id
                      select new BidView(
                          b.Id, b.Amount, b.Note,
                          new BidTruckView(tt.Code, t.CapacityTonnes, t.PlateNumber),
                          new BidDriverView(u.Id, u.DisplayName,
                              db.Documents.Any(d => d.OwnerUserId == u.Id && d.Type == DocumentType.DriverLicense && d.Status == DocStatus.Approved && d.ExpiresOn >= today)
                              && db.Documents.Any(d => d.OwnerUserId == u.Id && d.Type == DocumentType.NationalId && d.Status == DocStatus.Approved),
                              completedLoads.Count(l => db.Bids.Any(x => x.Id == l.AwardedBidId && x.DriverUserId == u.Id))),
                          new BidCarrierView(c.Id, c.Name, completedLoads.Count(l => db.Bids.Any(x => x.Id == l.AwardedBidId && x.CarrierId == c.Id))),
                          b.CreatedAt, b.Status.ToString()))
            .ToListAsync();
    }
}

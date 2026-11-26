using Freight.Api.Modules.Carriers;
using Freight.Api.Modules.Loads;
using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Bids;

/// <summary>The carrier's own bids and jobs, for the mobile app's "My bids" screen.</summary>
public static class CarrierBidEndpoints
{
    private static readonly LoadStatus[] WonStatuses =
        [LoadStatus.AwardedPaid, LoadStatus.InTransit, LoadStatus.Delivered, LoadStatus.Disputed];

    public static IEndpointRouteBuilder MapCarrierBids(this IEndpointRouteBuilder app)
    {
        app.MapGet("/carriers/me/bids", async (string? status, ICurrentUser me, ICarrierService carriers, AppDbContext db) =>
        {
            var member = await carriers.MembershipAsync(me.UserId) ?? throw new ForbiddenException("Join or create a carrier first.");
            var query = from b in db.Bids.AsNoTracking()
                        join l in db.Loads on b.LoadId equals l.Id
                        join t in db.Trucks on b.TruckId equals t.Id
                        where b.CarrierId == member.CarrierId && b.Status != BidStatus.Withdrawn
                        select new { b, l, t };
            query = status?.ToLowerInvariant() switch
            {
                "active" => query.Where(x => x.b.Status == BidStatus.Active),
                "won" => query.Where(x => x.b.Status == BidStatus.Awarded && WonStatuses.Contains(x.l.Status)),
                "closed" => query.Where(x => x.b.Status == BidStatus.Lost || (x.b.Status == BidStatus.Awarded && !WonStatuses.Contains(x.l.Status))),
                _ => query,
            };
            return Results.Ok(await query.OrderByDescending(x => x.b.UpdatedAt).Take(100)
                .Select(x => new
                {
                    bidId = x.b.Id, loadId = x.l.Id, x.b.Amount, status = x.b.Status.ToString(), loadStatus = x.l.Status.ToString(),
                    x.l.PickupLandmark, x.l.DropoffLandmark, x.l.PickupWindowStart, x.l.BidDeadline, x.b.DriverUserId, truckPlate = x.t.PlateNumber,
                })
                .ToListAsync());
        }).RequireAuthorization();
        return app;
    }
}

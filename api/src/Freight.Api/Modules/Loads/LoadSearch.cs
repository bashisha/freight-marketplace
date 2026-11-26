using Freight.Api.Modules.Carriers;
using Freight.Api.Shared;
using Freight.Api.Shared.Settings;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Loads;

public record NearbyQuery(double? Lat, double? Lng, int? RadiusKm, Guid? TruckId, DateTimeOffset? PickupFrom, DateTimeOffset? PickupTo,
    string? Sort, int Page = 1, int PageSize = 20);

public record NearbyItem(Guid LoadId, double DistanceToPickupKm, string PickupLandmark, string DropoffLandmark, double DistanceKm,
    string Cargo, string? CargoOther, decimal WeightTonnes, string RequiredTruckType, DateTimeOffset PickupWindowStart,
    DateTimeOffset PickupWindowEnd, decimal? TargetPrice, DateTimeOffset BidDeadline, double PickupLat, double PickupLng)
{
    /// <summary>The caller's carrier's active bid on this load, if any (filled by the bids module).</summary>
    public decimal? MyBidAmount { get; set; }
}

public record NearbyResult(IReadOnlyList<NearbyItem> Items, DateTimeOffset LastUpdated);

/// <summary>Lets the bids module annotate search results with the caller's own bid without Loads depending on Bids.</summary>
public interface INearbyAnnotator
{
    Task AnnotateAsync(Guid carrierId, IReadOnlyList<NearbyItem> items);
}

public interface ILoadSearch
{
    Task<NearbyResult> NearbyAsync(Guid userId, NearbyQuery q);
}

public class LoadSearch(AppDbContext db, ICarrierService carriers, ISettingsService settings,
    IEnumerable<INearbyAnnotator> annotators, TimeProvider clock) : ILoadSearch
{
    public async Task<NearbyResult> NearbyAsync(Guid userId, NearbyQuery q)
    {
        var member = await carriers.MembershipAsync(userId) ?? throw new ForbiddenException("Join or create a carrier to find loads.");
        var s = await settings.GetAsync();
        var now = clock.GetUtcNow();

        Truck? truck = null;
        if (q.TruckId is { } truckId)
            truck = await db.Trucks.AsNoTracking().SingleOrDefaultAsync(t => t.Id == truckId && t.CarrierId == member.CarrierId)
                    ?? throw new NotFoundException();

        var origin = q is { Lat: { } lat, Lng: { } lng }
            ? Geo.ToPoint(lat, lng)
            : truck?.LastKnownLocation
              ?? throw new DomainException("no_location", "Share your location or pick a place on the map.", StatusCodes.Status400BadRequest);

        var radiusKm = Math.Clamp(q.RadiusKm ?? s.DefaultRadiusKm, s.MinRadiusKm, s.MaxRadiusKm);
        var radiusMeters = radiusKm * 1000.0;

        var query = db.Loads.AsNoTracking()
            .Where(l => l.Status == LoadStatus.Open && l.BidDeadline > now && l.Pickup.IsWithinDistance(origin, radiusMeters));
        if (truck is not null)
            query = query.Where(l => l.RequiredTruckTypeId == truck.TruckTypeId && l.WeightTonnes <= truck.CapacityTonnes);
        if (q.PickupFrom is { } from) query = query.Where(l => l.PickupWindowEnd >= from);
        if (q.PickupTo is { } to) query = query.Where(l => l.PickupWindowStart <= to);

        query = q.Sort?.ToLowerInvariant() switch
        {
            "pickup" => query.OrderBy(l => l.PickupWindowStart),
            "price" => query.OrderBy(l => l.TargetPrice == null).ThenByDescending(l => l.TargetPrice),
            _ => query.OrderBy(l => l.Pickup.Distance(origin)),
        };

        var pageSize = Math.Clamp(q.PageSize, 1, 50);
        var page = Math.Max(q.Page, 1);
        var rows = await query.Skip((page - 1) * pageSize).Take(pageSize)
            .Select(l => new
            {
                l.Id, Meters = l.Pickup.Distance(origin), l.PickupLandmark, l.DropoffLandmark, l.DistanceKm,
                Cargo = l.CargoType!.Code, l.CargoOther, l.WeightTonnes, TruckType = l.RequiredTruckType!.Code,
                l.PickupWindowStart, l.PickupWindowEnd, l.TargetPrice, l.BidDeadline, l.Pickup,
            })
            .ToListAsync();

        var items = rows.Select(r => new NearbyItem(r.Id, Math.Round(r.Meters / 1000.0, 1), r.PickupLandmark, r.DropoffLandmark, r.DistanceKm,
            r.Cargo, r.CargoOther, r.WeightTonnes, r.TruckType, r.PickupWindowStart, r.PickupWindowEnd, r.TargetPrice, r.BidDeadline,
            r.Pickup.Lat(), r.Pickup.Lng())).ToList();
        foreach (var a in annotators) await a.AnnotateAsync(member.CarrierId, items);
        return new NearbyResult(items, now);
    }
}

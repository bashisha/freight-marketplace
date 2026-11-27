using Freight.Api.Modules.Carriers;
using Freight.Api.Modules.Shippers;
using Freight.Api.Shared;
using Freight.Api.Shared.Files;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Loads;

public record PostLoadRequest(
    double PickupLat, double PickupLng, string PickupLandmark,
    double DropoffLat, double DropoffLng, string DropoffLandmark,
    string CargoTypeCode, string? CargoOther, decimal WeightTonnes, string RequiredTruckTypeCode,
    DateTimeOffset PickupWindowStart, DateTimeOffset PickupWindowEnd,
    decimal? TargetPrice, DateTimeOffset BidDeadline, string? Notes, bool Publish = true);

public record UpdateLoadRequest(DateTimeOffset? BidDeadline, decimal? TargetPrice, string? Notes, bool? Publish);

public interface ILoadService
{
    Task<Guid> PostAsync(Guid userId, PostLoadRequest req);
    Task UpdateAsync(Guid loadId, Guid userId, UpdateLoadRequest req);
    Task CancelAsync(Guid loadId, Guid userId);
    Task AddPhotoAsync(Guid loadId, Guid userId, IFormFile file);
    /// <summary>The load if the user is a member of its shipper organisation; otherwise 404.</summary>
    Task<Load> RequireShipperLoadAsync(Guid loadId, Guid userId, bool track = true);
    /// <summary>Whether the user may view the load (shipper, or any carrier member while it's open, or a carrier with a bid on it).</summary>
    Task<bool> CanViewAsync(Load load, Guid userId);
}

public class LoadService(AppDbContext db, IShipperService shippers, ICarrierService carriers, IFileStore files,
    IEnumerable<ILoadViewerRule> viewerRules, IEnumerable<ILoadCancelHook> cancelHooks,
    IEnumerable<ILoadPublishedHook> publishedHooks, TimeProvider clock) : ILoadService
{
    // Rough bounding box of Ethiopia; keeps obviously wrong pins (or swapped lat/lng) out.
    private const double MinLat = 3, MaxLat = 15, MinLng = 33, MaxLng = 48;

    private static DomainException Invalid(string code, string message) => new(code, message, StatusCodes.Status422UnprocessableEntity);

    public async Task<Guid> PostAsync(Guid userId, PostLoadRequest req)
    {
        if (await db.Users.AnyAsync(u => u.Id == userId && u.IsSuspended))
            throw new DomainException("user_suspended", "This account is suspended. Contact support.", StatusCodes.Status403Forbidden);
        var now = clock.GetUtcNow();
        var pickup = InEthiopia(req.PickupLat, req.PickupLng);
        var dropoff = InEthiopia(req.DropoffLat, req.DropoffLng);
        if (string.IsNullOrWhiteSpace(req.PickupLandmark) || string.IsNullOrWhiteSpace(req.DropoffLandmark))
            throw Invalid("landmark_required", "Describe a landmark for both pickup and drop-off.");
        if (req.WeightTonnes is <= 0 or > 100) throw Invalid("weight_invalid", "Weight must be between 0 and 100 tonnes.");
        if (req.TargetPrice is <= 0) throw Invalid("target_price_invalid", "Target price must be more than zero.");
        if (req.PickupWindowEnd <= req.PickupWindowStart) throw Invalid("pickup_window_invalid", "The pickup window must end after it starts.");
        ValidateDeadline(req.BidDeadline, req.PickupWindowStart, now);

        var cargo = await db.CargoTypes.SingleOrDefaultAsync(c => c.Code == req.CargoTypeCode && c.Active)
                    ?? throw Invalid("cargo_type_invalid", "Unknown cargo type.");
        if (cargo.Code == "other" && string.IsNullOrWhiteSpace(req.CargoOther))
            throw Invalid("cargo_other_required", "Say what the cargo is.");
        var truckType = await db.TruckTypes.SingleOrDefaultAsync(t => t.Code == req.RequiredTruckTypeCode && t.Active)
                        ?? throw Invalid("truck_type_invalid", "Unknown truck type.");

        var load = new Load
        {
            ShipperOrgId = await shippers.GetOrCreateForUserAsync(userId),
            PostedByUserId = userId,
            Pickup = pickup, PickupLandmark = req.PickupLandmark.Trim(),
            Dropoff = dropoff, DropoffLandmark = req.DropoffLandmark.Trim(),
            DistanceKm = Math.Round(Geo.DistanceKm(pickup, dropoff), 1),
            CargoTypeId = cargo.Id, CargoOther = req.CargoOther?.Trim(),
            WeightTonnes = req.WeightTonnes, RequiredTruckTypeId = truckType.Id,
            PickupWindowStart = req.PickupWindowStart, PickupWindowEnd = req.PickupWindowEnd,
            TargetPrice = req.TargetPrice, BidDeadline = req.BidDeadline, Notes = req.Notes?.Trim(),
            Status = req.Publish ? LoadStatus.Open : LoadStatus.Draft,
        };
        db.Loads.Add(load);
        await db.SaveChangesAsync();
        if (load.Status == LoadStatus.Open) await PublishedAsync(load);
        return load.Id;
    }

    public async Task UpdateAsync(Guid loadId, Guid userId, UpdateLoadRequest req)
    {
        var load = await RequireShipperLoadAsync(loadId, userId);
        if (load.Status is not (LoadStatus.Draft or LoadStatus.Open))
            throw new DomainException("load_not_editable", "This load can no longer be edited.");
        var now = clock.GetUtcNow();
        if (req.BidDeadline is { } deadline)
        {
            ValidateDeadline(deadline, load.PickupWindowStart, now);
            load.BidDeadline = deadline;
        }
        if (req.TargetPrice is { } price)
        {
            if (price <= 0) throw Invalid("target_price_invalid", "Target price must be more than zero.");
            load.TargetPrice = price;
        }
        if (req.Notes is not null) load.Notes = req.Notes.Trim();
        var publishing = req.Publish == true && load.Status == LoadStatus.Draft;
        if (publishing)
        {
            ValidateDeadline(load.BidDeadline, load.PickupWindowStart, now);
            load.TransitionTo(LoadStatus.Open, now);
        }
        await db.SaveChangesAsync();
        if (publishing) await PublishedAsync(load);
    }

    public async Task CancelAsync(Guid loadId, Guid userId)
    {
        var load = await RequireShipperLoadAsync(loadId, userId);
        if (load.Status is not (LoadStatus.Draft or LoadStatus.Open))
            throw new DomainException("load_not_cancellable", "Only loads that haven't been awarded can be cancelled here. Open a dispute instead.");
        load.TransitionTo(LoadStatus.Cancelled, clock.GetUtcNow());
        await db.SaveChangesAsync();
        foreach (var hook in cancelHooks) await hook.OnCancelledAsync(load);
    }

    private async Task PublishedAsync(Load load)
    {
        foreach (var hook in publishedHooks) await hook.OnPublishedAsync(load);
    }

    public async Task AddPhotoAsync(Guid loadId, Guid userId, IFormFile file)
    {
        var load = await RequireShipperLoadAsync(loadId, userId);
        if (load.Status is not (LoadStatus.Draft or LoadStatus.Open))
            throw new DomainException("load_not_editable", "This load can no longer be edited.");
        FileRules.Validate(file, FileRules.PhotoTypes);
        if (load.PhotoKeys.Count >= 10) throw Invalid("too_many_photos", "A load can have up to 10 photos.");
        await using var stream = file.OpenReadStream();
        load.PhotoKeys.Add(await files.SaveAsync(stream, file.ContentType, $"loads/{load.Id:N}"));
        await db.SaveChangesAsync();
    }

    public async Task<Load> RequireShipperLoadAsync(Guid loadId, Guid userId, bool track = true)
    {
        var query = track ? db.Loads : db.Loads.AsNoTracking();
        var load = await query.SingleOrDefaultAsync(l => l.Id == loadId) ?? throw new NotFoundException();
        return await shippers.IsMemberAsync(load.ShipperOrgId, userId) ? load : throw new NotFoundException();
    }

    public async Task<bool> CanViewAsync(Load load, Guid userId)
    {
        if (await shippers.IsMemberAsync(load.ShipperOrgId, userId)) return true;
        var member = await carriers.MembershipAsync(userId);
        if (member is null) return false;
        if (load.Status == LoadStatus.Open) return true;
        foreach (var rule in viewerRules)
            if (await rule.CarrierCanViewAsync(load, member.CarrierId)) return true;
        return false;
    }

    private static NetTopologySuite.Geometries.Point InEthiopia(double lat, double lng)
    {
        if (lat is < MinLat or > MaxLat || lng is < MinLng or > MaxLng)
            throw Invalid("location_outside_ethiopia", "Pickup and drop-off must be in Ethiopia.");
        return Geo.ToPoint(lat, lng);
    }

    private static void ValidateDeadline(DateTimeOffset deadline, DateTimeOffset pickupStart, DateTimeOffset now)
    {
        if (deadline <= now) throw Invalid("deadline_invalid", "The bidding deadline must be in the future.");
        if (deadline > pickupStart) throw Invalid("deadline_invalid", "Bidding must close before the pickup window starts.");
    }
}

/// <summary>Lets other modules (bids, payments) widen who may view a non-open load, without Loads knowing about them.</summary>
public interface ILoadViewerRule
{
    Task<bool> CarrierCanViewAsync(Load load, Guid carrierId);
}

/// <summary>Things to do after a load is cancelled (e.g. tell bidders).</summary>
public interface ILoadCancelHook
{
    Task OnCancelledAsync(Load load);
}

/// <summary>Things to do when a load opens for bidding (e.g. tell nearby carriers).</summary>
public interface ILoadPublishedHook
{
    Task OnPublishedAsync(Load load);
}

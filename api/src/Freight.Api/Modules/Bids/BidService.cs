using Freight.Api.Modules.Carriers;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Notifications;
using Freight.Api.Modules.Shippers;
using Freight.Api.Modules.Verification;
using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Bids;

public record PlaceBidRequest(decimal Amount, Guid TruckId, Guid DriverUserId, string? Note);

public interface IBidService
{
    /// <summary>Creates the carrier's bid, or updates its active one. Returns (bidId, created).</summary>
    Task<(Guid BidId, bool Created)> PlaceOrUpdateAsync(Guid loadId, Guid userId, PlaceBidRequest req);
    Task WithdrawAsync(Guid loadId, Guid userId);
}

public class BidService(AppDbContext db, ICarrierService carriers, IEligibilityService eligibility, IShipperService shippers,
    INotifier notifier, Shared.Settings.ISettingsService settings, TimeProvider clock) : IBidService
{
    public static DomainException Closed() => new("bidding_closed", "Bidding on this load has closed.");

    public async Task<(Guid BidId, bool Created)> PlaceOrUpdateAsync(Guid loadId, Guid userId, PlaceBidRequest req)
    {
        var member = await carriers.MembershipAsync(userId) ?? throw new ForbiddenException("Join or create a carrier to bid.");
        var load = await db.Loads.AsNoTracking().SingleOrDefaultAsync(l => l.Id == loadId) ?? throw new NotFoundException();
        if (load.Status is LoadStatus.Draft) throw new NotFoundException();
        EnsureOpen(load);
        if (req.Note?.Length > 500) throw new DomainException("note_too_long", "Keep the note under 500 characters.", StatusCodes.Status422UnprocessableEntity);
        PayoutCalculator.Calculate(req.Amount, FeeRates.From(await settings.GetAsync())); // rejects zero / too-low bids

        var check = await eligibility.CheckAsync(userId, req.DriverUserId, req.TruckId, load.RequiredTruckTypeId, load.WeightTonnes);
        if (!check.Ok)
            throw new DomainException("not_eligible", "You can't bid on this load yet.") { Details = new { reasons = check.Reasons } };

        var now = clock.GetUtcNow();
        var bid = await db.Bids.SingleOrDefaultAsync(b => b.LoadId == loadId && b.CarrierId == member.CarrierId && b.Status == BidStatus.Active);
        var created = bid is null;
        if (bid is null)
        {
            bid = new Bid { LoadId = loadId, CarrierId = member.CarrierId, Status = BidStatus.Active };
            db.Bids.Add(bid);
        }
        bid.PlacedByUserId = userId;
        bid.DriverUserId = req.DriverUserId;
        bid.TruckId = req.TruckId;
        bid.Amount = req.Amount;
        bid.Note = req.Note?.Trim();
        bid.UpdatedAt = now;
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // The load was awarded (or the bid changed) between our read and this write.
            throw Closed();
        }
        catch (DbUpdateException)
        {
            // Two people from the same carrier bidding at once: the unique index keeps one active bid.
            throw new DomainException("bid_conflict", "Someone in your carrier just bid on this load. Refresh and try again.");
        }

        if (created)
            foreach (var shipperUser in await shippers.MemberUserIdsAsync(load.ShipperOrgId))
                await notifier.NotifyAsync(shipperUser, NotificationType.NewBid, new Dictionary<string, string> { ["loadId"] = loadId.ToString() });
        return (bid.Id, created);
    }

    public async Task WithdrawAsync(Guid loadId, Guid userId)
    {
        var member = await carriers.MembershipAsync(userId) ?? throw new NotFoundException();
        var load = await db.Loads.AsNoTracking().SingleOrDefaultAsync(l => l.Id == loadId) ?? throw new NotFoundException();
        var bid = await db.Bids.SingleOrDefaultAsync(b => b.LoadId == loadId && b.CarrierId == member.CarrierId && b.Status == BidStatus.Active);
        if (bid is null)
        {
            if (await db.Bids.AnyAsync(b => b.LoadId == loadId && b.CarrierId == member.CarrierId)) throw Closed();
            throw new NotFoundException();
        }
        if (!member.MayBid) throw new ForbiddenException("Only the owner or drivers allowed to bid can withdraw bids.");
        EnsureOpen(load);
        bid.Status = BidStatus.Withdrawn;
        bid.UpdatedAt = clock.GetUtcNow();
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw Closed();
        }
    }

    private void EnsureOpen(Load load)
    {
        if (load.Status != LoadStatus.Open || clock.GetUtcNow() >= load.BidDeadline) throw Closed();
    }
}

/// <summary>Carriers that bid on a load keep seeing it after it leaves Open; cancelling a load closes its bids.</summary>
public class BidLoadHooks(AppDbContext db, INotifier notifier, TimeProvider clock) : ILoadViewerRule, ILoadCancelHook, INearbyAnnotator
{
    public Task<bool> CarrierCanViewAsync(Load load, Guid carrierId) =>
        db.Bids.AnyAsync(b => b.LoadId == load.Id && b.CarrierId == carrierId);

    public async Task OnCancelledAsync(Load load)
    {
        var bids = await db.Bids.Where(b => b.LoadId == load.Id && b.Status == BidStatus.Active).ToListAsync();
        foreach (var bid in bids)
        {
            bid.Status = BidStatus.Lost;
            bid.UpdatedAt = clock.GetUtcNow();
        }
        await db.SaveChangesAsync();
        await NotifyClosedAsync(notifier, bids, load.Id);
    }

    /// <summary>Tells each bidder (placer and named driver) that the load is closed, without saying who won or at what price.</summary>
    public static async Task NotifyClosedAsync(INotifier notifier, IEnumerable<Bid> bids, Guid loadId)
    {
        var users = bids.SelectMany(b => new[] { b.PlacedByUserId, b.DriverUserId }).Distinct();
        foreach (var user in users)
            await notifier.NotifyAsync(user, NotificationType.LoadClosed, new Dictionary<string, string> { ["loadId"] = loadId.ToString() });
    }

    public async Task AnnotateAsync(Guid carrierId, IReadOnlyList<NearbyItem> items)
    {
        var ids = items.Select(i => i.LoadId).ToList();
        var mine = await db.Bids.AsNoTracking()
            .Where(b => b.CarrierId == carrierId && b.Status == BidStatus.Active && ids.Contains(b.LoadId))
            .ToDictionaryAsync(b => b.LoadId, b => b.Amount);
        foreach (var item in items)
            if (mine.TryGetValue(item.LoadId, out var amount)) item.MyBidAmount = amount;
    }
}

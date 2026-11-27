using Freight.Api.Modules.Accounts;
using Freight.Api.Modules.Bids;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Notifications;
using Freight.Api.Shared;
using Freight.Api.Shared.Audit;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Admin;

/// <summary>
/// Owner decisions: suspending a person stops new work (bids, being named driver, invitations, posting loads) but
/// leaves awarded jobs alone; lock-out is the separate fraud action; suspending a carrier or truck withdraws its open
/// bids and tells each shipper, without a reason. All Admin only, audited, and the affected person gets an SMS.
/// </summary>
public static class AdminSuspensionEndpoints
{
    private static readonly LoadStatus[] ActiveJobStatuses =
        [LoadStatus.AwardedPaymentPending, LoadStatus.AwardedPaid, LoadStatus.InTransit, LoadStatus.Delivered, LoadStatus.Disputed];

    public static RouteGroupBuilder MapAdminSuspensions(this RouteGroupBuilder admin)
    {
        var g = admin.MapGroup("").RequireAuthorization(StaffAuthEndpoints.AdminPolicy);

        g.MapPost("/users/{id:guid}/suspend", async (Guid id, ReasonRequest req, ICurrentUser me, AppDbContext db, INotifier notifier, IAuditLog audit) =>
        {
            RequireReason(req);
            var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id) ?? throw new NotFoundException();
            user.IsSuspended = true;
            await db.SaveChangesAsync();
            await audit.RecordAsync(me.UserId, "user.suspend", "User", id, new { req.Reason });
            await notifier.NotifyAsync(id, NotificationType.AccountSuspended, new Dictionary<string, string>());
            return Results.NoContent();
        });

        g.MapPost("/users/{id:guid}/unsuspend", async (Guid id, ICurrentUser me, AppDbContext db, IAuditLog audit) =>
        {
            var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id) ?? throw new NotFoundException();
            user.IsSuspended = false;
            await db.SaveChangesAsync();
            await audit.RecordAsync(me.UserId, "user.unsuspend", "User", id);
            return Results.NoContent();
        });

        g.MapPost("/users/{id:guid}/lock-out", async (Guid id, ReasonRequest req, ICurrentUser me, AppDbContext db, ITokenService tokens, IAuditLog audit) =>
        {
            RequireReason(req);
            var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id) ?? throw new NotFoundException();
            user.AccessBlocked = true;
            await db.SaveChangesAsync();
            await tokens.RevokeAllForUserAsync(id);
            await audit.RecordAsync(me.UserId, "user.lock_out", "User", id, new { req.Reason });
            return Results.NoContent();
        });

        g.MapPost("/users/{id:guid}/unlock", async (Guid id, ICurrentUser me, AppDbContext db, IAuditLog audit) =>
        {
            var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id) ?? throw new NotFoundException();
            user.AccessBlocked = false;
            await db.SaveChangesAsync();
            await audit.RecordAsync(me.UserId, "user.unlock", "User", id);
            return Results.NoContent();
        });

        g.MapGet("/users/{id:guid}/active-jobs", async (Guid id, AppDbContext db) =>
        {
            var carrierIds = await db.CarrierMembers.Where(m => m.UserId == id).Select(m => m.CarrierId).ToListAsync();
            var ownedCarrierIds = await db.Carriers.Where(c => c.OwnerUserId == id).Select(c => c.Id).ToListAsync();
            var shipperOrgIds = await db.ShipperMembers.Where(m => m.UserId == id).Select(m => m.ShipperOrgId).ToListAsync();
            var rows = await (from l in db.Loads.AsNoTracking()
                              join b in db.Bids on l.AwardedBidId equals b.Id into bs
                              from b in bs.DefaultIfEmpty()
                              where ActiveJobStatuses.Contains(l.Status)
                                    && (shipperOrgIds.Contains(l.ShipperOrgId) || (b != null && (b.DriverUserId == id || carrierIds.Contains(b.CarrierId))))
                              orderby l.CreatedAt
                              select new { l.Id, l.Status, l.PickupLandmark, l.DropoffLandmark, l.ShipperOrgId, DriverUserId = (Guid?)b.DriverUserId, CarrierId = (Guid?)b.CarrierId })
                .ToListAsync();
            return Results.Ok(rows.Select(r => new
            {
                loadId = r.Id, status = r.Status.ToString(), r.PickupLandmark, r.DropoffLandmark,
                role = shipperOrgIds.Contains(r.ShipperOrgId) ? "shipper"
                     : r.DriverUserId == id ? "driver"
                     : r.CarrierId is { } c && ownedCarrierIds.Contains(c) ? "owner" : "member",
            }));
        });

        g.MapPost("/carriers/{id:guid}/suspend", async (Guid id, ReasonRequest req, ICurrentUser me, AppDbContext db, INotifier notifier,
            IShipperWithdrawalNotice notice, IAuditLog audit, TimeProvider clock) =>
        {
            RequireReason(req);
            var carrier = await db.Carriers.SingleOrDefaultAsync(c => c.Id == id) ?? throw new NotFoundException();
            carrier.IsSuspended = true;
            await db.SaveChangesAsync();
            var withdrawn = await notice.WithdrawOpenBidsAsync(db.Bids.Where(b => b.CarrierId == id), clock.GetUtcNow());
            await audit.RecordAsync(me.UserId, "carrier.suspend", "Carrier", id, new { req.Reason, withdrawn });
            await notifier.NotifyAsync(carrier.OwnerUserId, NotificationType.AccountSuspended, new Dictionary<string, string>());
            return Results.Ok(new { withdrawnBids = withdrawn });
        });

        g.MapPost("/carriers/{id:guid}/unsuspend", async (Guid id, ICurrentUser me, AppDbContext db, IAuditLog audit) =>
        {
            var carrier = await db.Carriers.SingleOrDefaultAsync(c => c.Id == id) ?? throw new NotFoundException();
            carrier.IsSuspended = false;
            await db.SaveChangesAsync();
            await audit.RecordAsync(me.UserId, "carrier.unsuspend", "Carrier", id);
            return Results.NoContent();
        });

        g.MapPost("/trucks/{id:guid}/suspend", async (Guid id, ReasonRequest req, ICurrentUser me, AppDbContext db, INotifier notifier,
            IShipperWithdrawalNotice notice, IAuditLog audit, TimeProvider clock) =>
        {
            RequireReason(req);
            var truck = await db.Trucks.SingleOrDefaultAsync(t => t.Id == id) ?? throw new NotFoundException();
            truck.IsSuspended = true;
            await db.SaveChangesAsync();
            var withdrawn = await notice.WithdrawOpenBidsAsync(db.Bids.Where(b => b.TruckId == id), clock.GetUtcNow());
            await audit.RecordAsync(me.UserId, "truck.suspend", "Truck", id, new { req.Reason, withdrawn });
            var ownerId = await db.Carriers.Where(c => c.Id == truck.CarrierId).Select(c => c.OwnerUserId).SingleAsync();
            await notifier.NotifyAsync(ownerId, NotificationType.AccountSuspended, new Dictionary<string, string>());
            return Results.Ok(new { withdrawnBids = withdrawn });
        });

        g.MapPost("/trucks/{id:guid}/unsuspend", async (Guid id, ICurrentUser me, AppDbContext db, IAuditLog audit) =>
        {
            var truck = await db.Trucks.SingleOrDefaultAsync(t => t.Id == id) ?? throw new NotFoundException();
            truck.IsSuspended = false;
            await db.SaveChangesAsync();
            await audit.RecordAsync(me.UserId, "truck.unsuspend", "Truck", id);
            return Results.NoContent();
        });

        return admin;
    }

    private static void RequireReason(ReasonRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Reason))
            throw new DomainException("reason_required", "Give a reason for the suspension.", StatusCodes.Status422UnprocessableEntity);
    }
}

/// <summary>Withdraws open bids (as if the carrier had withdrawn them) and tells each load's shipper, without a reason.</summary>
public interface IShipperWithdrawalNotice
{
    Task<int> WithdrawOpenBidsAsync(IQueryable<Bid> bids, DateTimeOffset now);
}

public class ShipperWithdrawalNotice(AppDbContext db, Shippers.IShipperService shippers, INotifier notifier) : IShipperWithdrawalNotice
{
    public async Task<int> WithdrawOpenBidsAsync(IQueryable<Bid> bids, DateTimeOffset now)
    {
        var open = await bids.Where(b => b.Status == BidStatus.Active).ToListAsync();
        foreach (var bid in open)
        {
            bid.Status = BidStatus.Withdrawn;
            bid.UpdatedAt = now;
        }
        await db.SaveChangesAsync();
        foreach (var loadId in open.Select(b => b.LoadId).Distinct())
        {
            var orgId = await db.Loads.Where(l => l.Id == loadId).Select(l => l.ShipperOrgId).SingleAsync();
            foreach (var userId in await shippers.MemberUserIdsAsync(orgId))
                await notifier.NotifyAsync(userId, NotificationType.BidWithdrawn, new Dictionary<string, string> { ["loadId"] = loadId.ToString() });
        }
        return open.Count;
    }
}

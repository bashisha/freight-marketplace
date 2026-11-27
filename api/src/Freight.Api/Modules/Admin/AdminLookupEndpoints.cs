using Freight.Api.Modules.Accounts;
using Freight.Api.Modules.Bids;
using Freight.Api.Modules.Delivery;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Payments;
using Freight.Api.Modules.Release;
using Freight.Api.Shared;
using Freight.Api.Shared.Audit;
using Freight.Api.Shared.Files;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Admin;

public record UpdateTypeRequest(string? Name, bool? IsRetired);

/// <summary>Dispute evidence, carrier/user look-ups and the truck/cargo type lists, for the admin web app.</summary>
public static class AdminLookupEndpoints
{
    private static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(5);

    public static RouteGroupBuilder MapAdminLookups(this RouteGroupBuilder admin)
    {
        admin.MapGet("/disputes/{id:guid}", async (Guid id, AppDbContext db) =>
        {
            var dispute = await db.Disputes.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id) ?? throw new NotFoundException();
            var load = await db.Loads.AsNoTracking().Include(l => l.CargoType).Include(l => l.RequiredTruckType).SingleAsync(l => l.Id == dispute.LoadId);
            var checkpoints = await db.DeliveryCheckpoints.AsNoTracking().Where(c => c.LoadId == load.Id).OrderBy(c => c.CreatedAt).ThenBy(c => c.Kind == CheckpointKind.Pickup ? 0 : 1)
                .Select(c => new { kind = c.Kind.ToString(), lat = c.Location.Y, lng = c.Location.X, c.CapturedAt, photoCount = c.PhotoKeys.Count })
                .ToListAsync();
            var dropoffMeters = await db.DeliveryCheckpoints.Where(c => c.LoadId == load.Id && c.Kind == CheckpointKind.Delivery)
                .Select(c => (double?)c.Location.Distance(load.Dropoff)).FirstOrDefaultAsync();

            var held = await db.PaymentAttempts.Where(a => a.LoadId == load.Id && a.Status == PaymentAttemptStatus.Paid).Select(a => (decimal?)a.Amount).SingleOrDefaultAsync() ?? 0m;
            var release = held > 0 && load.LockedCommissionPercent is not null
                ? PayoutCalculator.Calculate(held, ReleaseService.LockedRates(load)).Payout : 0m;

            var shipperId = await db.ShipperMembers.Where(m => m.ShipperOrgId == load.ShipperOrgId).OrderBy(m => m.CreatedAt).Select(m => m.UserId).FirstAsync();
            var bid = load.AwardedBidId is { } bidId ? await db.Bids.AsNoTracking().SingleAsync(b => b.Id == bidId) : null;
            var carrier = bid is null ? null : await db.Carriers.AsNoTracking().SingleAsync(c => c.Id == bid.CarrierId);
            var people = await db.Users.AsNoTracking()
                .Where(u => u.Id == shipperId || u.Id == dispute.OpenedByUserId || (carrier != null && u.Id == carrier.OwnerUserId) || (bid != null && u.Id == bid.DriverUserId))
                .Select(u => new { u.Id, name = u.DisplayName, phone = u.PhoneNumber }).ToListAsync();
            object? Person(Guid? userId) => people.FirstOrDefault(p => p.Id == userId);

            var timeline = new (DateTimeOffset? At, string Event)[]
                {
                    (load.CreatedAt, "Posted"), (load.AwardedAt, "Awarded"), (load.PaidAt, "Paid"), (load.PickedUpAt, "PickedUp"),
                    (load.DeliveredAt, "Delivered"), (dispute.CreatedAt, "DisputeOpened"), (dispute.ResolvedAt, "DisputeResolved"), (load.CompletedAt, "Completed"),
                }
                .Where(t => t.At is not null).OrderBy(t => t.At).Select(t => new { at = t.At, @event = t.Event });

            return Results.Ok(new
            {
                dispute = new
                {
                    dispute.Id, dispute.Reason, dispute.Description, status = dispute.Status.ToString(), outcome = dispute.Outcome?.ToString(),
                    statusBefore = dispute.StatusBefore.ToString(), dispute.ResolutionNote, dispute.CreatedAt, dispute.ResolvedAt,
                    photoCount = dispute.PhotoKeys.Count, openedBy = Person(dispute.OpenedByUserId),
                },
                load = LoadEndpoints.View(load),
                timeline,
                checkpoints,
                amounts = new { held, releaseToCarrier = release, refundToShipper = held },
                shipper = Person(shipperId),
                carrier = carrier is null ? null : new
                {
                    carrier.Id, carrier.Name,
                    ownerName = people.FirstOrDefault(p => p.Id == carrier.OwnerUserId)?.name,
                    ownerPhone = people.FirstOrDefault(p => p.Id == carrier.OwnerUserId)?.phone,
                    driverName = people.FirstOrDefault(p => p.Id == bid!.DriverUserId)?.name,
                    driverPhone = people.FirstOrDefault(p => p.Id == bid!.DriverUserId)?.phone,
                },
                dropoffDistanceKm = dropoffMeters / 1000.0,
            });
        });

        admin.MapGet("/disputes/{id:guid}/photos/{index:int}", async (Guid id, int index, HttpContext http, ICurrentUser me, AppDbContext db, IFileStore files, IAuditLog audit) =>
        {
            var keys = await db.Disputes.AsNoTracking().Where(d => d.Id == id).Select(d => d.PhotoKeys).SingleOrDefaultAsync() ?? throw new NotFoundException();
            if (index < 0 || index >= keys.Count) throw new NotFoundException();
            await audit.RecordAsync(me.UserId, "evidence.read", "Dispute", id, new { index });
            return Link(http, await files.GetReadUrlAsync(keys[index], LinkLifetime));
        });

        admin.MapGet("/loads/{id:guid}/checkpoints/{kind}/photos/{index:int}", async (Guid id, string kind, int index, HttpContext http, ICurrentUser me,
            AppDbContext db, IFileStore files, IAuditLog audit) =>
        {
            if (!Enum.TryParse<CheckpointKind>(kind, true, out var k)) throw new NotFoundException();
            var keys = await db.DeliveryCheckpoints.AsNoTracking().Where(c => c.LoadId == id && c.Kind == k).Select(c => c.PhotoKeys).FirstOrDefaultAsync()
                       ?? throw new NotFoundException();
            if (index < 0 || index >= keys.Count) throw new NotFoundException();
            await audit.RecordAsync(me.UserId, "evidence.read", nameof(Load), id, new { kind = k.ToString(), index });
            return Link(http, await files.GetReadUrlAsync(keys[index], LinkLifetime));
        });

        admin.MapGet("/carriers", async (string? query, int? page, int? pageSize, HttpContext http, AppDbContext db) =>
        {
            var q = (query ?? "").Trim();
            var carriers = db.Carriers.AsNoTracking();
            if (q.Length > 0)
                carriers = carriers.Where(c => c.Name.Contains(q)
                    || db.Users.Any(u => u.Id == c.OwnerUserId && u.PhoneNumber != null && u.PhoneNumber.Contains(q))
                    || db.Trucks.Any(t => t.CarrierId == c.Id && t.PlateNumber.Contains(q)));
            var rows = await (from c in carriers
                              join u in db.Users on c.OwnerUserId equals u.Id
                              orderby c.CreatedAt descending
                              select new
                              {
                                  c.Id, c.Name, c.IsCompany, c.IsSuspended, ownerName = u.DisplayName, ownerPhone = u.PhoneNumber,
                                  truckCount = db.Trucks.Count(t => t.CarrierId == c.Id), c.CreatedAt,
                              }).PageAsync(http, page, pageSize);
            return Results.Ok(rows);
        });

        admin.MapGet("/carriers/{id:guid}", async (Guid id, AppDbContext db) =>
        {
            var c = await db.Carriers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
            var members = await (from m in db.CarrierMembers.AsNoTracking()
                                 join u in db.Users on m.UserId equals u.Id
                                 where m.CarrierId == id
                                 orderby m.IsOwner descending, u.DisplayName
                                 select new { m.UserId, name = u.DisplayName, phone = u.PhoneNumber, m.IsOwner, m.IsDriver, m.CanBid, u.IsSuspended, u.AccessBlocked })
                .ToListAsync();
            var trucks = await db.Trucks.AsNoTracking().Where(t => t.CarrierId == id).OrderBy(t => t.PlateNumber)
                .Select(t => new { t.Id, t.PlateNumber, truckType = t.TruckType!.Name, t.CapacityTonnes, t.IsSuspended, t.LastLocationAt }).ToListAsync();
            var memberIds = members.Select(m => m.UserId).ToList();
            var documents = await db.Documents.AsNoTracking().Where(d => d.CarrierId == id || memberIds.Contains(d.OwnerUserId))
                .OrderByDescending(d => d.CreatedAt)
                .Select(d => new { d.Id, type = d.Type.ToString(), status = d.Status.ToString(), d.ExpiresOn, d.OwnerUserId, d.TruckId, d.RejectReason, d.CreatedAt })
                .ToListAsync();
            var payoutAccounts = await db.PayoutAccounts.AsNoTracking().Where(a => a.CarrierId == id).OrderByDescending(a => a.CreatedAt)
                .Select(a => new { a.Id, kind = a.Kind.ToString(), a.BankCode, a.AccountNumber, a.AccountName, status = a.Status.ToString(), a.ActiveFrom, a.CreatedAt })
                .ToListAsync();
            var recentBids = await db.Bids.AsNoTracking().Where(b => b.CarrierId == id).OrderByDescending(b => b.CreatedAt).Take(20)
                .Select(b => new { b.Id, b.LoadId, b.Amount, status = b.Status.ToString(), b.DriverUserId, b.TruckId, b.CreatedAt }).ToListAsync();
            var recentLoads = await (from l in db.Loads.AsNoTracking()
                                     join b in db.Bids on l.AwardedBidId equals b.Id
                                     where b.CarrierId == id
                                     orderby l.CreatedAt descending
                                     select new { l.Id, status = l.Status.ToString(), l.PickupLandmark, l.DropoffLandmark, b.Amount, l.CreatedAt })
                .Take(20).ToListAsync();
            return Results.Ok(new
            {
                c.Id, c.Name, c.IsCompany, c.IsSuspended, c.OwnerUserId, c.CreatedAt,
                members, trucks, documents, payoutAccounts, recentBids, recentLoads,
            });
        });

        admin.MapGet("/users/{id:guid}", async (Guid id, AppDbContext db) =>
        {
            var u = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
            var membership = await (from m in db.CarrierMembers.AsNoTracking()
                                    join c in db.Carriers on m.CarrierId equals c.Id
                                    where m.UserId == id
                                    select new { m.CarrierId, c.Name, m.IsOwner, m.IsDriver, m.CanBid }).SingleOrDefaultAsync();
            var orgIds = await db.ShipperMembers.Where(m => m.UserId == id).Select(m => m.ShipperOrgId).ToListAsync();
            var documents = await db.Documents.AsNoTracking().Where(d => d.OwnerUserId == id).OrderByDescending(d => d.CreatedAt)
                .Select(d => new { d.Id, type = d.Type.ToString(), status = d.Status.ToString(), d.ExpiresOn, d.TruckId, d.CreatedAt }).ToListAsync();
            var postedLoads = await db.Loads.AsNoTracking().Where(l => orgIds.Contains(l.ShipperOrgId)).OrderByDescending(l => l.CreatedAt).Take(20)
                .Select(l => new { l.Id, status = l.Status.ToString(), l.PickupLandmark, l.DropoffLandmark, l.CreatedAt }).ToListAsync();
            return Results.Ok(new
            {
                u.Id, phone = u.PhoneNumber, u.Email, name = u.DisplayName, u.IsSuspended, u.AccessBlocked, u.CreatedAt,
                carrierId = membership?.CarrierId, carrierName = membership?.Name, isOwner = membership?.IsOwner ?? false,
                isDriver = membership?.IsDriver ?? false, canBid = membership?.CanBid ?? false,
                documents, postedLoads,
            });
        });

        // Truck and cargo types: staff see retired ones too; retiring only hides a type from new loads and trucks.
        var types = admin.MapGroup("").RequireAuthorization(StaffAuthEndpoints.AdminPolicy);
        types.MapGet("/truck-types", async (AppDbContext db) => Results.Ok(await db.TruckTypes.AsNoTracking().OrderBy(t => t.Name)
            .Select(t => new { t.Id, t.Code, t.Name, isRetired = !t.Active }).ToListAsync()));
        types.MapGet("/cargo-types", async (AppDbContext db) => Results.Ok(await db.CargoTypes.AsNoTracking().OrderBy(t => t.Name)
            .Select(t => new { t.Id, t.Code, t.Name, isRetired = !t.Active }).ToListAsync()));
        types.MapPatch("/truck-types/{id:guid}", async (Guid id, UpdateTypeRequest req, ICurrentUser me, AppDbContext db, IAuditLog audit) =>
        {
            var t = await db.TruckTypes.SingleOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
            (t.Name, t.Active) = Apply(req, t.Name, t.Active);
            await db.SaveChangesAsync();
            await audit.RecordAsync(me.UserId, "truck_type.update", "TruckType", id, req);
            return Results.NoContent();
        });
        types.MapPatch("/cargo-types/{id:guid}", async (Guid id, UpdateTypeRequest req, ICurrentUser me, AppDbContext db, IAuditLog audit) =>
        {
            var t = await db.CargoTypes.SingleOrDefaultAsync(x => x.Id == id) ?? throw new NotFoundException();
            (t.Name, t.Active) = Apply(req, t.Name, t.Active);
            await db.SaveChangesAsync();
            await audit.RecordAsync(me.UserId, "cargo_type.update", "CargoType", id, req);
            return Results.NoContent();
        });

        return admin;
    }

    private static (string Name, bool Active) Apply(UpdateTypeRequest req, string name, bool active)
    {
        if (req.Name is not null && string.IsNullOrWhiteSpace(req.Name))
            throw new DomainException("name_required", "Enter a name.", StatusCodes.Status422UnprocessableEntity);
        return (req.Name?.Trim() ?? name, req.IsRetired is { } retired ? !retired : active);
    }

    private static IResult Link(HttpContext http, Uri url)
    {
        http.Response.Headers.CacheControl = "no-store";
        return Results.Ok(new { url = url.ToString() });
    }
}

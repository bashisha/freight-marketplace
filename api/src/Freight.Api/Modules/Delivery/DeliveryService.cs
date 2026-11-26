using System.Globalization;
using Freight.Api.Modules.Bids;
using Freight.Api.Modules.Carriers;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Notifications;
using Freight.Api.Modules.Release;
using Freight.Api.Modules.Shippers;
using Freight.Api.Shared;
using Freight.Api.Shared.Files;
using Freight.Api.Shared.Jobs;
using Freight.Api.Shared.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NetTopologySuite.Geometries;

namespace Freight.Api.Modules.Delivery
{
    public enum CheckpointKind { Pickup, Delivery }

    /// <summary>Where and when the driver picked up or delivered, with photos for delivery.</summary>
    public class DeliveryCheckpoint : Entity
    {
        public Guid LoadId { get; set; }
        public CheckpointKind Kind { get; set; }
        public Guid ByUserId { get; set; }
        public Point Location { get; set; } = null!;
        /// <summary>Device time the driver recorded it (may be earlier than receipt when sent after being offline).</summary>
        public DateTimeOffset CapturedAt { get; set; }
        public List<string> PhotoKeys { get; set; } = [];
    }

    public class DeliveryCheckpointConfig : IEntityTypeConfiguration<DeliveryCheckpoint>
    {
        public void Configure(EntityTypeBuilder<DeliveryCheckpoint> b)
        {
            b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            b.Property(x => x.Location).HasColumnType("geography");
            b.HasIndex(x => new { x.LoadId, x.Kind }).IsUnique();
        }
    }

    public record PickupRequest(double Lat, double Lng);

    public interface IDeliveryService
    {
        Task PickUpAsync(Guid loadId, Guid userId, PickupRequest req);
        Task DeliverAsync(Guid loadId, Guid userId, double lat, double lng, DateTimeOffset capturedAt, IReadOnlyList<IFormFile> photos);
    }

    public class DeliveryService(AppDbContext db, ICarrierService carriers, IShipperService shippers, IFileStore files,
        IJobScheduler jobs, ISettingsService settings, INotifier notifier, TimeProvider clock) : IDeliveryService
    {
        public static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(5);

        /// <summary>The load, if the user is the awarded bid's driver or its carrier's owner; otherwise 404.</summary>
        private async Task<(Load Load, Bid Bid)> RequireAwardedCarrierAsync(Guid loadId, Guid userId)
        {
            var load = await db.Loads.SingleOrDefaultAsync(l => l.Id == loadId) ?? throw new NotFoundException();
            if (load.AwardedBidId is null) throw new NotFoundException();
            var bid = await db.Bids.AsNoTracking().SingleAsync(b => b.Id == load.AwardedBidId);
            if (bid.DriverUserId == userId) return (load, bid);
            var member = await carriers.MembershipAsync(userId);
            return member is { IsOwner: true } && member.CarrierId == bid.CarrierId ? (load, bid) : throw new NotFoundException();
        }

        public async Task PickUpAsync(Guid loadId, Guid userId, PickupRequest req)
        {
            var (load, _) = await RequireAwardedCarrierAsync(loadId, userId);
            if (load.Status != LoadStatus.AwardedPaid)
                throw new DomainException("not_ready_for_pickup", "This load can't be picked up now.");
            var now = clock.GetUtcNow();
            load.TransitionTo(LoadStatus.InTransit, now);
            db.DeliveryCheckpoints.Add(new DeliveryCheckpoint
            {
                LoadId = loadId, Kind = CheckpointKind.Pickup, ByUserId = userId, Location = Geo.ToPoint(req.Lat, req.Lng), CapturedAt = now,
            });
            await SaveAsync();
            await NotifyShipperAsync(load, NotificationType.PickedUp);
        }

        public async Task DeliverAsync(Guid loadId, Guid userId, double lat, double lng, DateTimeOffset capturedAt, IReadOnlyList<IFormFile> photos)
        {
            var (load, _) = await RequireAwardedCarrierAsync(loadId, userId);
            if (load.Status != LoadStatus.InTransit)
                throw new DomainException("not_in_transit", "Mark the load as picked up first.");
            if (photos.Count == 0)
                throw new DomainException("photo_required", "Take at least one photo of the delivered cargo.", StatusCodes.Status422UnprocessableEntity);
            if (photos.Count > 5)
                throw new DomainException("too_many_photos", "Up to 5 photos.", StatusCodes.Status422UnprocessableEntity);
            foreach (var p in photos) FileRules.Validate(p, FileRules.PhotoTypes);
            var now = clock.GetUtcNow();
            if (capturedAt < load.PickedUpAt || capturedAt > now + MaxClockSkew)
                throw new DomainException("captured_at_invalid", "The delivery time must be after pickup and not in the future.", StatusCodes.Status422UnprocessableEntity);

            var checkpoint = new DeliveryCheckpoint
            {
                LoadId = loadId, Kind = CheckpointKind.Delivery, ByUserId = userId, Location = Geo.ToPoint(lat, lng), CapturedAt = capturedAt,
            };
            foreach (var photo in photos)
            {
                await using var stream = photo.OpenReadStream();
                checkpoint.PhotoKeys.Add(await files.SaveAsync(stream, photo.ContentType, $"delivery/{loadId:N}"));
            }
            // The auto-release clock starts when the server receives the proof, not when it was captured offline.
            load.TransitionTo(LoadStatus.Delivered, now);
            db.DeliveryCheckpoints.Add(checkpoint);
            await SaveAsync();

            var hours = (await settings.GetAsync()).AutoReleaseHours;
            jobs.Schedule<ReleaseJobs>(j => j.AutoReleaseAsync(loadId), TimeSpan.FromHours(hours));
            await NotifyShipperAsync(load, NotificationType.Delivered);
        }

        private async Task SaveAsync()
        {
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                throw new DomainException("load_changed", "This load just changed. Refresh and try again.");
            }
        }

        private async Task NotifyShipperAsync(Load load, NotificationType type)
        {
            foreach (var user in await shippers.MemberUserIdsAsync(load.ShipperOrgId))
                await notifier.NotifyAsync(user, type, new Dictionary<string, string> { ["loadId"] = load.Id.ToString() });
        }
    }

    public static class DeliveryEndpoints
    {
        public static IEndpointRouteBuilder MapDelivery(this IEndpointRouteBuilder app)
        {
            var g = app.MapGroup("/loads/{loadId:guid}").RequireAuthorization();

            g.MapPost("/pickup", async (Guid loadId, PickupRequest req, ICurrentUser me, IDeliveryService delivery) =>
            {
                await delivery.PickUpAsync(loadId, me.UserId, req);
                return Results.NoContent();
            });

            g.MapPost("/deliver", async (Guid loadId, HttpRequest request, ICurrentUser me, IDeliveryService delivery) =>
            {
                var form = await request.ReadFormAsync();
                static DomainException Bad(string field) => new("field_invalid", $"'{field}' is missing or invalid.", StatusCodes.Status422UnprocessableEntity);
                if (!double.TryParse(form["lat"], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)) throw Bad("lat");
                if (!double.TryParse(form["lng"], NumberStyles.Float, CultureInfo.InvariantCulture, out var lng)) throw Bad("lng");
                if (!DateTimeOffset.TryParse(form["capturedAt"], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var capturedAt)) throw Bad("capturedAt");
                await delivery.DeliverAsync(loadId, me.UserId, lat, lng, capturedAt, form.Files.GetFiles("photos"));
                return Results.NoContent();
            }).DisableAntiforgery();

            g.MapPost("/confirm-delivery", async (Guid loadId, ICurrentUser me, ILoadService loads, IReleaseService release) =>
            {
                var load = await loads.RequireShipperLoadAsync(loadId, me.UserId, track: false);
                if (load.Status != LoadStatus.Delivered && load.Status != LoadStatus.Completed)
                    throw new DomainException("not_delivered", "The driver hasn't marked this load delivered yet.");
                await release.ReleaseAsync(loadId, ReleaseTrigger.ShipperConfirmed, me.UserId);
                return Results.NoContent();
            });

            g.MapGet("/delivery", async (Guid loadId, ICurrentUser me, ILoadService loads, AppDbContext db, IFileStore files) =>
            {
                var load = await db.Loads.AsNoTracking().SingleOrDefaultAsync(l => l.Id == loadId) ?? throw new NotFoundException();
                var bid = load.AwardedBidId is { } bidId ? await db.Bids.AsNoTracking().SingleAsync(b => b.Id == bidId) : null;
                var isShipper = await db.ShipperMembers.AnyAsync(m => m.ShipperOrgId == load.ShipperOrgId && m.UserId == me.UserId);
                var isCarrier = bid is not null && await db.CarrierMembers.AnyAsync(m => m.CarrierId == bid.CarrierId && m.UserId == me.UserId);
                if (!isShipper && !isCarrier) throw new NotFoundException();

                var checkpoints = await db.DeliveryCheckpoints.AsNoTracking().Where(c => c.LoadId == loadId).ToListAsync();
                var result = new List<object>();
                foreach (var c in checkpoints.OrderBy(c => c.CapturedAt))
                {
                    var urls = new List<Uri>();
                    foreach (var key in c.PhotoKeys) urls.Add(await files.GetReadUrlAsync(key, TimeSpan.FromMinutes(10)));
                    result.Add(new { kind = c.Kind.ToString(), lat = c.Location.Lat(), lng = c.Location.Lng(), c.CapturedAt, receivedAt = c.CreatedAt, photoUrls = urls });
                }
                return Results.Ok(result);
            });

            return app;
        }
    }
}

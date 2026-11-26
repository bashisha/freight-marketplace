using Freight.Api.Modules.Shippers;
using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Loads;

public static class LoadEndpoints
{
    public static object View(Load l) => new
    {
        l.Id,
        status = l.Status.ToString(),
        pickupLat = l.Pickup.Lat(), pickupLng = l.Pickup.Lng(), l.PickupLandmark,
        dropoffLat = l.Dropoff.Lat(), dropoffLng = l.Dropoff.Lng(), l.DropoffLandmark,
        l.DistanceKm,
        cargoTypeCode = l.CargoType?.Code, l.CargoOther, l.WeightTonnes,
        requiredTruckTypeCode = l.RequiredTruckType?.Code,
        l.PickupWindowStart, l.PickupWindowEnd, l.TargetPrice, l.BidDeadline, l.Notes,
        photoCount = l.PhotoKeys.Count, l.AwardedBidId, l.CreatedAt,
    };

    public static IEndpointRouteBuilder MapLoads(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/loads").RequireAuthorization();

        g.MapPost("/", async (PostLoadRequest req, ICurrentUser me, ILoadService loads) =>
        {
            var id = await loads.PostAsync(me.UserId, req);
            return Results.Created($"/loads/{id}", new { id });
        });

        g.MapGet("/mine", async (ICurrentUser me, AppDbContext db) =>
        {
            var orgIds = db.ShipperMembers.Where(m => m.UserId == me.UserId).Select(m => m.ShipperOrgId);
            var list = await db.Loads.AsNoTracking().Include(l => l.CargoType).Include(l => l.RequiredTruckType)
                .Where(l => orgIds.Contains(l.ShipperOrgId)).OrderByDescending(l => l.CreatedAt).ToListAsync();
            return Results.Ok(list.Select(View));
        });

        g.MapGet("/nearby", async ([Microsoft.AspNetCore.Http.AsParameters] NearbyQuery q, ICurrentUser me, ILoadSearch search) =>
            Results.Ok(await search.NearbyAsync(me.UserId, q)));

        g.MapGet("/{id:guid}", async (Guid id, ICurrentUser me, ILoadService loads, AppDbContext db) =>
        {
            var load = await db.Loads.AsNoTracking().Include(l => l.CargoType).Include(l => l.RequiredTruckType)
                .SingleOrDefaultAsync(l => l.Id == id) ?? throw new NotFoundException();
            return await loads.CanViewAsync(load, me.UserId) ? Results.Ok(View(load)) : throw new NotFoundException();
        });

        g.MapPatch("/{id:guid}", async (Guid id, UpdateLoadRequest req, ICurrentUser me, ILoadService loads) =>
        {
            await loads.UpdateAsync(id, me.UserId, req);
            return Results.NoContent();
        });

        g.MapPost("/{id:guid}/cancel", async (Guid id, ICurrentUser me, ILoadService loads) =>
        {
            await loads.CancelAsync(id, me.UserId);
            return Results.NoContent();
        });

        g.MapPost("/{id:guid}/photos", async (Guid id, IFormFile? file, ICurrentUser me, ILoadService loads) =>
        {
            await loads.AddPhotoAsync(id, me.UserId, file!);
            return Results.Created($"/loads/{id}", null);
        }).DisableAntiforgery();

        app.MapGet("/cargo-types", async (AppDbContext db) =>
            await db.CargoTypes.Where(c => c.Active).OrderBy(c => c.Name).Select(c => new { c.Id, c.Code, c.Name }).ToListAsync());

        return app;
    }
}

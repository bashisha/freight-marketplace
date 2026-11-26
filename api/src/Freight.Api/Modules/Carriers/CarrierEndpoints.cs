using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Carriers;

public record CreateCarrierRequest(string Name, bool IsCompany, bool OwnerAlsoDrives);
public record AddTruckRequest(string PlateNumber, string TruckTypeCode, decimal CapacityTonnes);
public record InviteRequest(string Phone, bool CanBid);
public record UpdateMemberRequest(bool CanBid);
public record LocationRequest(double Lat, double Lng, Guid? TruckId);

public static class CarrierEndpoints
{
    public static IEndpointRouteBuilder MapCarriers(this IEndpointRouteBuilder app)
    {
        app.MapGet("/truck-types", async (AppDbContext db) =>
            await db.TruckTypes.Where(t => t.Active).OrderBy(t => t.Name)
                .Select(t => new { t.Id, t.Code, t.Name }).ToListAsync());

        var g = app.MapGroup("/carriers").RequireAuthorization();

        g.MapPost("/", async (CreateCarrierRequest req, ICurrentUser me, ICarrierService carriers, AppDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(req.Name))
                throw new DomainException("name_required", "Enter the carrier name.", StatusCodes.Status422UnprocessableEntity);
            if (await db.Users.AnyAsync(u => u.Id == me.UserId && u.IsSuspended))
                throw new DomainException("user_suspended", "This account is suspended. Contact support.", StatusCodes.Status403Forbidden);
            if (await carriers.MembershipAsync(me.UserId) is not null)
                throw new DomainException("already_member", "You already belong to a carrier.");
            var carrier = new Carrier { Name = req.Name.Trim(), IsCompany = req.IsCompany, OwnerUserId = me.UserId };
            carrier.Members.Add(new CarrierMember { UserId = me.UserId, IsOwner = true, IsDriver = req.OwnerAlsoDrives, CanBid = true });
            db.Carriers.Add(carrier);
            await db.SaveChangesAsync();
            return Results.Created($"/carriers/{carrier.Id}", new { id = carrier.Id });
        });

        g.MapGet("/me", async (ICurrentUser me, ICarrierService carriers, AppDbContext db) =>
        {
            var m = await carriers.RequireMemberAsync(me.UserId);
            var members = await (from cm in db.CarrierMembers
                                 join u in db.Users on cm.UserId equals u.Id
                                 where cm.CarrierId == m.CarrierId
                                 select new { cm.UserId, phone = u.PhoneNumber, u.DisplayName, cm.IsOwner, cm.IsDriver, cm.CanBid })
                .ToListAsync();
            var trucks = await db.Trucks.Where(t => t.CarrierId == m.CarrierId)
                .Select(t => new { t.Id, t.PlateNumber, truckTypeCode = t.TruckType!.Code, t.CapacityTonnes }).ToListAsync();
            return Results.Ok(new { id = m.CarrierId, m.Carrier!.Name, m.Carrier.IsCompany, members, trucks });
        });

        g.MapPost("/me/trucks", async (AddTruckRequest req, ICurrentUser me, ICarrierService carriers, AppDbContext db) =>
        {
            var owner = await carriers.RequireOwnerAsync(me.UserId);
            var plate = CarrierService.NormalizePlate(req.PlateNumber);
            if (plate.Length is < 3 or > 20)
                throw new DomainException("plate_invalid", "Enter the plate number.", StatusCodes.Status422UnprocessableEntity);
            if (req.CapacityTonnes is <= 0 or > 100)
                throw new DomainException("capacity_invalid", "Capacity must be between 0 and 100 tonnes.", StatusCodes.Status422UnprocessableEntity);
            var type = await db.TruckTypes.SingleOrDefaultAsync(t => t.Code == req.TruckTypeCode && t.Active)
                       ?? throw new DomainException("truck_type_invalid", "Unknown truck type.", StatusCodes.Status422UnprocessableEntity);
            if (await db.Trucks.AnyAsync(t => t.PlateNumber == plate))
                throw new DomainException("plate_taken", "A truck with this plate is already registered.");
            var truck = new Truck { CarrierId = owner.CarrierId, PlateNumber = plate, TruckTypeId = type.Id, CapacityTonnes = req.CapacityTonnes };
            db.Trucks.Add(truck);
            await db.SaveChangesAsync();
            return Results.Created($"/carriers/me/trucks/{truck.Id}", new { id = truck.Id });
        });

        g.MapGet("/me/trucks", async (ICurrentUser me, ICarrierService carriers, AppDbContext db) =>
        {
            var m = await carriers.RequireMemberAsync(me.UserId);
            return Results.Ok(await db.Trucks.Where(t => t.CarrierId == m.CarrierId)
                .Select(t => new { t.Id, t.PlateNumber, truckTypeCode = t.TruckType!.Code, t.CapacityTonnes, t.LastLocationAt }).ToListAsync());
        });

        g.MapPost("/me/invitations", async (InviteRequest req, ICurrentUser me, ICarrierService carriers, AppDbContext db, TimeProvider clock) =>
        {
            var owner = await carriers.RequireOwnerAsync(me.UserId);
            var phone = PhoneNumber.NormalizeOrThrow(req.Phone);
            var inv = new Invitation { CarrierId = owner.CarrierId, Phone = phone, CanBid = req.CanBid, ExpiresAt = clock.GetUtcNow().AddDays(7) };
            db.Invitations.Add(inv);
            await db.SaveChangesAsync();
            return Results.Created($"/invitations/{inv.Id}", new { id = inv.Id });
        });

        g.MapPatch("/me/members/{userId:guid}", async (Guid userId, UpdateMemberRequest req, ICurrentUser me, ICarrierService carriers, AppDbContext db) =>
        {
            var owner = await carriers.RequireOwnerAsync(me.UserId);
            var member = await db.CarrierMembers.SingleOrDefaultAsync(m => m.CarrierId == owner.CarrierId && m.UserId == userId)
                         ?? throw new NotFoundException();
            member.CanBid = req.CanBid;
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        g.MapDelete("/me/members/{userId:guid}", async (Guid userId, ICurrentUser me, ICarrierService carriers, AppDbContext db) =>
        {
            var owner = await carriers.RequireOwnerAsync(me.UserId);
            var member = await db.CarrierMembers.SingleOrDefaultAsync(m => m.CarrierId == owner.CarrierId && m.UserId == userId)
                         ?? throw new NotFoundException();
            if (member.IsOwner) throw new DomainException("cannot_remove_owner", "The owner can't be removed.");
            db.CarrierMembers.Remove(member);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        var inv = app.MapGroup("/invitations").RequireAuthorization();

        inv.MapGet("/mine", async (ICurrentUser me, AppDbContext db, TimeProvider clock) =>
        {
            var phone = await db.Users.Where(u => u.Id == me.UserId).Select(u => u.PhoneNumber).SingleAsync();
            var now = clock.GetUtcNow();
            return Results.Ok(await (from i in db.Invitations
                                     join c in db.Carriers on i.CarrierId equals c.Id
                                     where i.Phone == phone && i.AcceptedAt == null && i.ExpiresAt > now
                                     select new { i.Id, carrierName = c.Name, i.CanBid }).ToListAsync());
        });

        inv.MapPost("/{id:guid}/accept", async (Guid id, ICurrentUser me, ICarrierService carriers, AppDbContext db, TimeProvider clock) =>
        {
            var phone = await db.Users.Where(u => u.Id == me.UserId).Select(u => u.PhoneNumber).SingleAsync();
            var now = clock.GetUtcNow();
            var invitation = await db.Invitations.SingleOrDefaultAsync(i => i.Id == id && i.Phone == phone && i.AcceptedAt == null && i.ExpiresAt > now)
                             ?? throw new NotFoundException("Invitation not found or expired.");
            if (await db.Users.AnyAsync(u => u.Id == me.UserId && u.IsSuspended))
                throw new DomainException("user_suspended", "This account is suspended. Contact support.", StatusCodes.Status403Forbidden);
            if (await carriers.MembershipAsync(me.UserId) is not null)
                throw new DomainException("already_member", "You already belong to a carrier. Leave it first.");
            invitation.AcceptedAt = now;
            db.CarrierMembers.Add(new CarrierMember { CarrierId = invitation.CarrierId, UserId = me.UserId, IsDriver = true, CanBid = invitation.CanBid });
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        app.MapPost("/me/location", async (LocationRequest req, ICurrentUser me, ICarrierService carriers, AppDbContext db, TimeProvider clock) =>
        {
            var point = Geo.ToPoint(req.Lat, req.Lng);
            if (req.TruckId is { } truckId)
            {
                var m = await carriers.MembershipAsync(me.UserId) ?? throw new NotFoundException();
                var truck = await db.Trucks.SingleOrDefaultAsync(t => t.Id == truckId && t.CarrierId == m.CarrierId) ?? throw new NotFoundException();
                truck.LastKnownLocation = point;
                truck.LastLocationAt = clock.GetUtcNow();
                await db.SaveChangesAsync();
            }
            return Results.NoContent();
        }).RequireAuthorization();

        return app;
    }
}

using System.Text.Json;
using Freight.Api.Modules.Carriers;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Shippers;
using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Payments;

public record AwardRequest(Guid BidId);

public static class PaymentEndpoints
{
    private static readonly LoadStatus[] ContactsVisible =
        [LoadStatus.AwardedPaid, LoadStatus.InTransit, LoadStatus.Delivered, LoadStatus.Disputed, LoadStatus.Completed];

    public static IEndpointRouteBuilder MapPayments(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/loads/{loadId:guid}").RequireAuthorization();

        g.MapPost("/award", async (Guid loadId, AwardRequest req, ICurrentUser me, IPaymentService payments) =>
            Results.Ok(await payments.AwardAsync(loadId, req.BidId, me.UserId)));

        g.MapPost("/payment/verify", async (Guid loadId, ICurrentUser me, ILoadService loads, IPaymentService payments, AppDbContext db) =>
        {
            await loads.RequireShipperLoadAsync(loadId, me.UserId, track: false);
            var attempt = await db.PaymentAttempts.AsNoTracking().Where(a => a.LoadId == loadId)
                .OrderByDescending(a => a.CreatedAt).FirstOrDefaultAsync() ?? throw new NotFoundException();
            await payments.HandleCollectionAsync(attempt.TxRef);
            var status = await db.Loads.Where(l => l.Id == loadId).Select(l => l.Status).SingleAsync();
            // While still unpaid, hand back the open checkout so the app can reopen it (reinstalled app, other phone).
            var open = status == LoadStatus.AwardedPaymentPending && attempt.Status == PaymentAttemptStatus.Pending;
            return Results.Ok(new { status = status.ToString(), checkoutUrl = open ? attempt.CheckoutUrl : null, txRef = open ? attempt.TxRef : null });
        });

        g.MapGet("/contacts", async (Guid loadId, ICurrentUser me, AppDbContext db, IShipperService shippers, ICarrierService carriers) =>
        {
            var load = await db.Loads.AsNoTracking().SingleOrDefaultAsync(l => l.Id == loadId) ?? throw new NotFoundException();
            if (!ContactsVisible.Contains(load.Status) || load.AwardedBidId is null) throw new NotFoundException();
            var bid = await db.Bids.AsNoTracking().SingleAsync(b => b.Id == load.AwardedBidId);
            var isShipper = await shippers.IsMemberAsync(load.ShipperOrgId, me.UserId);
            var member = await carriers.MembershipAsync(me.UserId);
            if (!isShipper && member?.CarrierId != bid.CarrierId) throw new NotFoundException();

            var shipperIds = await shippers.MemberUserIdsAsync(load.ShipperOrgId);
            var carrier = await db.Carriers.AsNoTracking().SingleAsync(c => c.Id == bid.CarrierId);
            var people = await db.Users.AsNoTracking()
                .Where(u => shipperIds.Contains(u.Id) || u.Id == carrier.OwnerUserId || u.Id == bid.DriverUserId)
                .Select(u => new { u.Id, u.DisplayName, u.PhoneNumber }).ToListAsync();
            object Person(Guid id) => people.Where(p => p.Id == id).Select(p => new { name = p.DisplayName, phone = p.PhoneNumber }).Single();
            return Results.Ok(new
            {
                shipper = shipperIds.Select(Person),
                carrier = new { carrier.Name, owner = Person(carrier.OwnerUserId), driver = Person(bid.DriverUserId) },
            });
        });

        app.MapPost("/payments/chapa/webhook", async (HttpRequest request, IEscrowProvider escrow, IPaymentService payments, ILogger<IPaymentService> log) =>
        {
            using var reader = new StreamReader(request.Body);
            var body = await reader.ReadToEndAsync();
            if (!escrow.VerifyWebhookSignature(body, request.Headers)) return Results.Unauthorized();
            try
            {
                using var json = JsonDocument.Parse(body);
                var root = json.RootElement;
                var evt = root.TryGetProperty("event", out var e) ? e.GetString() : null;
                var txRef = root.TryGetProperty("tx_ref", out var t) ? t.GetString() : null;
                if (evt == "charge.success" && txRef is not null) await payments.HandleCollectionAsync(txRef);
                else log.LogInformation("Chapa webhook {Event} ignored", evt);
            }
            catch (JsonException)
            {
                return Results.BadRequest();
            }
            return Results.Ok();
        }).AllowAnonymous();

        return app;
    }
}

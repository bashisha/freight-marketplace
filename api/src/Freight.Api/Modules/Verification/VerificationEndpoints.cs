using Freight.Api.Modules.Carriers;
using Freight.Api.Shared;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Verification;

public static class VerificationEndpoints
{
    public static IEndpointRouteBuilder MapVerification(this IEndpointRouteBuilder app)
    {
        var docs = app.MapGroup("/documents").RequireAuthorization();

        docs.MapPost("/", async ([FromForm] string type, [FromForm] DateOnly? expiresOn, [FromForm] Guid? truckId, IFormFile? file,
            ICurrentUser me, IVerificationService verification) =>
        {
            if (!Enum.TryParse<DocumentType>(type, ignoreCase: true, out var docType))
                throw new DomainException("document_type_invalid", "Unknown document type.", StatusCodes.Status422UnprocessableEntity);
            var id = await verification.UploadAsync(me.UserId, docType, expiresOn, truckId, file!);
            return Results.Created($"/documents/{id}", new { id });
        }).DisableAntiforgery();

        docs.MapGet("/me", async (ICurrentUser me, ICarrierService carriers, AppDbContext db) =>
        {
            var member = await carriers.MembershipAsync(me.UserId);
            var ownedCarrier = member is { IsOwner: true } ? member.CarrierId : (Guid?)null;
            return Results.Ok(await db.Documents.AsNoTracking()
                .Where(d => d.OwnerUserId == me.UserId || (ownedCarrier != null && d.CarrierId == ownedCarrier && d.TruckId != null))
                .OrderByDescending(d => d.CreatedAt)
                .Select(d => new { d.Id, type = d.Type.ToString(), status = d.Status.ToString(), d.RejectReason, d.ExpiresOn, d.TruckId })
                .ToListAsync());
        });

        docs.MapGet("/{id:guid}/file", async (Guid id, ICurrentUser me, IVerificationService verification) =>
            Results.Ok(new { url = await verification.GetDocumentUrlAsync(id, me.UserId, asStaff: false) }));

        var payout = app.MapGroup("/carriers/me/payout-account").RequireAuthorization();

        payout.MapPost("/otp", async (ICurrentUser me, IVerificationService verification) =>
        {
            await verification.RequestPayoutOtpAsync(me.UserId);
            return Results.Accepted();
        });

        payout.MapPost("/", async (PayoutAccountRequest req, ICurrentUser me, IVerificationService verification) =>
        {
            var id = await verification.SubmitPayoutAccountAsync(me.UserId, req);
            return Results.Created($"/carriers/me/payout-account/{id}", new { id });
        });

        payout.MapGet("/", async (ICurrentUser me, ICarrierService carriers, AppDbContext db) =>
        {
            var owner = await carriers.RequireOwnerAsync(me.UserId);
            return Results.Ok(await db.PayoutAccounts.AsNoTracking().Where(a => a.CarrierId == owner.CarrierId)
                .OrderByDescending(a => a.CreatedAt)
                .Select(a => new { a.Id, kind = a.Kind.ToString(), a.BankCode, a.AccountNumber, a.AccountName, status = a.Status.ToString(), a.RejectReason, a.ActiveFrom })
                .ToListAsync());
        });

        app.MapGet("/me/eligibility", async (Guid truckId, Guid driverUserId, Guid? loadId, ICurrentUser me, IEligibilityService eligibility, AppDbContext db) =>
        {
            var load = loadId is { } id ? await db.Loads.AsNoTracking().SingleOrDefaultAsync(l => l.Id == id) ?? throw new NotFoundException() : null;
            return Results.Ok(await eligibility.CheckAsync(me.UserId, driverUserId, truckId, load?.RequiredTruckTypeId, load?.WeightTonnes));
        }).RequireAuthorization();

        return app;
    }
}

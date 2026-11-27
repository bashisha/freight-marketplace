using Freight.Api.Modules.Accounts;
using Freight.Api.Modules.Carriers;
using Freight.Api.Modules.Disputes;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Payments;
using Freight.Api.Modules.Release;
using Freight.Api.Shared;
using Freight.Api.Shared.Audit;
using Freight.Api.Shared.Settings;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Admin;

public record ResolveDisputeRequest(DisputeOutcome Outcome, string Note);
public record NoteRequest(string? Note);
public record CodeNameRequest(string Code, string Name);

/// <summary>Staff endpoints for loads, money and disputes; Admin-only for settings, catalogues and the audit log.</summary>
public static class AdminOpsEndpoints
{
    public static RouteGroupBuilder MapAdminOps(this RouteGroupBuilder admin)
    {
        admin.MapGet("/loads", async (string? status, string? query, int? page, int? pageSize, HttpContext http, AppDbContext db) =>
        {
            var loads = db.Loads.AsNoTracking();
            if (Enum.TryParse<LoadStatus>(status, true, out var st)) loads = loads.Where(l => l.Status == st);
            var q = (query ?? "").Trim();
            if (Guid.TryParse(q, out var guid))
                loads = loads.Where(l => l.Id == guid || db.Bids.Any(b => b.LoadId == l.Id && b.Id == guid));
            else if (q.Length > 0)
                loads = loads.Where(l => l.PickupLandmark.Contains(q) || l.DropoffLandmark.Contains(q)
                                         || db.PaymentAttempts.Any(a => a.LoadId == l.Id && a.TxRef == q));
            return Results.Ok(await loads.OrderByDescending(l => l.CreatedAt)
                .Select(l => new { l.Id, status = l.Status.ToString(), l.PickupLandmark, l.DropoffLandmark, l.WeightTonnes, l.BidDeadline, l.CreatedAt,
                                   bidCount = db.Bids.Count(b => b.LoadId == l.Id) })
                .PageAsync(http, page, pageSize));
        });

        admin.MapGet("/loads/{id:guid}", async (Guid id, AppDbContext db) =>
        {
            var load = await db.Loads.AsNoTracking().Include(l => l.CargoType).Include(l => l.RequiredTruckType)
                .SingleOrDefaultAsync(l => l.Id == id) ?? throw new NotFoundException();
            var bids = await (from b in db.Bids.AsNoTracking()
                              join c in db.Carriers on b.CarrierId equals c.Id
                              join t in db.Trucks on b.TruckId equals t.Id
                              where b.LoadId == id
                              orderby b.Amount
                              select new { b.Id, b.Amount, status = b.Status.ToString(), b.Note, carrier = c.Name, truck = t.PlateNumber, b.DriverUserId, b.PlacedByUserId, b.CreatedAt })
                .ToListAsync();
            return Results.Ok(new
            {
                load = LoadEndpoints.View(load),
                lockedRates = new { load.LockedCommissionPercent, load.LockedCollectionFeePercent, load.LockedTransferFeePercent, load.LockedTransferFeeFlat },
                bids,
                payments = await db.PaymentAttempts.AsNoTracking().Where(a => a.LoadId == id).OrderBy(a => a.CreatedAt)
                    .Select(a => new { a.TxRef, a.Amount, status = a.Status.ToString(), a.ProviderRef, a.CreatedAt }).ToListAsync(),
                ledger = await db.LedgerEntries.AsNoTracking().Where(e => e.LoadId == id).OrderBy(e => e.CreatedAt)
                    .Select(e => new { type = e.Type.ToString(), e.Amount, e.ExternalRef, e.CreatedAt }).ToListAsync(),
                payouts = await db.Payouts.AsNoTracking().Where(p => p.LoadId == id).ToListAsync(),
                refunds = await db.Refunds.AsNoTracking().Where(r => r.LoadId == id).ToListAsync(),
                disputes = await db.Disputes.AsNoTracking().Where(d => d.LoadId == id).ToListAsync(),
                checkpoints = await db.DeliveryCheckpoints.AsNoTracking().Where(c => c.LoadId == id)
                    .Select(c => new { kind = c.Kind.ToString(), lat = c.Location.Y, lng = c.Location.X, c.CapturedAt, c.CreatedAt, photos = c.PhotoKeys.Count }).ToListAsync(),
            });
        });

        admin.MapGet("/payouts", async (string? status, int? page, int? pageSize, HttpContext http, AppDbContext db) =>
        {
            var payouts = db.Payouts.AsNoTracking();
            if (Enum.TryParse<PayoutStatus>(status, true, out var st)) payouts = payouts.Where(p => p.Status == st);
            return Results.Ok(await (from p in payouts
                                     join c in db.Carriers on p.CarrierId equals c.Id
                                     orderby p.CreatedAt descending
                                     select new { p.Id, p.LoadId, carrier = c.Name, p.Amount, status = p.Status.ToString(), p.Attempts, p.LastError, p.NextAttemptAt, p.SentAt, p.CreatedAt })
                .PageAsync(http, page, pageSize));
        });

        admin.MapPost("/payouts/{id:guid}/retry", async (Guid id, ICurrentUser me, AppDbContext db, IReleaseService release, IAuditLog audit) =>
        {
            var payout = await db.Payouts.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id) ?? throw new NotFoundException();
            if (payout.Status is PayoutStatus.Sent or PayoutStatus.Sending)
                throw new AlreadyHandledException("the payout system", payout.SentAt);
            if (payout.Status is not (PayoutStatus.Failed or PayoutStatus.BlockedNoAccount or PayoutStatus.Pending))
                throw new DomainException("payout_not_retryable", $"This payout is {payout.Status} and can't be retried.");
            await audit.RecordAsync(me.UserId, "payout.retry", nameof(Payout), id);
            await release.SendPayoutAsync(id);
            return Results.NoContent();
        }).RequireAuthorization(StaffAuthEndpoints.AdminPolicy);

        admin.MapGet("/refunds", async (string? status, int? page, int? pageSize, HttpContext http, AppDbContext db) =>
        {
            var refunds = db.Refunds.AsNoTracking();
            if (Enum.TryParse<RefundStatus>(status, true, out var st)) refunds = refunds.Where(r => r.Status == st);
            return Results.Ok(await refunds.OrderByDescending(r => r.CreatedAt)
                .Select(r => new { r.Id, r.LoadId, r.Amount, status = r.Status.ToString(), r.TxRef, r.LastError, r.Note, r.CreatedAt }).PageAsync(http, page, pageSize));
        });

        admin.MapPost("/refunds/{id:guid}/mark-done", async (Guid id, NoteRequest req, ICurrentUser me, IRefundService refunds) =>
        {
            await refunds.MarkManualDoneAsync(id, req.Note ?? "", me.UserId);
            return Results.NoContent();
        }).RequireAuthorization(StaffAuthEndpoints.AdminPolicy);

        admin.MapGet("/payments/orphaned", async (AppDbContext db) =>
            Results.Ok(await db.OrphanedPayments.AsNoTracking().Where(o => o.Status == OrphanedPaymentStatus.Open).OrderBy(o => o.CreatedAt)
                .Select(o => new { o.Id, o.TxRef, o.Amount, o.Reason, o.LoadId, o.CreatedAt }).ToListAsync()))
            .RequireAuthorization(StaffAuthEndpoints.AdminPolicy);

        admin.MapPost("/orphaned-payments/{id:guid}/resolve", async (Guid id, NoteRequest req, ICurrentUser me, AppDbContext db, TimeProvider clock, IAuditLog audit) =>
        {
            var row = await db.OrphanedPayments.SingleOrDefaultAsync(o => o.Id == id) ?? throw new NotFoundException();
            if (row.Status == OrphanedPaymentStatus.Resolved) throw await AlreadyHandledException.ByAsync(db, row.HandledByUserId, row.HandledAt);
            if (string.IsNullOrWhiteSpace(req.Note))
                throw new DomainException("note_required", "Say how the payment was returned.", StatusCodes.Status422UnprocessableEntity);
            row.Status = OrphanedPaymentStatus.Resolved;
            row.Note = req.Note.Trim();
            row.HandledByUserId = me.UserId;
            row.HandledAt = clock.GetUtcNow();
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                var winner = await db.OrphanedPayments.AsNoTracking().SingleAsync(o => o.Id == id);
                throw await AlreadyHandledException.ByAsync(db, winner.HandledByUserId, winner.HandledAt);
            }
            await audit.RecordAsync(me.UserId, "payment.orphan_resolved", nameof(OrphanedPayment), id, new { req.Note });
            return Results.NoContent();
        }).RequireAuthorization(StaffAuthEndpoints.AdminPolicy);

        admin.MapGet("/disputes", async (string? status, int? page, int? pageSize, HttpContext http, AppDbContext db) =>
        {
            var disputes = db.Disputes.AsNoTracking();
            if (Enum.TryParse<DisputeStatus>(status, true, out var st)) disputes = disputes.Where(d => d.Status == st);
            return Results.Ok(await disputes.OrderBy(d => d.CreatedAt)
                .Select(d => new { d.Id, d.LoadId, d.Reason, d.Description, d.OpenedByUserId, status = d.Status.ToString(), outcome = d.Outcome.ToString(),
                                   statusBefore = d.StatusBefore.ToString(), photos = d.PhotoKeys.Count, d.CreatedAt, d.ResolvedAt })
                .PageAsync(http, page, pageSize));
        });

        admin.MapGet("/disputes/unfinished", async (IDisputeService disputes, AppDbContext db) =>
            Results.Ok(await (from d in disputes.Unfinished().AsNoTracking()
                              join l in db.Loads on d.LoadId equals l.Id
                              orderby d.ResolvedAt
                              select new { d.Id, d.LoadId, outcome = d.Outcome.ToString(), loadStatus = l.Status.ToString(), d.ResolvedAt, d.ResolutionNote, d.MoneyFinishedAt })
                .ToListAsync()))
            .RequireAuthorization(StaffAuthEndpoints.AdminPolicy);

        admin.MapPost("/disputes/{id:guid}/finish", async (Guid id, ICurrentUser me, IDisputeService disputes) =>
        {
            await disputes.FinishMoneyAsync(id, me.UserId);
            return Results.NoContent();
        }).RequireAuthorization(StaffAuthEndpoints.AdminPolicy);

        admin.MapPost("/disputes/{id:guid}/resolve", async (Guid id, ResolveDisputeRequest req, ICurrentUser me, IDisputeService disputes) =>
        {
            await disputes.ResolveAsync(id, req.Outcome, req.Note, me.UserId);
            return Results.NoContent();
        });

        // Admin-only
        admin.MapGet("/settings", async (ISettingsService settings) => Results.Ok(await settings.GetAsync()))
            .RequireAuthorization(StaffAuthEndpoints.AdminPolicy);

        admin.MapPut("/settings", async (PlatformSettings req, ICurrentUser me, ISettingsService settings) =>
        {
            Validate(req);
            await settings.UpdateAsync(req, me.UserId);
            return Results.NoContent();
        }).RequireAuthorization(StaffAuthEndpoints.AdminPolicy);

        admin.MapPost("/truck-types", async (CodeNameRequest req, ICurrentUser me, AppDbContext db, IAuditLog audit) =>
        {
            var code = CheckCode(req);
            if (await db.TruckTypes.AnyAsync(t => t.Code == code)) throw new DomainException("code_taken", "That code already exists.");
            var t = new TruckType { Id = Guid.NewGuid(), Code = code, Name = req.Name.Trim() };
            db.TruckTypes.Add(t);
            await db.SaveChangesAsync();
            await audit.RecordAsync(me.UserId, "truck_type.create", nameof(TruckType), t.Id, req);
            return Results.Created($"/truck-types/{t.Id}", new { id = t.Id });
        }).RequireAuthorization(StaffAuthEndpoints.AdminPolicy);

        admin.MapPost("/cargo-types", async (CodeNameRequest req, ICurrentUser me, AppDbContext db, IAuditLog audit) =>
        {
            var code = CheckCode(req);
            if (await db.CargoTypes.AnyAsync(t => t.Code == code)) throw new DomainException("code_taken", "That code already exists.");
            var c = new CargoType { Id = Guid.NewGuid(), Code = code, Name = req.Name.Trim() };
            db.CargoTypes.Add(c);
            await db.SaveChangesAsync();
            await audit.RecordAsync(me.UserId, "cargo_type.create", nameof(CargoType), c.Id, req);
            return Results.Created($"/cargo-types/{c.Id}", new { id = c.Id });
        }).RequireAuthorization(StaffAuthEndpoints.AdminPolicy);

        admin.MapGet("/audit", async (string? entityType, Guid? entityId, Guid? actor, DateTimeOffset? from, DateTimeOffset? to, int? page, int? pageSize,
            HttpContext http, AppDbContext db) =>
        {
            var q = db.AuditEntries.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(entityType)) q = q.Where(a => a.EntityType == entityType);
            if (entityId is { } e) q = q.Where(a => a.EntityId == e);
            if (actor is { } u) q = q.Where(a => a.ActorUserId == u);
            if (from is { } f) q = q.Where(a => a.CreatedAt >= f);
            if (to is { } t) q = q.Where(a => a.CreatedAt <= t);
            return Results.Ok(await q.OrderByDescending(a => a.CreatedAt)
                .Select(a => new { a.Id, a.ActorUserId, actorName = db.Users.Where(u => u.Id == a.ActorUserId).Select(u => u.DisplayName ?? u.Email).FirstOrDefault(),
                                   a.Action, a.EntityType, a.EntityId, a.DetailsJson, a.CreatedAt })
                .PageAsync(http, page, pageSize));
        }).RequireAuthorization(StaffAuthEndpoints.AdminPolicy);

        return admin;
    }

    private static string CheckCode(CodeNameRequest req)
    {
        var code = (req.Code ?? "").Trim().ToLowerInvariant();
        if (code.Length is < 2 or > 40 || !code.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_') || string.IsNullOrWhiteSpace(req.Name))
            throw new DomainException("code_invalid", "Use a short lowercase code (letters, digits, _) and a name.", StatusCodes.Status422UnprocessableEntity);
        return code;
    }

    private static void Validate(PlatformSettings s)
    {
        static DomainException Bad(string m) => new("settings_invalid", m, StatusCodes.Status422UnprocessableEntity);
        if (new[] { s.CommissionPercent, s.CollectionFeePercent, s.TransferFeePercent }.Any(p => p is < 0 or > 50))
            throw Bad("Percentages must be between 0 and 50.");
        if (s.TransferFeeFlat < 0) throw Bad("The flat transfer fee can't be negative.");
        if (s.MinRadiusKm <= 0 || s.MinRadiusKm > s.DefaultRadiusKm || s.DefaultRadiusKm > s.MaxRadiusKm || s.MaxRadiusKm > 1000)
            throw Bad("Radius must satisfy 0 < min ≤ default ≤ max ≤ 1000 km.");
        if (s.AutoReleaseHours <= 0 || s.PaymentTimeoutMinutes <= 0 || s.AwardGraceHours <= 0 || s.PayoutAccountHoldHours < 0)
            throw Bad("Time windows must be positive.");
    }
}

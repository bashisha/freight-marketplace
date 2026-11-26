using Freight.Api.Modules.Bids;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Notifications;
using Freight.Api.Modules.Shippers;
using Freight.Api.Shared;
using Freight.Api.Shared.Audit;
using Freight.Api.Shared.Jobs;
using Freight.Api.Shared.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Options;

namespace Freight.Api.Modules.Payments;

public enum PaymentAttemptStatus { Pending, Paid, Expired, Failed }

/// <summary>One checkout for an award. A load can have several if earlier ones expired unpaid.</summary>
public class PaymentAttempt : Entity
{
    public Guid LoadId { get; set; }
    public Guid BidId { get; set; }
    public string TxRef { get; set; } = "";
    public decimal Amount { get; set; }
    public PaymentAttemptStatus Status { get; set; }
    public string? CheckoutUrl { get; set; }
    public string? ProviderRef { get; set; }
}

public class PaymentAttemptConfig : IEntityTypeConfiguration<PaymentAttempt>
{
    public void Configure(EntityTypeBuilder<PaymentAttempt> b)
    {
        b.Property(x => x.TxRef).HasMaxLength(100);
        b.HasIndex(x => x.TxRef).IsUnique();
        b.HasIndex(x => x.LoadId);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.CheckoutUrl).HasMaxLength(500);
        b.Property(x => x.ProviderRef).HasMaxLength(200);
    }
}

public interface IPaymentService
{
    Task<CheckoutSession> AwardAsync(Guid loadId, Guid bidId, Guid shipperUserId);
    /// <summary>Idempotent: safe to call from webhooks, the app's verify call and the timeout job, in any order or at once.</summary>
    Task HandleCollectionAsync(string txRef);
}

public class PaymentService(AppDbContext db, ILoadService loads, IEscrowProvider escrow, ISettingsService settings,
    IJobScheduler jobs, IAuditLog audit, INotifier notifier, IShipperService shippers, IOptions<ChapaOptions> chapa,
    Verification.IEligibilityService eligibility,
    TimeProvider clock, ILogger<PaymentService> log) : IPaymentService
{
    public async Task<CheckoutSession> AwardAsync(Guid loadId, Guid bidId, Guid shipperUserId)
    {
        var load = await loads.RequireShipperLoadAsync(loadId, shipperUserId);
        var s = await settings.GetAsync();
        var now = clock.GetUtcNow();
        if (load.Status != LoadStatus.Open) throw new DomainException("load_not_open", "This load isn't open for awarding.");
        if (now > load.BidDeadline.AddHours(s.AwardGraceHours))
            throw new DomainException("award_window_closed", "The time to award this load has passed. Post it again.");
        var bid = await db.Bids.SingleOrDefaultAsync(b => b.Id == bidId && b.LoadId == loadId && b.Status == BidStatus.Active)
                  ?? throw new DomainException("bid_not_active", "That bid is no longer available.");
        // The bid must still be payable at today's fees, and its carrier still eligible (documents, suspension).
        PayoutCalculator.Calculate(bid.Amount, FeeRates.From(s));
        var check = await eligibility.CheckAsync(bid.PlacedByUserId, bid.DriverUserId, bid.TruckId, load.RequiredTruckTypeId, load.WeightTonnes);
        if (!check.Ok)
            throw new DomainException("not_eligible", "This carrier can't be awarded right now.") { Details = new { reasons = check.Reasons } };
        // Always write the bid row so its RowVersion moves and a concurrent edit/withdraw conflicts (even at the same timestamp).
        bid.UpdatedAt = now;
        db.Entry(bid).Property(b => b.UpdatedAt).IsModified = true;

        load.TransitionTo(LoadStatus.AwardedPaymentPending, now);
        load.AwardedBidId = bid.Id;
        load.LockedCommissionPercent = s.CommissionPercent;
        load.LockedCollectionFeePercent = s.CollectionFeePercent;
        load.LockedTransferFeePercent = s.TransferFeePercent;
        load.LockedTransferFeeFlat = s.TransferFeeFlat;
        var attemptNo = await db.PaymentAttempts.CountAsync(a => a.LoadId == loadId) + 1;
        var attempt = new PaymentAttempt
        {
            LoadId = loadId, BidId = bid.Id, Amount = bid.Amount, Status = PaymentAttemptStatus.Pending,
            TxRef = $"load-{loadId:N}-{attemptNo}",
        };
        db.PaymentAttempts.Add(attempt);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainException("load_changed", "This load just changed. Refresh and try again.");
        }

        var phone = await db.Users.Where(u => u.Id == shipperUserId).Select(u => u.PhoneNumber).SingleAsync();
        CheckoutSession session;
        try
        {
            session = await escrow.StartCollectionAsync(new CollectionRequest(loadId, attempt.TxRef, attempt.Amount, phone!, chapa.Value.ReturnUrl));
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Starting payment for load {LoadId} failed", loadId);
            Revert(load);
            attempt.Status = PaymentAttemptStatus.Failed;
            await db.SaveChangesAsync();
            throw new DomainException("payment_unavailable", "Payment couldn't be started. Please try again.", StatusCodes.Status502BadGateway);
        }

        attempt.CheckoutUrl = session.CheckoutUrl;
        await db.SaveChangesAsync();
        jobs.Schedule<PaymentJobs>(j => j.PaymentTimeoutAsync(loadId), TimeSpan.FromMinutes(s.PaymentTimeoutMinutes));
        await audit.RecordAsync(shipperUserId, "load.award", nameof(Load), loadId, new { bidId, attempt.TxRef, attempt.Amount });
        return session;
    }

    /// <summary>One row per transaction, however often the webhook repeats, for staff to resolve.</summary>
    private async Task RecordOrphanAsync(string txRef, Guid loadId, decimal amount, string reason)
    {
        if (await db.OrphanedPayments.AnyAsync(o => o.TxRef == txRef)) return;
        db.OrphanedPayments.Add(new OrphanedPayment
        {
            TxRef = txRef, LoadId = loadId, Amount = amount, Reason = reason, Status = OrphanedPaymentStatus.Open, CreatedAt = clock.GetUtcNow(),
        });
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // A parallel webhook recorded it first (unique TxRef).
        }
    }

    public async Task HandleCollectionAsync(string txRef)
    {
        var attempt = await db.PaymentAttempts.SingleOrDefaultAsync(a => a.TxRef == txRef);
        if (attempt is null || attempt.Status == PaymentAttemptStatus.Paid) return;
        var status = await escrow.VerifyCollectionAsync(txRef);
        if (!status.Paid) return;

        var load = await db.Loads.SingleAsync(l => l.Id == attempt.LoadId);
        if (load.Status != LoadStatus.AwardedPaymentPending || load.AwardedBidId != attempt.BidId)
        {
            // Paid, but this checkout isn't the one that funded the load (expired, replaced, or a second payment):
            // the shipper has been charged for nothing, so staff must refund by hand.
            await audit.RecordAsync(null, "payment.orphaned", nameof(Load), load.Id, new { txRef, status.Amount });
            await RecordOrphanAsync(txRef, load.Id, status.Amount, "orphaned");
            return;
        }
        if (status.Amount != attempt.Amount)
        {
            await audit.RecordAsync(null, "payment.amount_mismatch", nameof(Load), load.Id, new { txRef, expected = attempt.Amount, paid = status.Amount });
            await RecordOrphanAsync(txRef, load.Id, status.Amount, "amount_mismatch");
            return;
        }

        var now = clock.GetUtcNow();
        load.TransitionTo(LoadStatus.AwardedPaid, now);
        attempt.Status = PaymentAttemptStatus.Paid;
        attempt.ProviderRef = status.ProviderRef;
        var bids = await db.Bids.Where(b => b.LoadId == load.Id && (b.Status == BidStatus.Active || b.Id == attempt.BidId)).ToListAsync();
        foreach (var bid in bids)
        {
            bid.Status = bid.Id == attempt.BidId ? BidStatus.Awarded : BidStatus.Lost;
            bid.UpdatedAt = now;
        }
        db.LedgerEntries.Add(new LedgerEntry { LoadId = load.Id, Type = LedgerEntryType.Collection, Amount = status.Amount, ExternalRef = txRef });
        try
        {
            await db.SaveChangesAsync();
        }
        catch (Exception ex) when (ex is DbUpdateConcurrencyException or DbUpdateException)
        {
            // Another webhook / verify call recorded this payment first.
            db.ChangeTracker.Clear();
            return;
        }

        var data = new Dictionary<string, string> { ["loadId"] = load.Id.ToString() };
        var winner = bids.Single(b => b.Id == attempt.BidId);
        foreach (var user in new[] { winner.PlacedByUserId, winner.DriverUserId }.Distinct())
            await notifier.NotifyAsync(user, NotificationType.BidAwarded, data);
        await BidLoadHooks.NotifyClosedAsync(notifier, bids.Where(b => b.Id != attempt.BidId), load.Id);
        foreach (var user in await shippers.MemberUserIdsAsync(load.ShipperOrgId))
            await notifier.NotifyAsync(user, NotificationType.PaymentReceived, data);
    }

    /// <summary>Undo an unpaid award: the load reopens and every bid, including the chosen one, stays active.</summary>
    public static void Revert(Load load)
    {
        load.Status = LoadStatus.Open;
        load.AwardedBidId = null;
        load.AwardedAt = null;
        load.LockedCommissionPercent = load.LockedCollectionFeePercent = load.LockedTransferFeePercent = load.LockedTransferFeeFlat = null;
    }
}

public class PaymentJobs(AppDbContext db, IPaymentService payments, ISettingsService settings, INotifier notifier,
    IShipperService shippers, TimeProvider clock)
{
    public async Task PaymentTimeoutAsync(Guid loadId)
    {
        var attempt = await db.PaymentAttempts.Where(a => a.LoadId == loadId && a.Status == PaymentAttemptStatus.Pending)
            .OrderByDescending(a => a.CreatedAt).FirstOrDefaultAsync();
        if (attempt is null) return;
        await payments.HandleCollectionAsync(attempt.TxRef); // maybe it was paid and the webhook got lost

        db.ChangeTracker.Clear();
        var load = await db.Loads.SingleAsync(l => l.Id == loadId);
        if (load.Status != LoadStatus.AwardedPaymentPending || load.AwardedBidId != attempt.BidId) return;
        var s = await settings.GetAsync();
        if (clock.GetUtcNow() < load.AwardedAt!.Value.AddMinutes(s.PaymentTimeoutMinutes)) return;

        PaymentService.Revert(load);
        (await db.PaymentAttempts.SingleAsync(a => a.Id == attempt.Id)).Status = PaymentAttemptStatus.Expired;
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return; // paid at the last moment
        }
        foreach (var user in await shippers.MemberUserIdsAsync(load.ShipperOrgId))
            await notifier.NotifyAsync(user, NotificationType.PaymentFailed, new Dictionary<string, string> { ["loadId"] = loadId.ToString() });
    }

    /// <summary>Recurring safety net: time out awards whose scheduled timeout job was lost.</summary>
    public async Task ExpireStalePaymentsAsync()
    {
        var cutoff = clock.GetUtcNow().AddMinutes(-(await settings.GetAsync()).PaymentTimeoutMinutes);
        var ids = await db.Loads.AsNoTracking()
            .Where(l => l.Status == LoadStatus.AwardedPaymentPending && l.AwardedAt <= cutoff)
            .OrderBy(l => l.AwardedAt).Select(l => l.Id).Take(100).ToListAsync();
        foreach (var id in ids)
        {
            db.ChangeTracker.Clear();
            await PaymentTimeoutAsync(id);
        }
    }

    /// <summary>Recurring: open loads whose deadline plus the award grace period has passed become Expired.</summary>
    public async Task ExpireLoadsAsync()
    {
        var s = await settings.GetAsync();
        var now = clock.GetUtcNow();
        var cutoff = now.AddHours(-s.AwardGraceHours);
        var expired = await db.Loads.Where(l => l.Status == LoadStatus.Open && l.BidDeadline < cutoff).OrderBy(l => l.BidDeadline).Take(200).ToListAsync();
        foreach (var load in expired)
        {
            load.TransitionTo(LoadStatus.Expired, now);
            var bids = await db.Bids.Where(b => b.LoadId == load.Id && b.Status == BidStatus.Active).ToListAsync();
            bids.ForEach(b => { b.Status = BidStatus.Lost; b.UpdatedAt = now; });
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear(); // awarded at the same moment; leave it
                continue;
            }
            await BidLoadHooks.NotifyClosedAsync(notifier, bids, load.Id);
        }
    }
}

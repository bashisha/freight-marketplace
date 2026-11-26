using Freight.Api.Modules.Bids;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Notifications;
using Freight.Api.Modules.Payments;
using Freight.Api.Modules.Shippers;
using Freight.Api.Modules.Verification;
using Freight.Api.Shared;
using Freight.Api.Shared.Audit;
using Freight.Api.Shared.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Freight.Api.Modules.Release;

public enum ReleaseTrigger { ShipperConfirmed, AutoRelease, DisputeResolved }
public enum PayoutStatus { Pending, Sending, Sent, Failed, BlockedNoAccount }

/// <summary>The carrier's share of a completed load. One per load; its Reference makes provider retries idempotent.</summary>
public class Payout : Entity
{
    public Guid LoadId { get; set; }
    public Guid CarrierId { get; set; }
    public string Reference { get; set; } = "";
    public decimal Amount { get; set; }
    public PayoutStatus Status { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public string? ProviderRef { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
}

public class PayoutConfig : IEntityTypeConfiguration<Payout>
{
    public void Configure(EntityTypeBuilder<Payout> b)
    {
        b.Property(x => x.Reference).HasMaxLength(100);
        b.HasIndex(x => x.Reference).IsUnique();
        b.HasIndex(x => x.LoadId).IsUnique();
        b.HasIndex(x => new { x.Status, x.NextAttemptAt });
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.LastError).HasMaxLength(500);
        b.Property(x => x.ProviderRef).HasMaxLength(200);
    }
}

public interface IReleaseService
{
    /// <summary>Completes the load, books commission and fees, and pays the carrier. Safe to call concurrently: pays once.</summary>
    Task ReleaseAsync(Guid loadId, ReleaseTrigger trigger, Guid? actorUserId);
    /// <summary>Sends (or re-sends) a payout to the carrier's active payout account.</summary>
    Task SendPayoutAsync(Guid payoutId);
}

public class ReleaseService(AppDbContext db, IEscrowProvider escrow, IPayoutAccountService accounts, IAuditLog audit,
    INotifier notifier, IShipperService shippers, TimeProvider clock, ILogger<ReleaseService> log) : IReleaseService
{
    public const int MaxAttempts = 8;

    public static FeeRates LockedRates(Load l) => new(
        l.LockedCommissionPercent ?? throw new InvalidOperationException("Load has no locked rates"),
        l.LockedCollectionFeePercent ?? 0m, l.LockedTransferFeePercent ?? 0m, l.LockedTransferFeeFlat ?? 0m);

    public static string ReferenceFor(Guid loadId) => $"payout-{loadId:N}";

    public async Task ReleaseAsync(Guid loadId, ReleaseTrigger trigger, Guid? actorUserId)
    {
        var load = await db.Loads.SingleOrDefaultAsync(l => l.Id == loadId) ?? throw new NotFoundException();
        var expected = trigger == ReleaseTrigger.DisputeResolved ? LoadStatus.Disputed : LoadStatus.Delivered;
        if (load.Status == LoadStatus.Completed) return; // already released by someone else
        if (load.Status != expected) throw new DomainException("not_releasable", "This load can't be released now.");

        var bid = await db.Bids.AsNoTracking().SingleAsync(b => b.Id == load.AwardedBidId);
        // The money actually collected is the basis, not the bid row (which could have been edited around the award).
        var collected = await db.PaymentAttempts.AsNoTracking()
            .Where(a => a.LoadId == loadId && a.Status == PaymentAttemptStatus.Paid).Select(a => a.Amount).SingleAsync();
        var split = PayoutCalculator.Calculate(collected, LockedRates(load));
        var reference = ReferenceFor(loadId);
        var now = clock.GetUtcNow();

        load.TransitionTo(LoadStatus.Completed, now);
        db.LedgerEntries.AddRange(
            new LedgerEntry { LoadId = loadId, Type = LedgerEntryType.Commission, Amount = split.Commission, ExternalRef = reference },
            new LedgerEntry { LoadId = loadId, Type = LedgerEntryType.CollectionFee, Amount = split.CollectionFee, ExternalRef = reference },
            new LedgerEntry { LoadId = loadId, Type = LedgerEntryType.TransferFee, Amount = split.TransferFee, ExternalRef = reference });
        var payout = new Payout { LoadId = loadId, CarrierId = bid.CarrierId, Reference = reference, Amount = split.Payout, Status = PayoutStatus.Pending };
        db.Payouts.Add(payout);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (Exception ex) when (ex is DbUpdateConcurrencyException or DbUpdateException)
        {
            // Lost the race to a concurrent confirm / auto-release; that one pays.
            db.ChangeTracker.Clear();
            var status = await db.Loads.Where(l => l.Id == loadId).Select(l => l.Status).SingleAsync();
            if (status == LoadStatus.Completed) return;
            throw;
        }

        await audit.RecordAsync(actorUserId, $"load.release.{trigger}", nameof(Load), loadId, split);
        var data = new Dictionary<string, string> { ["loadId"] = loadId.ToString() };
        if (trigger == ReleaseTrigger.AutoRelease)
            foreach (var user in await shippers.MemberUserIdsAsync(load.ShipperOrgId))
                await notifier.NotifyAsync(user, NotificationType.AutoReleased, data);
        foreach (var user in new[] { bid.PlacedByUserId, bid.DriverUserId }.Distinct())
            await notifier.NotifyAsync(user, trigger == ReleaseTrigger.AutoRelease ? NotificationType.AutoReleased : NotificationType.DeliveryConfirmed, data);

        await SendPayoutAsync(payout.Id);
    }

    public async Task SendPayoutAsync(Guid payoutId)
    {
        // Claim the payout so two senders (retry job, staff retry) can't both call the provider.
        var claimed = await db.Payouts
            .Where(p => p.Id == payoutId && (p.Status == PayoutStatus.Pending || p.Status == PayoutStatus.Failed || p.Status == PayoutStatus.BlockedNoAccount))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PayoutStatus.Sending));
        if (claimed == 0) return;

        var payout = await db.Payouts.SingleAsync(p => p.Id == payoutId);
        var now = clock.GetUtcNow();
        var account = await accounts.GetActiveAsync(payout.CarrierId);
        if (account is null)
        {
            payout.Status = PayoutStatus.BlockedNoAccount;
            payout.LastError = "No verified payout account";
            await db.SaveChangesAsync();
            await audit.RecordAsync(null, "payout.blocked_no_account", nameof(Payout), payout.Id);
            return;
        }

        TransferResult result;
        try
        {
            // A previous attempt may have gone through even though we saw an error (e.g. a timeout); ask first.
            var previous = payout.Attempts > 0 ? await escrow.VerifyPayoutAsync(payout.Reference) : PayoutCheck.NotFound;
            result = previous switch
            {
                PayoutCheck.Succeeded => new TransferResult(true, payout.ProviderRef ?? payout.Reference, null),
                PayoutCheck.Pending => new TransferResult(false, null, "Previous transfer still processing"),
                _ => await escrow.PayOutAsync(new PayoutRequest(payout.LoadId, payout.Reference, payout.Amount, account)),
            };
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Payout {PayoutId} failed", payout.Id);
            result = new TransferResult(false, null, ex.Message);
        }

        payout.Attempts++;
        if (result.Accepted)
        {
            payout.Status = PayoutStatus.Sent;
            payout.ProviderRef = result.ProviderRef;
            payout.SentAt = now;
            payout.LastError = null;
            payout.NextAttemptAt = null;
            db.LedgerEntries.Add(new LedgerEntry { LoadId = payout.LoadId, Type = LedgerEntryType.Payout, Amount = payout.Amount, ExternalRef = payout.Reference });
        }
        else
        {
            payout.Status = PayoutStatus.Failed;
            payout.LastError = result.Error?[..Math.Min(result.Error.Length, 500)];
            payout.NextAttemptAt = payout.Attempts >= MaxAttempts ? null : now.AddMinutes(Math.Min(Math.Pow(2, payout.Attempts), 240));
        }
        await db.SaveChangesAsync();
        await audit.RecordAsync(null, result.Accepted ? "payout.sent" : "payout.failed", nameof(Payout), payout.Id,
            new { payout.Amount, payout.Attempts, result.Error, account.Kind });

        var owner = await db.Carriers.Where(c => c.Id == payout.CarrierId).Select(c => c.OwnerUserId).SingleAsync();
        await notifier.NotifyAsync(owner, result.Accepted ? NotificationType.PayoutSent : NotificationType.PayoutFailed,
            new Dictionary<string, string> { ["loadId"] = payout.LoadId.ToString(), ["amount"] = payout.Amount.ToString("0.00") });
    }
}

public class ReleaseJobs(AppDbContext db, IReleaseService release, ISettingsService settings, TimeProvider clock)
{
    public async Task AutoReleaseAsync(Guid loadId)
    {
        var load = await db.Loads.AsNoTracking().SingleOrDefaultAsync(l => l.Id == loadId);
        if (load is not { Status: LoadStatus.Delivered, DeliveredAt: { } deliveredAt }) return;
        var hours = (await settings.GetAsync()).AutoReleaseHours;
        if (clock.GetUtcNow() < deliveredAt.AddHours(hours)) return;
        await release.ReleaseAsync(loadId, ReleaseTrigger.AutoRelease, null);
    }

    /// <summary>Recurring: retry failed payouts whose backoff has passed, and blocked ones (an account may now be active).</summary>
    public static readonly TimeSpan StalePending = TimeSpan.FromMinutes(10);

    public async Task RetryPayoutsAsync()
    {
        var now = clock.GetUtcNow();
        var staleBefore = now - StalePending;
        var due = await db.Payouts.AsNoTracking()
            .Where(p => (p.Status == PayoutStatus.Failed && p.NextAttemptAt != null && p.NextAttemptAt <= now)
                        || p.Status == PayoutStatus.BlockedNoAccount
                        // Left Pending by a crash between release and send.
                        || (p.Status == PayoutStatus.Pending && p.CreatedAt <= staleBefore))
            .OrderBy(p => p.CreatedAt).Select(p => p.Id).Take(100).ToListAsync();
        foreach (var id in due) await release.SendPayoutAsync(id);
    }

    /// <summary>Recurring safety net: auto-release anything past its window whose scheduled job was lost.</summary>
    public async Task AutoReleaseOverdueAsync()
    {
        var hours = (await settings.GetAsync()).AutoReleaseHours;
        var cutoff = clock.GetUtcNow().AddHours(-hours);
        var ids = await db.Loads.AsNoTracking().Where(l => l.Status == LoadStatus.Delivered && l.DeliveredAt <= cutoff)
            .OrderBy(l => l.DeliveredAt).Select(l => l.Id).Take(100).ToListAsync();
        foreach (var id in ids) await AutoReleaseAsync(id);
    }
}

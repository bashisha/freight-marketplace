using Freight.Api.Modules.Loads;
using Freight.Api.Shared;
using Freight.Api.Shared.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Freight.Api.Modules.Payments;

public enum RefundStatus { Sent, PendingManual, Done }

/// <summary>Money going back to the shipper. One per load.</summary>
public class Refund : Entity
{
    public Guid LoadId { get; set; }
    public string Reference { get; set; } = "";
    public string TxRef { get; set; } = "";
    public decimal Amount { get; set; }
    public RefundStatus Status { get; set; }
    public string? LastError { get; set; }
    public string? Note { get; set; }
    public Guid? CompletedBy { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    [System.ComponentModel.DataAnnotations.Timestamp] public byte[] RowVersion { get; set; } = [];
}

public class RefundConfig : IEntityTypeConfiguration<Refund>
{
    public void Configure(EntityTypeBuilder<Refund> b)
    {
        b.HasIndex(x => x.LoadId).IsUnique();
        b.Property(x => x.Reference).HasMaxLength(100);
        b.Property(x => x.TxRef).HasMaxLength(100);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.LastError).HasMaxLength(500);
        b.Property(x => x.Note).HasMaxLength(500);
    }
}

public interface IRefundService
{
    /// <summary>Refunds the full bid to the shipper. If the provider can't, the refund waits for staff to do it by hand.</summary>
    Task<Refund> RefundFullAsync(Load load, string reason, Guid staffUserId);
    /// <summary>Staff confirm a manual refund was made.</summary>
    Task MarkManualDoneAsync(Guid refundId, string note, Guid staffUserId);
}

public class RefundService(AppDbContext db, IEscrowProvider escrow, IAuditLog audit, TimeProvider clock) : IRefundService
{
    public async Task<Refund> RefundFullAsync(Load load, string reason, Guid staffUserId)
    {
        var paid = await db.PaymentAttempts.AsNoTracking().SingleAsync(a => a.LoadId == load.Id && a.Status == PaymentAttemptStatus.Paid);
        var refund = new Refund { LoadId = load.Id, Reference = $"refund-{load.Id:N}", TxRef = paid.TxRef, Amount = paid.Amount };
        RefundResult result;
        try
        {
            result = await escrow.RefundAsync(new RefundRequest(load.Id, paid.TxRef, paid.Amount, refund.Reference, reason));
        }
        catch (Exception ex)
        {
            result = new RefundResult(false, ex.Message);
        }
        refund.Status = result.Accepted ? RefundStatus.Sent : RefundStatus.PendingManual;
        refund.LastError = result.Error;
        db.Refunds.Add(refund);
        if (result.Accepted) BookLedger(load, refund);
        await db.SaveChangesAsync();
        await audit.RecordAsync(staffUserId, result.Accepted ? "refund.sent" : "refund.pending_manual", nameof(Load), load.Id, new { refund.Amount, result.Error });
        return refund;
    }

    public async Task MarkManualDoneAsync(Guid refundId, string note, Guid staffUserId)
    {
        var refund = await db.Refunds.SingleOrDefaultAsync(r => r.Id == refundId) ?? throw new NotFoundException();
        if (refund.Status == RefundStatus.Done) throw await AlreadyHandledException.ByAsync(db, refund.CompletedBy, refund.CompletedAt);
        if (refund.Status != RefundStatus.PendingManual) throw new DomainException("refund_not_pending", "This refund isn't waiting for manual action.");
        if (string.IsNullOrWhiteSpace(note)) throw new DomainException("note_required", "Say how the refund was made.", StatusCodes.Status422UnprocessableEntity);
        var load = await db.Loads.AsNoTracking().SingleAsync(l => l.Id == refund.LoadId);
        refund.Status = RefundStatus.Done;
        refund.Note = note.Trim();
        refund.CompletedBy = staffUserId;
        refund.CompletedAt = clock.GetUtcNow();
        BookLedger(load, refund);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            var winner = await db.Refunds.AsNoTracking().SingleAsync(r => r.Id == refundId);
            throw await AlreadyHandledException.ByAsync(db, winner.CompletedBy, winner.CompletedAt);
        }
        await audit.RecordAsync(staffUserId, "refund.manual_done", nameof(Refund), refund.Id, new { note });
    }

    /// <summary>
    /// The shipper gets the full bid back. Chapa doesn't return its collection fee, so the platform absorbs it;
    /// that cost is booked as PlatformFeeAbsorbed (reporting only).
    /// </summary>
    private void BookLedger(Load load, Refund refund)
    {
        db.LedgerEntries.Add(new LedgerEntry { LoadId = load.Id, Type = LedgerEntryType.Refund, Amount = refund.Amount, ExternalRef = refund.Reference });
        var keptFee = Math.Round(refund.Amount * (load.LockedCollectionFeePercent ?? 0m) / 100m, 2, MidpointRounding.AwayFromZero);
        if (keptFee > 0)
            db.LedgerEntries.Add(new LedgerEntry { LoadId = load.Id, Type = LedgerEntryType.PlatformFeeAbsorbed, Amount = keptFee, ExternalRef = refund.Reference });
    }
}

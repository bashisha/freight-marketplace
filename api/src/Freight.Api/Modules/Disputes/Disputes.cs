using Freight.Api.Modules.Carriers;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Notifications;
using Freight.Api.Modules.Payments;
using Freight.Api.Modules.Release;
using Freight.Api.Modules.Shippers;
using Freight.Api.Shared;
using Freight.Api.Shared.Audit;
using Freight.Api.Shared.Files;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Freight.Api.Modules.Disputes;

public enum DisputeStatus { Open, Resolved }
/// <summary>Phase 1 outcomes. Partial splits come in Phase 2.</summary>
public enum DisputeOutcome { FullRelease, FullRefund }

public class Dispute : Entity
{
    public Guid LoadId { get; set; }
    public Guid OpenedByUserId { get; set; }
    public string Reason { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> PhotoKeys { get; set; } = [];
    public LoadStatus StatusBefore { get; set; }
    public DisputeStatus Status { get; set; }
    public DisputeOutcome? Outcome { get; set; }
    public Guid? ResolvedBy { get; set; }
    public string? ResolutionNote { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    /// <summary>When an Admin last finished the money step by hand (the row-version gate for doing it once).</summary>
    public DateTimeOffset? MoneyFinishedAt { get; set; }
    public Guid? MoneyFinishedBy { get; set; }
    [System.ComponentModel.DataAnnotations.Timestamp] public byte[] RowVersion { get; set; } = [];
}

public class DisputeConfig : IEntityTypeConfiguration<Dispute>
{
    public void Configure(EntityTypeBuilder<Dispute> b)
    {
        b.Property(x => x.Reason).HasMaxLength(60);
        b.Property(x => x.Description).HasMaxLength(2000);
        b.Property(x => x.ResolutionNote).HasMaxLength(2000);
        b.Property(x => x.StatusBefore).HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(20);
        b.HasIndex(x => x.LoadId);
        b.HasIndex(x => new { x.Status, x.CreatedAt });
    }
}

public interface IDisputeService
{
    Task<Guid> OpenAsync(Guid loadId, Guid userId, string reason, string description, IReadOnlyList<IFormFile> photos);
    Task ResolveAsync(Guid disputeId, DisputeOutcome outcome, string note, Guid staffUserId);
    /// <summary>Resolved, but the money step never ran (release still pending, or no refund recorded).</summary>
    IQueryable<Dispute> Unfinished();
    /// <summary>Runs the missing money step for a resolved dispute. One Admin at a time; the second gets already_handled.</summary>
    Task FinishMoneyAsync(Guid disputeId, Guid staffUserId);
}

public class DisputeService(AppDbContext db, IShipperService shippers, IFileStore files,
    IReleaseService release, IRefundService refunds, IAuditLog audit, INotifier notifier, TimeProvider clock) : IDisputeService
{
    private static readonly LoadStatus[] Disputable = [LoadStatus.AwardedPaid, LoadStatus.InTransit, LoadStatus.Delivered];

    public async Task<Guid> OpenAsync(Guid loadId, Guid userId, string reason, string description, IReadOnlyList<IFormFile> photos)
    {
        var load = await db.Loads.SingleOrDefaultAsync(l => l.Id == loadId) ?? throw new NotFoundException();
        var parties = await PartiesAsync(load);
        if (!parties.Contains(userId)) throw new NotFoundException();
        if (!Disputable.Contains(load.Status))
            throw new DomainException("not_disputable", "Disputes can only be opened after payment and before the money is released.");
        if (string.IsNullOrWhiteSpace(reason) || string.IsNullOrWhiteSpace(description))
            throw new DomainException("description_required", "Choose a reason and describe the problem.", StatusCodes.Status422UnprocessableEntity);
        if (photos.Count > 5) throw new DomainException("too_many_photos", "Up to 5 photos.", StatusCodes.Status422UnprocessableEntity);
        foreach (var p in photos) FileRules.Validate(p, FileRules.PhotoTypes);

        var dispute = new Dispute
        {
            LoadId = loadId, OpenedByUserId = userId, Reason = reason.Trim(), Description = description.Trim(),
            StatusBefore = load.Status, Status = DisputeStatus.Open,
        };
        foreach (var photo in photos)
        {
            await using var stream = photo.OpenReadStream();
            dispute.PhotoKeys.Add(await files.SaveAsync(stream, photo.ContentType, $"disputes/{loadId:N}"));
        }
        // Freezes the money: auto-release only acts on Delivered loads.
        load.TransitionTo(LoadStatus.Disputed, clock.GetUtcNow());
        db.Disputes.Add(dispute);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DomainException("load_changed", "This load just changed (it may have been released). Refresh and try again.");
        }
        await audit.RecordAsync(userId, "dispute.open", nameof(Dispute), dispute.Id, new { loadId, reason });
        foreach (var party in parties.Where(p => p != userId))
            await notifier.NotifyAsync(party, NotificationType.DisputeOpened, new Dictionary<string, string> { ["loadId"] = loadId.ToString() });
        return dispute.Id;
    }

    public async Task ResolveAsync(Guid disputeId, DisputeOutcome outcome, string note, Guid staffUserId)
    {
        var dispute = await db.Disputes.SingleOrDefaultAsync(d => d.Id == disputeId) ?? throw new NotFoundException();
        if (dispute.Status != DisputeStatus.Open) throw await AlreadyHandledException.ByAsync(db, dispute.ResolvedBy, dispute.ResolvedAt);
        if (string.IsNullOrWhiteSpace(note))
            throw new DomainException("note_required", "Explain the decision; both parties will see it.", StatusCodes.Status422UnprocessableEntity);
        var load = await db.Loads.SingleAsync(l => l.Id == dispute.LoadId);
        if (load.Status != LoadStatus.Disputed)
        {
            // Another staff member may have just resolved it (their save landed between our two reads): say who.
            var fresh = await db.Disputes.AsNoTracking().SingleAsync(d => d.Id == disputeId);
            if (fresh.Status != DisputeStatus.Open) throw await AlreadyHandledException.ByAsync(db, fresh.ResolvedBy, fresh.ResolvedAt);
        }
        if (load.Status != LoadStatus.Disputed)
            throw new DomainException("load_not_disputed",
                $"This load has moved on since the dispute was opened (it is now {load.Status}). Nothing was changed; refresh and check the load.");

        dispute.Status = DisputeStatus.Resolved;
        dispute.Outcome = outcome;
        dispute.ResolvedBy = staffUserId;
        dispute.ResolutionNote = note.Trim();
        dispute.ResolvedAt = clock.GetUtcNow();

        if (outcome == DisputeOutcome.FullRefund)
        {
            load.TransitionTo(LoadStatus.Refunded, clock.GetUtcNow());
            await SaveResolutionAsync(dispute);
            await refunds.RefundFullAsync(load, $"Dispute resolved: {note.Trim()}", staffUserId);
        }
        else
        {
            await SaveResolutionAsync(dispute);
            await release.ReleaseAsync(load.Id, ReleaseTrigger.DisputeResolved, staffUserId);
        }

        await audit.RecordAsync(staffUserId, "dispute.resolve", nameof(Dispute), dispute.Id, new { outcome, note });
        foreach (var party in await PartiesAsync(load))
            await notifier.NotifyAsync(party, NotificationType.DisputeResolved,
                new Dictionary<string, string> { ["loadId"] = load.Id.ToString(), ["outcome"] = outcome.ToString() });
    }

    public IQueryable<Dispute> Unfinished() =>
        from d in db.Disputes
        join l in db.Loads on d.LoadId equals l.Id
        where d.Status == DisputeStatus.Resolved
              && ((d.Outcome == DisputeOutcome.FullRelease && l.Status == LoadStatus.Disputed)
                  || (d.Outcome == DisputeOutcome.FullRefund && !db.Refunds.Any(r => r.LoadId == l.Id)))
        select d;

    public static readonly TimeSpan FinishInProgressWindow = TimeSpan.FromMinutes(10);

    public async Task FinishMoneyAsync(Guid disputeId, Guid staffUserId)
    {
        var dispute = await Unfinished().SingleOrDefaultAsync(d => d.Id == disputeId);
        if (dispute is null)
        {
            var existing = await db.Disputes.AsNoTracking().SingleOrDefaultAsync(d => d.Id == disputeId) ?? throw new NotFoundException();
            throw await AlreadyHandledException.ByAsync(db, existing.MoneyFinishedBy ?? existing.ResolvedBy, existing.MoneyFinishedAt ?? existing.ResolvedAt);
        }
        var now = clock.GetUtcNow();
        // Someone started finishing this a moment ago: let their attempt complete. A stale attempt (a crash) can be retried.
        if (dispute.MoneyFinishedAt is { } started && now - started < FinishInProgressWindow)
            throw await AlreadyHandledException.ByAsync(db, dispute.MoneyFinishedBy, started);
        dispute.MoneyFinishedAt = now;
        dispute.MoneyFinishedBy = staffUserId;
        await SaveResolutionAsync(dispute); // row-version gate: two Admins can't both run the money step

        var load = await db.Loads.SingleAsync(l => l.Id == dispute.LoadId);
        if (dispute.Outcome == DisputeOutcome.FullRefund)
            await refunds.RefundFullAsync(load, $"Dispute resolved: {dispute.ResolutionNote}", staffUserId);
        else
            await release.ReleaseAsync(load.Id, ReleaseTrigger.DisputeResolved, staffUserId);
        await audit.RecordAsync(staffUserId, "dispute.finish_money", nameof(Dispute), dispute.Id, new { dispute.Outcome });
    }

    /// <summary>
    /// Saving the resolution is the gate: row versions on the dispute (and the load) let exactly one of two racing
    /// staff past it, before any money moves. The loser gets already_handled naming the winner.
    /// </summary>
    private async Task SaveResolutionAsync(Dispute dispute)
    {
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            var winner = await db.Disputes.AsNoTracking().SingleAsync(d => d.Id == dispute.Id);
            throw await AlreadyHandledException.ByAsync(db, winner.ResolvedBy, winner.ResolvedAt);
        }
    }

    /// <summary>Shipper members plus every member of the awarded carrier.</summary>
    private async Task<HashSet<Guid>> PartiesAsync(Load load)
    {
        var parties = (await shippers.MemberUserIdsAsync(load.ShipperOrgId)).ToHashSet();
        if (load.AwardedBidId is { } bidId)
        {
            var carrierId = await db.Bids.Where(b => b.Id == bidId).Select(b => b.CarrierId).SingleAsync();
            parties.UnionWith(await db.CarrierMembers.Where(m => m.CarrierId == carrierId).Select(m => m.UserId).ToListAsync());
        }
        return parties;
    }
}

public static class DisputeEndpoints
{
    public static IEndpointRouteBuilder MapDisputes(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/loads/{loadId:guid}/disputes").RequireAuthorization();

        g.MapPost("/", async (Guid loadId, HttpRequest request, ICurrentUser me, IDisputeService disputes) =>
        {
            var form = await request.ReadFormAsync();
            var id = await disputes.OpenAsync(loadId, me.UserId, form["reason"].ToString(), form["description"].ToString(), form.Files.GetFiles("photos"));
            return Results.Created($"/loads/{loadId}/disputes/{id}", new { id });
        }).DisableAntiforgery();

        g.MapGet("/", async (Guid loadId, ICurrentUser me, AppDbContext db, ILoadService loads) =>
        {
            var load = await db.Loads.AsNoTracking().SingleOrDefaultAsync(l => l.Id == loadId) ?? throw new NotFoundException();
            var isShipper = await db.ShipperMembers.AnyAsync(m => m.ShipperOrgId == load.ShipperOrgId && m.UserId == me.UserId);
            var carrierId = load.AwardedBidId is { } b ? await db.Bids.Where(x => x.Id == b).Select(x => (Guid?)x.CarrierId).SingleAsync() : null;
            var isCarrier = carrierId is not null && await db.CarrierMembers.AnyAsync(m => m.CarrierId == carrierId && m.UserId == me.UserId);
            if (!isShipper && !isCarrier) throw new NotFoundException();
            return Results.Ok(await db.Disputes.AsNoTracking().Where(d => d.LoadId == loadId).OrderBy(d => d.CreatedAt)
                .Select(d => new { d.Id, d.Reason, d.Description, status = d.Status.ToString(), outcome = d.Outcome.ToString(), d.ResolutionNote, d.CreatedAt, d.ResolvedAt })
                .ToListAsync());
        });

        return app;
    }
}

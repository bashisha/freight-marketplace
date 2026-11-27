using Freight.Api.Modules.Accounts;
using Freight.Api.Modules.Carriers;
using Freight.Api.Shared;
using Freight.Api.Shared.Audit;
using Freight.Api.Shared.Files;
using Freight.Api.Shared.Settings;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Modules.Verification;

public record PayoutAccountRequest(PayoutKind Kind, string? BankCode, string AccountNumber, string AccountName, string OtpCode);

public interface IVerificationService
{
    Task<Guid> UploadAsync(Guid userId, DocumentType type, DateOnly? expiresOn, Guid? truckId, IFormFile file);
    Task ReviewDocumentAsync(Guid documentId, bool approve, string? reason, Guid staffUserId);
    /// <summary>A signed read URL; 404 unless the actor may see the document. Every read is audited.</summary>
    Task<Uri> GetDocumentUrlAsync(Guid documentId, Guid actorUserId, bool asStaff);
    Task RequestPayoutOtpAsync(Guid userId);
    Task<Guid> SubmitPayoutAccountAsync(Guid userId, PayoutAccountRequest req);
    Task ReviewPayoutAccountAsync(Guid payoutAccountId, bool approve, string? reason, Guid staffUserId);
}

public interface IPayoutAccountService
{
    /// <summary>The account payouts go to right now: the latest approved one whose hold has passed.</summary>
    Task<PayoutAccount?> GetActiveAsync(Guid carrierId);
}

public interface IEligibilityService
{
    Task<EligibilityResult> CheckAsync(Guid placerUserId, Guid driverUserId, Guid truckId, Guid? requiredTruckTypeId = null, decimal? weightTonnes = null);
}

public static class LocalDate
{
    /// <summary>Ethiopia is UTC+3 with no daylight saving; document expiry is judged by the local calendar day.</summary>
    public static readonly TimeSpan EastAfrica = TimeSpan.FromHours(3);
    public static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(EastAfrica).DateTime);
}

public class VerificationService(AppDbContext db, IFileStore files, ICarrierService carriers, IOtpService otp,
    IAuditLog audit, ISettingsService settings, Notifications.INotifier notifier, TimeProvider clock) : IVerificationService, IPayoutAccountService, IEligibilityService
{
    private static DomainException Unprocessable(string code, string message) => new(code, message, StatusCodes.Status422UnprocessableEntity);

    public async Task<Guid> UploadAsync(Guid userId, DocumentType type, DateOnly? expiresOn, Guid? truckId, IFormFile file)
    {
        FileRules.Validate(file, FileRules.DocumentTypes);
        if (type is DocumentType.DriverLicense or DocumentType.TruckInsurance && expiresOn is null)
            throw Unprocessable("expiry_required", "Enter the expiry date shown on the document.");
        if (expiresOn is { } exp && exp < LocalDate.Today(clock))
            throw Unprocessable("document_expired", "This document has already expired.");

        var doc = new Document { Type = type, OwnerUserId = userId, ExpiresOn = expiresOn, Status = DocStatus.Pending };
        switch (type)
        {
            case DocumentType.NationalId or DocumentType.DriverLicense:
                doc.CarrierId = (await carriers.MembershipAsync(userId))?.CarrierId;
                break;
            case DocumentType.TruckRegistration or DocumentType.TruckInsurance:
                if (truckId is null) throw Unprocessable("truck_required", "Choose the truck this document is for.");
                var member = await carriers.RequireMemberAsync(userId);
                var truck = await db.Trucks.SingleOrDefaultAsync(t => t.Id == truckId && t.CarrierId == member.CarrierId) ?? throw new NotFoundException();
                if (!member.IsOwner) throw new ForbiddenException("Only the carrier owner can upload truck documents.");
                doc.CarrierId = truck.CarrierId;
                doc.TruckId = truck.Id;
                break;
            case DocumentType.BusinessLicense:
                doc.CarrierId = (await carriers.RequireOwnerAsync(userId)).CarrierId;
                break;
        }

        await using (var stream = file.OpenReadStream())
            doc.FileKey = await files.SaveAsync(stream, file.ContentType, $"documents/{type}");
        db.Documents.Add(doc);
        await db.SaveChangesAsync();
        return doc.Id;
    }

    public async Task ReviewDocumentAsync(Guid documentId, bool approve, string? reason, Guid staffUserId)
    {
        var doc = await db.Documents.SingleOrDefaultAsync(d => d.Id == documentId) ?? throw new NotFoundException();
        if (doc.Status != DocStatus.Pending) throw await AlreadyHandledException.ByAsync(db, doc.ReviewedBy, doc.ReviewedAt);
        if (!approve && string.IsNullOrWhiteSpace(reason))
            throw Unprocessable("reason_required", "Give a reason so the user knows what to fix.");
        doc.Status = approve ? DocStatus.Approved : DocStatus.Rejected;
        doc.RejectReason = approve ? null : reason!.Trim();
        doc.ReviewedBy = staffUserId;
        doc.ReviewedAt = clock.GetUtcNow();
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            var winner = await db.Documents.AsNoTracking().SingleAsync(d => d.Id == documentId);
            throw await AlreadyHandledException.ByAsync(db, winner.ReviewedBy, winner.ReviewedAt);
        }
        await audit.RecordAsync(staffUserId, approve ? "document.approve" : "document.reject", nameof(Document), doc.Id, new { reason });
        await notifier.NotifyAsync(doc.OwnerUserId, approve ? Notifications.NotificationType.DocumentApproved : Notifications.NotificationType.DocumentRejected,
            new Dictionary<string, string> { ["documentId"] = doc.Id.ToString(), ["type"] = doc.Type.ToString() });
    }

    public async Task<Uri> GetDocumentUrlAsync(Guid documentId, Guid actorUserId, bool asStaff)
    {
        var doc = await db.Documents.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId) ?? throw new NotFoundException();
        if (!asStaff && doc.OwnerUserId != actorUserId)
        {
            var member = await carriers.MembershipAsync(actorUserId);
            if (member is null || !member.IsOwner || member.CarrierId != doc.CarrierId) throw new NotFoundException();
            var carrierDocument = doc.TruckId is not null || doc.Type == DocumentType.BusinessLicense;
            if (!carrierDocument && !await db.CarrierMembers.AnyAsync(m => m.CarrierId == member.CarrierId && m.UserId == doc.OwnerUserId))
                throw new NotFoundException(); // the person has left this carrier
        }
        await audit.RecordAsync(actorUserId, "document.read", nameof(Document), doc.Id, new { asStaff });
        return await files.GetReadUrlAsync(doc.FileKey, TimeSpan.FromMinutes(5));
    }

    public async Task RequestPayoutOtpAsync(Guid userId)
    {
        await carriers.RequireOwnerAsync(userId);
        var phone = await db.Users.Where(u => u.Id == userId).Select(u => u.PhoneNumber).SingleAsync();
        await otp.RequestAsync(phone!, OtpPurpose.PayoutAccountChange);
    }

    public async Task<Guid> SubmitPayoutAccountAsync(Guid userId, PayoutAccountRequest req)
    {
        var owner = await carriers.RequireOwnerAsync(userId);
        var phone = await db.Users.Where(u => u.Id == userId).Select(u => u.PhoneNumber).SingleAsync();
        if (!await otp.VerifyAsync(phone!, req.OtpCode, OtpPurpose.PayoutAccountChange))
            throw new DomainException("otp_invalid", "That code is wrong or has expired.", StatusCodes.Status401Unauthorized);
        if (string.IsNullOrWhiteSpace(req.AccountName))
            throw Unprocessable("account_name_required", "Enter the name on the account.");

        var account = new PayoutAccount { CarrierId = owner.CarrierId, Kind = req.Kind, AccountName = req.AccountName.Trim(), Status = DocStatus.Pending };
        if (req.Kind == PayoutKind.Telebirr)
        {
            account.BankCode = "telebirr";
            account.AccountNumber = PhoneNumber.NormalizeOrThrow(req.AccountNumber);
        }
        else
        {
            var number = new string((req.AccountNumber ?? "").Where(char.IsAsciiDigit).ToArray());
            if (string.IsNullOrWhiteSpace(req.BankCode)) throw Unprocessable("bank_code_required", "Choose the bank.");
            if (number.Length is < 6 or > 20) throw Unprocessable("account_number_invalid", "Enter the bank account number.");
            account.BankCode = req.BankCode.Trim();
            account.AccountNumber = number;
        }
        db.PayoutAccounts.Add(account);
        await db.SaveChangesAsync();
        await audit.RecordAsync(userId, "payout_account.submit", nameof(PayoutAccount), account.Id, new { account.Kind, account.BankCode });
        return account.Id;
    }

    public async Task ReviewPayoutAccountAsync(Guid payoutAccountId, bool approve, string? reason, Guid staffUserId)
    {
        var account = await db.PayoutAccounts.SingleOrDefaultAsync(a => a.Id == payoutAccountId) ?? throw new NotFoundException();
        if (account.Status != DocStatus.Pending) throw await AlreadyHandledException.ByAsync(db, account.ReviewedBy, account.ReviewedAt);
        if (!approve && string.IsNullOrWhiteSpace(reason))
            throw Unprocessable("reason_required", "Give a reason so the owner knows what to fix.");
        var now = clock.GetUtcNow();
        account.Status = approve ? DocStatus.Approved : DocStatus.Rejected;
        account.RejectReason = approve ? null : reason!.Trim();
        account.ReviewedBy = staffUserId;
        account.ReviewedAt = now;
        if (approve)
        {
            // A replacement account only takes effect after a hold, so a hijacked account can't redirect payouts at once.
            var hasPrevious = await db.PayoutAccounts.AnyAsync(a => a.CarrierId == account.CarrierId && a.Id != account.Id && a.Status == DocStatus.Approved);
            account.ActiveFrom = hasPrevious ? now.AddHours((await settings.GetAsync()).PayoutAccountHoldHours) : now;
        }
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            var winner = await db.PayoutAccounts.AsNoTracking().SingleAsync(a => a.Id == payoutAccountId);
            throw await AlreadyHandledException.ByAsync(db, winner.ReviewedBy, winner.ReviewedAt);
        }
        await audit.RecordAsync(staffUserId, approve ? "payout_account.approve" : "payout_account.reject", nameof(PayoutAccount), account.Id, new { reason, account.ActiveFrom });
    }

    public async Task<PayoutAccount?> GetActiveAsync(Guid carrierId)
    {
        var now = clock.GetUtcNow();
        return await db.PayoutAccounts.AsNoTracking()
            .Where(a => a.CarrierId == carrierId && a.Status == DocStatus.Approved && a.ActiveFrom <= now)
            .OrderByDescending(a => a.ActiveFrom).FirstOrDefaultAsync();
    }

    public async Task<EligibilityResult> CheckAsync(Guid placerUserId, Guid driverUserId, Guid truckId, Guid? requiredTruckTypeId = null, decimal? weightTonnes = null)
    {
        var placer = await carriers.MembershipAsync(placerUserId);
        if (placer is null) return new EligibilityResult(false, ["placer_cannot_bid"]);
        var carrier = placer.Carrier!;
        var driver = await db.CarrierMembers.AsNoTracking().SingleOrDefaultAsync(m => m.UserId == driverUserId);
        var truck = await db.Trucks.AsNoTracking().SingleOrDefaultAsync(t => t.Id == truckId);
        var userIds = new[] { carrier.OwnerUserId, driverUserId, placerUserId };
        var suspended = await db.Users.Where(u => userIds.Contains(u.Id) && u.IsSuspended).Select(u => u.Id).ToListAsync();
        var docs = await db.Documents.AsNoTracking()
            .Where(d => d.Status == DocStatus.Approved && (userIds.Contains(d.OwnerUserId) || d.TruckId == truckId))
            .Select(d => new DocInfo(d.Type, d.Status, d.ExpiresOn, d.OwnerUserId, d.TruckId))
            .ToListAsync();

        MemberInfo Info(CarrierMember m) => new(m.UserId, m.CarrierId, m.IsOwner, m.IsDriver, m.CanBid, suspended.Contains(m.UserId));
        // Truck documents count only for that truck; business licences only when uploaded for this carrier.
        docs = docs.Where(d => d.TruckId is null || d.TruckId == truckId).ToList();

        return BidEligibility.Check(new EligibilityInput(
            carrier.Id, carrier.IsCompany, carrier.OwnerUserId,
            Info(placer), driver is null ? null : Info(driver),
            truck is null ? null : new TruckInfo(truck.Id, truck.CarrierId, truck.TruckTypeId, truck.CapacityTonnes),
            docs, requiredTruckTypeId, weightTonnes, carrier.IsSuspended, truck?.IsSuspended == true), LocalDate.Today(clock));
    }
}

namespace Freight.Api.Modules.Verification;

public enum DocumentType { NationalId, DriverLicense, TruckRegistration, TruckInsurance, BusinessLicense }
public enum DocStatus { Pending, Approved, Rejected }

public record DocInfo(DocumentType Type, DocStatus Status, DateOnly? ExpiresOn, Guid OwnerUserId, Guid? TruckId);
public record MemberInfo(Guid UserId, Guid CarrierId, bool IsOwner, bool IsDriver, bool CanBid, bool Suspended);
public record TruckInfo(Guid Id, Guid CarrierId, Guid TruckTypeId, decimal CapacityTonnes);

/// <param name="Placer">The person placing the bid.</param>
/// <param name="Driver">The driver named on the bid (who will drive).</param>
/// <param name="RequiredTruckTypeId">The load's required truck type, when checking against a load.</param>
public record EligibilityInput(
    Guid CarrierId, bool CarrierIsCompany, Guid OwnerUserId,
    MemberInfo? Placer, MemberInfo? Driver, TruckInfo? Truck,
    IReadOnlyList<DocInfo> Documents, Guid? RequiredTruckTypeId = null, decimal? WeightTonnes = null,
    bool CarrierSuspended = false, bool TruckSuspended = false);

public record EligibilityResult(bool Ok, IReadOnlyList<string> Reasons);

/// <summary>
/// Whether a carrier may bid with a given placer, driver and truck. Pure: expiry is compared to <c>today</c>,
/// so an expired document stops bidding the day after it expires without any background job.
/// </summary>
public static class BidEligibility
{
    public static EligibilityResult Check(EligibilityInput input, DateOnly today)
    {
        var reasons = new List<string>();
        var docs = input.Documents;

        bool HasApproved(DocumentType type, Func<DocInfo, bool> match, bool needsExpiry = false) =>
            docs.Any(d => d.Type == type && d.Status == DocStatus.Approved && match(d)
                          && (!needsExpiry || (d.ExpiresOn is { } exp && exp >= today)));

        var ownerVerified = HasApproved(DocumentType.NationalId, d => d.OwnerUserId == input.OwnerUserId)
                            && (!input.CarrierIsCompany || HasApproved(DocumentType.BusinessLicense, d => d.OwnerUserId == input.OwnerUserId));
        if (!ownerVerified) reasons.Add("owner_not_verified");

        var placer = input.Placer;
        if (placer is null || placer.CarrierId != input.CarrierId || !(placer.IsOwner || placer.CanBid))
            reasons.Add("placer_cannot_bid");

        var driver = input.Driver;
        if (driver is null || driver.CarrierId != input.CarrierId || !driver.IsDriver)
        {
            reasons.Add("driver_not_member");
        }
        else
        {
            if (!HasApproved(DocumentType.DriverLicense, d => d.OwnerUserId == driver.UserId, needsExpiry: true))
                reasons.Add("driver_license_missing_or_expired");
            if (!HasApproved(DocumentType.NationalId, d => d.OwnerUserId == driver.UserId))
                reasons.Add("driver_id_missing");
        }

        var truck = input.Truck;
        if (truck is null || truck.CarrierId != input.CarrierId)
        {
            reasons.Add("truck_not_in_carrier");
        }
        else
        {
            if (!HasApproved(DocumentType.TruckRegistration, d => d.TruckId == truck.Id))
                reasons.Add("truck_registration_missing");
            if (!HasApproved(DocumentType.TruckInsurance, d => d.TruckId == truck.Id, needsExpiry: true))
                reasons.Add("truck_insurance_missing_or_expired");
            if (input.RequiredTruckTypeId is { } required && required != truck.TruckTypeId)
                reasons.Add("truck_type_mismatch");
            if (input.WeightTonnes is { } weight && weight > truck.CapacityTonnes)
                reasons.Add("capacity_insufficient");
        }

        if (placer?.Suspended == true || driver?.Suspended == true) reasons.Add("user_suspended");
        if (input.CarrierSuspended) reasons.Add("carrier_suspended");
        if (input.TruckSuspended) reasons.Add("truck_suspended");

        return new EligibilityResult(reasons.Count == 0, reasons);
    }
}

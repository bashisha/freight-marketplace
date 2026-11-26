using Freight.Api.Modules.Verification;

namespace Freight.Api.Tests.Verification;

public class BidEligibilityTests
{
    private static readonly DateOnly Today = new(2026, 12, 1);
    private static readonly Guid CarrierId = Guid.NewGuid();
    private static readonly Guid OwnerId = Guid.NewGuid();
    private static readonly Guid DriverId = Guid.NewGuid();
    private static readonly Guid TruckId = Guid.NewGuid();
    private static readonly Guid Flatbed = Guid.NewGuid();
    private static readonly Guid Tanker = Guid.NewGuid();

    private static MemberInfo Owner(bool driver = false, bool suspended = false) => new(OwnerId, CarrierId, true, driver, true, suspended);
    private static MemberInfo Driver(bool canBid = false, bool suspended = false) => new(DriverId, CarrierId, false, true, canBid, suspended);
    private static TruckInfo Truck(Guid? carrier = null) => new(TruckId, carrier ?? CarrierId, Flatbed, 8m);

    private static List<DocInfo> AllDocs(Guid driverId, DateOnly? licenseExpiry = null, DateOnly? insuranceExpiry = null) =>
    [
        new(DocumentType.NationalId, DocStatus.Approved, null, OwnerId, null),
        new(DocumentType.NationalId, DocStatus.Approved, null, driverId, null),
        new(DocumentType.DriverLicense, DocStatus.Approved, licenseExpiry ?? Today.AddYears(1), driverId, null),
        new(DocumentType.TruckRegistration, DocStatus.Approved, null, OwnerId, TruckId),
        new(DocumentType.TruckInsurance, DocStatus.Approved, insuranceExpiry ?? Today.AddMonths(6), OwnerId, TruckId),
    ];

    private static EligibilityInput Input(MemberInfo? placer = null, MemberInfo? driver = null, TruckInfo? truck = null,
        List<DocInfo>? docs = null, bool company = false, Guid? requiredType = null, decimal? weight = null) =>
        new(CarrierId, company, OwnerId, placer ?? Owner(), driver ?? Driver(), truck ?? Truck(),
            docs ?? AllDocs(DriverId), requiredType, weight);

    private static void AssertOnly(string reason, EligibilityInput input)
    {
        var r = BidEligibility.Check(input, Today);
        Assert.False(r.Ok);
        Assert.Equal([reason], r.Reasons);
    }

    [Fact]
    public void AllVerified_Ok()
    {
        var r = BidEligibility.Check(Input(requiredType: Flatbed, weight: 8m), Today);
        Assert.True(r.Ok);
        Assert.Empty(r.Reasons);
    }

    [Fact]
    public void OwnerNotVerified() =>
        AssertOnly("owner_not_verified", Input(docs: AllDocs(DriverId).Where(d => !(d.Type == DocumentType.NationalId && d.OwnerUserId == OwnerId)).ToList()));

    [Fact]
    public void CompanyWithoutBusinessLicense_OwnerNotVerified() => AssertOnly("owner_not_verified", Input(company: true));

    [Fact]
    public void CompanyWithBusinessLicense_Ok()
    {
        var docs = AllDocs(DriverId);
        docs.Add(new(DocumentType.BusinessLicense, DocStatus.Approved, null, OwnerId, null));
        Assert.True(BidEligibility.Check(Input(company: true, docs: docs), Today).Ok);
    }

    [Fact]
    public void DriverWithoutBidPermission_PlacerCannotBid() => AssertOnly("placer_cannot_bid", Input(placer: Driver(canBid: false)));

    [Fact]
    public void DriverWithBidPermission_Ok() => Assert.True(BidEligibility.Check(Input(placer: Driver(canBid: true)), Today).Ok);

    [Fact]
    public void PlacerFromOtherCarrier_PlacerCannotBid() =>
        AssertOnly("placer_cannot_bid", Input(placer: new MemberInfo(Guid.NewGuid(), Guid.NewGuid(), true, false, true, false)));

    [Fact]
    public void NamedDriverNotADriver_DriverNotMember() =>
        AssertOnly("driver_not_member", Input(driver: Owner(driver: false), docs: AllDocs(OwnerId)));

    [Fact]
    public void LicenseMissing() =>
        AssertOnly("driver_license_missing_or_expired", Input(docs: AllDocs(DriverId).Where(d => d.Type != DocumentType.DriverLicense).ToList()));

    [Fact]
    public void LicensePendingOnly() =>
        AssertOnly("driver_license_missing_or_expired", Input(docs: AllDocs(DriverId)
            .Select(d => d.Type == DocumentType.DriverLicense ? d with { Status = DocStatus.Pending } : d).ToList()));

    [Fact]
    public void LicenseExpiresToday_StillValid() => Assert.True(BidEligibility.Check(Input(docs: AllDocs(DriverId, licenseExpiry: Today)), Today).Ok);

    [Fact]
    public void LicenseExpiredYesterday_Rejected() =>
        AssertOnly("driver_license_missing_or_expired", Input(docs: AllDocs(DriverId, licenseExpiry: Today.AddDays(-1))));

    [Fact]
    public void DriverIdMissing() =>
        AssertOnly("driver_id_missing", Input(docs: AllDocs(DriverId).Where(d => !(d.Type == DocumentType.NationalId && d.OwnerUserId == DriverId)).ToList()));

    [Fact]
    public void TruckFromOtherCarrier() => AssertOnly("truck_not_in_carrier", Input(truck: Truck(Guid.NewGuid())));

    [Fact]
    public void TruckRegistrationMissing() =>
        AssertOnly("truck_registration_missing", Input(docs: AllDocs(DriverId).Where(d => d.Type != DocumentType.TruckRegistration).ToList()));

    [Fact]
    public void InsuranceExpired() =>
        AssertOnly("truck_insurance_missing_or_expired", Input(docs: AllDocs(DriverId, insuranceExpiry: Today.AddDays(-1))));

    [Fact]
    public void TruckTypeMismatch() => AssertOnly("truck_type_mismatch", Input(requiredType: Tanker));

    [Fact]
    public void CapacityInsufficient() => AssertOnly("capacity_insufficient", Input(requiredType: Flatbed, weight: 8.5m));

    [Fact]
    public void SuspendedDriver() => AssertOnly("user_suspended", Input(driver: Driver(suspended: true)));

    [Fact]
    public void SuspendedCarrier() => AssertOnly("carrier_suspended", Input() with { CarrierSuspended = true });

    [Fact]
    public void SuspendedTruck() => AssertOnly("truck_suspended", Input() with { TruckSuspended = true });

    [Fact]
    public void OwnerDriverPlacingOwnBid_Ok() =>
        Assert.True(BidEligibility.Check(Input(placer: Owner(driver: true), driver: Owner(driver: true), docs: AllDocs(OwnerId)), Today).Ok);

    [Fact]
    public void SeveralProblems_AllReported()
    {
        var r = BidEligibility.Check(Input(placer: Driver(canBid: false), requiredType: Tanker, weight: 20m), Today);
        Assert.Equal(["placer_cannot_bid", "truck_type_mismatch", "capacity_insufficient"], r.Reasons);
    }
}

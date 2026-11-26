using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Carriers;

namespace Freight.Api.IntegrationTests.Loads;

public static class Places
{
    public static readonly (double Lat, double Lng) Mekelle = (13.4967, 39.4753);
    public static readonly (double Lat, double Lng) Adigrat = (14.2770, 39.4620);
    public static readonly (double Lat, double Lng) Wukro = (13.7833, 39.6000);
    public static readonly (double Lat, double Lng) Axum = (14.1211, 38.7247);
    public static readonly (double Lat, double Lng) Nairobi = (-1.2921, 36.8219);
}

public record LoadView(Guid Id, string Status, string PickupLandmark, string DropoffLandmark, double DistanceKm, decimal WeightTonnes,
    string CargoTypeCode, string RequiredTruckTypeCode, decimal? TargetPrice, DateTimeOffset BidDeadline, DateTimeOffset PickupWindowStart,
    Guid? AwardedBidId);

public static class LoadSetup
{
    /// <summary>A valid load request: Mekelle → Adigrat, 6 t of grain on a flatbed, pickup in 2 days, bidding closes in 1 day.</summary>
    public static Dictionary<string, object?> Request(ApiFactory f, Action<Dictionary<string, object?>>? change = null)
    {
        var now = f.Clock.GetUtcNow();
        var req = new Dictionary<string, object?>
        {
            ["pickupLat"] = Places.Mekelle.Lat, ["pickupLng"] = Places.Mekelle.Lng, ["pickupLandmark"] = "Behind Mekelle bus station",
            ["dropoffLat"] = Places.Adigrat.Lat, ["dropoffLng"] = Places.Adigrat.Lng, ["dropoffLandmark"] = "Adigrat grain market",
            ["cargoTypeCode"] = "grain", ["weightTonnes"] = 6m, ["requiredTruckTypeCode"] = "flatbed",
            ["pickupWindowStart"] = now.AddDays(2), ["pickupWindowEnd"] = now.AddDays(2).AddHours(6),
            ["targetPrice"] = null, ["bidDeadline"] = now.AddDays(1), ["notes"] = "Bags of teff", ["publish"] = true,
        };
        change?.Invoke(req);
        return req;
    }

    public static async Task<Guid> PostAsync(ApiFactory f, HttpClient shipper, Action<Dictionary<string, object?>>? change = null)
    {
        var res = await shipper.PostAsJsonAsync("/loads", Request(f, change));
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<IdResponse>())!.Id;
    }

    public static Action<Dictionary<string, object?>> PickupAt((double Lat, double Lng) place) => r =>
    {
        r["pickupLat"] = place.Lat;
        r["pickupLng"] = place.Lng;
    };
}

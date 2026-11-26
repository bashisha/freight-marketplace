using System.Net;
using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Carriers;

namespace Freight.Api.IntegrationTests.Loads;

public class LoadSearchTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly (double Lat, double Lng) AddisAbaba = (9.0300, 38.7400);

    private record SearchItem(Guid LoadId, double DistanceToPickupKm, string PickupLandmark, string DropoffLandmark, double DistanceKm,
        string Cargo, decimal WeightTonnes, string RequiredTruckType, DateTimeOffset PickupWindowStart, decimal? TargetPrice, DateTimeOffset BidDeadline);
    private record SearchResult(List<SearchItem> Items, DateTimeOffset LastUpdated);

    private async Task<List<SearchItem>> SearchAsync(HttpClient client, string query)
    {
        var res = await client.GetAsync($"/loads/nearby?{query}&pageSize=50");
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<SearchResult>())!.Items;
    }

    private static string At((double Lat, double Lng) p) => $"lat={p.Lat}&lng={p.Lng}";

    [Fact]
    public async Task Search_UsesRealTigrayDistances()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var wukroLoad = await LoadSetup.PostAsync(factory, shipper, LoadSetup.PickupAt(Places.Wukro));
        var adigratLoad = await LoadSetup.PostAsync(factory, shipper, r =>
        {
            LoadSetup.PickupAt(Places.Adigrat)(r);
            r["dropoffLat"] = Places.Mekelle.Lat;
            r["dropoffLng"] = Places.Mekelle.Lng;
        });
        var carrier = await CarrierSetup.CreateCarrierAsync(factory);

        var items = await SearchAsync(carrier.Client, $"{At(Places.Mekelle)}&radiusKm=80");

        Assert.Contains(items, i => i.LoadId == wukroLoad);
        Assert.DoesNotContain(items, i => i.LoadId == adigratLoad);
        Assert.InRange(items.Single(i => i.LoadId == wukroLoad).DistanceToPickupKm, 30, 38);
    }

    [Fact]
    public async Task Search_DefaultRadiusIs80Km_AndSortedByDistance()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var near = await LoadSetup.PostAsync(factory, shipper, LoadSetup.PickupAt(Places.Mekelle));
        var wukro = await LoadSetup.PostAsync(factory, shipper, LoadSetup.PickupAt(Places.Wukro));
        var adigrat = await LoadSetup.PostAsync(factory, shipper, LoadSetup.PickupAt(Places.Adigrat));
        var carrier = await CarrierSetup.CreateCarrierAsync(factory);

        var ids = (await SearchAsync(carrier.Client, At(Places.Mekelle))).Select(i => i.LoadId).ToList();

        Assert.DoesNotContain(adigrat, ids);
        Assert.True(ids.IndexOf(near) < ids.IndexOf(wukro));
    }

    [Fact]
    public async Task Search_RadiusClampedToMaxAndMin()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var addis = await LoadSetup.PostAsync(factory, shipper, LoadSetup.PickupAt(AddisAbaba));
        var wukro = await LoadSetup.PostAsync(factory, shipper, LoadSetup.PickupAt(Places.Wukro));
        var here = await LoadSetup.PostAsync(factory, shipper, LoadSetup.PickupAt(Places.Mekelle));
        var carrier = await CarrierSetup.CreateCarrierAsync(factory);

        var wide = (await SearchAsync(carrier.Client, $"{At(Places.Mekelle)}&radiusKm=5000")).Select(i => i.LoadId).ToList();
        Assert.DoesNotContain(addis, wide); // ~650 km away; max radius is 200
        Assert.Contains(wukro, wide);

        var tiny = (await SearchAsync(carrier.Client, $"{At(Places.Mekelle)}&radiusKm=1")).Select(i => i.LoadId).ToList();
        Assert.Contains(here, tiny);        // min radius is 10 km
        Assert.DoesNotContain(wukro, tiny);
    }

    [Fact]
    public async Task Search_TruckFilter_ExcludesWrongTypeAndOverweight()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var fits = await LoadSetup.PostAsync(factory, shipper, r => r["weightTonnes"] = 6m);
        var tanker = await LoadSetup.PostAsync(factory, shipper, r => r["requiredTruckTypeCode"] = "tanker");
        var heavy = await LoadSetup.PostAsync(factory, shipper, r => r["weightTonnes"] = 10m);
        var carrier = await CarrierSetup.CreateCarrierAsync(factory);
        var truckId = await CarrierSetup.AddTruckAsync(carrier, "flatbed", 8);

        var ids = (await SearchAsync(carrier.Client, $"{At(Places.Mekelle)}&truckId={truckId}")).Select(i => i.LoadId).ToList();

        Assert.Contains(fits, ids);
        Assert.DoesNotContain(tanker, ids);
        Assert.DoesNotContain(heavy, ids);
    }

    [Fact]
    public async Task Search_ExcludesPastDeadlineAndNonOpen()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var soon = await LoadSetup.PostAsync(factory, shipper, r => r["bidDeadline"] = factory.Clock.GetUtcNow().AddHours(1));
        var later = await LoadSetup.PostAsync(factory, shipper);
        var draft = await LoadSetup.PostAsync(factory, shipper, r => r["publish"] = false);
        var cancelled = await LoadSetup.PostAsync(factory, shipper);
        await shipper.PostAsync($"/loads/{cancelled}/cancel", null);

        factory.Clock.Advance(TimeSpan.FromHours(2));
        var carrier = await CarrierSetup.CreateCarrierAsync(factory); // signed in after the clock moved, so its token is fresh
        var ids = (await SearchAsync(carrier.Client, At(Places.Mekelle))).Select(i => i.LoadId).ToList();

        Assert.Contains(later, ids);
        Assert.DoesNotContain(soon, ids);
        Assert.DoesNotContain(draft, ids);
        Assert.DoesNotContain(cancelled, ids);
    }

    [Fact]
    public async Task Search_UsesTruckLastLocation_WhenNoCoords()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var axumLoad = await LoadSetup.PostAsync(factory, shipper, LoadSetup.PickupAt(Places.Axum));
        var carrier = await CarrierSetup.CreateCarrierAsync(factory, ownerAlsoDrives: true);
        var truckId = await CarrierSetup.AddTruckAsync(carrier);

        var noLocation = await carrier.Client.GetAsync($"/loads/nearby?truckId={truckId}");
        Assert.Equal(HttpStatusCode.BadRequest, noLocation.StatusCode);
        Assert.Contains("no_location", await noLocation.Content.ReadAsStringAsync());

        await carrier.Client.PostAsJsonAsync("/me/location", new { lat = Places.Axum.Lat + 0.05, lng = Places.Axum.Lng, truckId });
        var ids = (await SearchAsync(carrier.Client, $"truckId={truckId}")).Select(i => i.LoadId).ToList();
        Assert.Contains(axumLoad, ids);
    }

    [Fact]
    public async Task Search_ShipperOnlyUser_Forbidden()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        Assert.Equal(HttpStatusCode.Forbidden, (await shipper.GetAsync($"/loads/nearby?{At(Places.Mekelle)}")).StatusCode);
    }

    [Fact]
    public async Task Search_ReturnsDisplayFields()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var id = await LoadSetup.PostAsync(factory, shipper, r => r["targetPrice"] = 18000m);
        var carrier = await CarrierSetup.CreateCarrierAsync(factory);
        var item = (await SearchAsync(carrier.Client, At(Places.Mekelle))).Single(i => i.LoadId == id);
        Assert.Equal("grain", item.Cargo);
        Assert.Equal("flatbed", item.RequiredTruckType);
        Assert.Equal(18000m, item.TargetPrice);
        Assert.Equal("Adigrat grain market", item.DropoffLandmark);
    }
}

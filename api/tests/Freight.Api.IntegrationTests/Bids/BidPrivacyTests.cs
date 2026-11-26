using System.Net;
using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Carriers;
using Freight.Api.IntegrationTests.Loads;
using Freight.Api.IntegrationTests.Verification;

namespace Freight.Api.IntegrationTests.Bids;

public class BidPrivacyTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task BidPrivacy_OtherCarrierCannotSeeBid()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var a = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        var b = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        await BidSetup.PlaceAsync(a, loadId, 20000m);
        await BidSetup.PlaceAsync(b, loadId, 21000m);

        Assert.Equal(HttpStatusCode.NotFound, (await b.Client.GetAsync($"/loads/{loadId}/bids")).StatusCode);
        var mine = await b.Client.GetFromJsonAsync<BidView>($"/loads/{loadId}/my-bid");
        Assert.Equal(21000m, mine!.Amount);
        // Nothing about A's price leaks through the load view either.
        Assert.DoesNotContain("20000", await b.Client.GetStringAsync($"/loads/{loadId}"));
    }

    [Fact]
    public async Task BidPrivacy_NoBid_MyBid404()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var c = await CarrierSetup.CreateCarrierAsync(factory);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Client.GetAsync($"/loads/{loadId}/my-bid")).StatusCode);
    }

    [Fact]
    public async Task BidPrivacy_ShipperSeesAll_SortedByPrice()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var a = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        var b = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        var c = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        await BidSetup.PlaceAsync(a, loadId, 21000m);
        await BidSetup.PlaceAsync(b, loadId, 19000m);
        await BidSetup.PlaceAsync(c, loadId, 20000m);
        await c.Client.DeleteAsync($"/loads/{loadId}/my-bid"); // withdrawn bids aren't shown

        var bids = await shipper.GetFromJsonAsync<List<BidView>>($"/loads/{loadId}/bids?sort=price");
        Assert.Equal([19000m, 21000m], bids!.Select(x => x.Amount));
        var first = bids![0];
        Assert.Equal("flatbed", first.Truck.Type);
        Assert.Equal(8m, first.Truck.CapacityTonnes);
        Assert.True(first.Driver.Verified);
        Assert.Equal(0, first.Carrier.CompletedLoads);
    }

    [Fact]
    public async Task BidPrivacy_DriverOfSameCarrierSeesCarrierBid()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var a = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        var (driver, _) = await CarrierSetup.AddDriverAsync(factory, a.Owner, canBid: false);
        await BidSetup.PlaceAsync(a, loadId, 20000m);
        Assert.Equal(20000m, (await driver.GetFromJsonAsync<BidView>($"/loads/{loadId}/my-bid"))!.Amount);
    }

    [Fact]
    public async Task DriverWithBidPermission_BidsForCarrier()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var a = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        var (driver, driverId) = await CarrierSetup.AddDriverAsync(factory, a.Owner, canBid: true);
        await VerificationSetup.VerifyDriverAsync(factory, driver);
        var res = await driver.PutAsJsonAsync($"/loads/{loadId}/my-bid", new { amount = 18000m, truckId = a.TruckId, driverUserId = driverId });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var mine = await a.Client.GetFromJsonAsync<BidView>($"/loads/{loadId}/my-bid");
        Assert.Equal(driverId, mine!.Driver.UserId);
    }
}

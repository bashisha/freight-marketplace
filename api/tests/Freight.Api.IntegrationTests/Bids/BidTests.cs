using System.Net;
using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Carriers;
using Freight.Api.IntegrationTests.Loads;
using Freight.Api.IntegrationTests.Verification;
using Freight.Api.Modules.Bids;
using Freight.Api.Modules.Loads;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.IntegrationTests.Bids;

public class BidTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Quote_UsesCurrentSettings()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var carrier = await CarrierSetup.CreateCarrierAsync(factory);
        var q = await carrier.Client.GetFromJsonAsync<Quote>($"/loads/{loadId}/bid-quote?amount=20000");
        Assert.Equal(1600m, q!.Commission);
        Assert.Equal(18400m, q.Payout);
    }

    [Fact]
    public async Task PlaceBid_Eligible_Created()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var carrier = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        var res = await BidSetup.PutBidAsync(carrier, loadId, 18500m, "Can load tomorrow morning");
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var mine = await carrier.Client.GetFromJsonAsync<BidView>($"/loads/{loadId}/my-bid");
        Assert.Equal(18500m, mine!.Amount);
        Assert.Equal("Active", mine.Status);
        Assert.Equal("Can load tomorrow morning", mine.Note);
    }

    [Fact]
    public async Task PlaceBid_Ineligible_Returns409WithReasons()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper, r => r["requiredTruckTypeCode"] = "tanker");
        var carrier = await VerificationSetup.CreateVerifiedCarrierAsync(factory); // flatbed
        var res = await BidSetup.PutBidAsync(carrier, loadId, 18500m);
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        Assert.Contains("not_eligible", body);
        Assert.Contains("truck_type_mismatch", body);
    }

    [Fact]
    public async Task PlaceBid_UnverifiedCarrier_Rejected()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var owner = await CarrierSetup.CreateCarrierAsync(factory, ownerAlsoDrives: true);
        var truckId = await CarrierSetup.AddTruckAsync(owner);
        var res = await owner.Client.PutAsJsonAsync($"/loads/{loadId}/my-bid", new { amount = 15000m, truckId, driverUserId = owner.UserId });
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Contains("owner_not_verified", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SecondBidSameCarrier_UpdatesExisting()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var carrier = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        var first = await BidSetup.PlaceAsync(carrier, loadId, 20000m);
        var res = await BidSetup.PutBidAsync(carrier, loadId, 19000m);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(first, (await res.Content.ReadFromJsonAsync<IdResponse>())!.Id);
        await factory.WithDbAsync(async db =>
        {
            var bids = await db.Bids.Where(b => b.LoadId == loadId).ToListAsync();
            Assert.Equal(19000m, Assert.Single(bids).Amount);
        });
    }

    [Fact]
    public async Task Withdraw_ThenBidAgain_CreatesNewActiveBid()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var carrier = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        await BidSetup.PlaceAsync(carrier, loadId, 20000m);
        Assert.Equal(HttpStatusCode.NoContent, (await carrier.Client.DeleteAsync($"/loads/{loadId}/my-bid")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await BidSetup.PutBidAsync(carrier, loadId, 21000m)).StatusCode);
        await factory.WithDbAsync(async db =>
            Assert.Equal(1, await db.Bids.CountAsync(b => b.LoadId == loadId && b.Status == BidStatus.Active)));
    }

    [Fact]
    public async Task BidTooLow_Rejected()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var carrier = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await BidSetup.PutBidAsync(carrier, loadId, 0m)).StatusCode);
    }

    [Fact]
    public async Task BidChanges_AfterDeadlineOrAward_Rejected()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var soonLoad = await LoadSetup.PostAsync(factory, shipper, r => r["bidDeadline"] = factory.Clock.GetUtcNow().AddHours(1));
        var awardedLoad = await LoadSetup.PostAsync(factory, shipper);
        var carrier = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        await BidSetup.PlaceAsync(carrier, soonLoad, 20000m);
        var awardedBid = await BidSetup.PlaceAsync(carrier, awardedLoad, 20000m);

        // Award (Task 10 does this through the API; here we set the state directly).
        await factory.WithDbAsync(async db =>
        {
            var load = await db.Loads.SingleAsync(l => l.Id == awardedLoad);
            load.Status = LoadStatus.AwardedPaid;
            load.AwardedBidId = awardedBid;
            (await db.Bids.SingleAsync(b => b.Id == awardedBid)).Status = BidStatus.Awarded;
            await db.SaveChangesAsync();
        });
        var onAwarded = await BidSetup.PutBidAsync(carrier, awardedLoad, 15000m);
        Assert.Equal(HttpStatusCode.Conflict, onAwarded.StatusCode);
        Assert.Contains("bidding_closed", await onAwarded.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await carrier.Client.DeleteAsync($"/loads/{awardedLoad}/my-bid")).StatusCode);

        factory.Clock.Advance(TimeSpan.FromHours(2));
        carrier = await BidSetup.ReloginAsync(factory, carrier);
        var late = await BidSetup.PutBidAsync(carrier, soonLoad, 15000m);
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Contains("bidding_closed", await late.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await carrier.Client.DeleteAsync($"/loads/{soonLoad}/my-bid")).StatusCode);

        await factory.WithDbAsync(async db =>
        {
            var bid = await db.Bids.SingleAsync(b => b.Id == awardedBid);
            Assert.Equal(20000m, bid.Amount);
            Assert.Equal(BidStatus.Awarded, bid.Status);
        });
    }

    [Fact]
    public async Task CancelLoad_MarksBidsLost()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var carrier = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        var bidId = await BidSetup.PlaceAsync(carrier, loadId, 20000m);
        await shipper.PostAsync($"/loads/{loadId}/cancel", null);
        await factory.WithDbAsync(async db => Assert.Equal(BidStatus.Lost, (await db.Bids.SingleAsync(b => b.Id == bidId)).Status));
        // The bidder can still see the load they bid on.
        Assert.Equal(HttpStatusCode.OK, (await carrier.Client.GetAsync($"/loads/{loadId}")).StatusCode);
    }

    [Fact]
    public async Task Nearby_ShowsMyBidAmount()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var carrier = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        await BidSetup.PlaceAsync(carrier, loadId, 17500m);
        var json = await carrier.Client.GetStringAsync($"/loads/nearby?lat={Places.Mekelle.Lat}&lng={Places.Mekelle.Lng}&pageSize=50");
        Assert.Contains("\"myBidAmount\":17500", json);
    }

    [Fact]
    public async Task Eligibility_WithLoad_ChecksTypeAndWeight()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper, r => r["weightTonnes"] = 12m);
        var carrier = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        var json = await carrier.Client.GetStringAsync($"/me/eligibility?truckId={carrier.TruckId}&driverUserId={carrier.UserId}&loadId={loadId}");
        Assert.Contains("capacity_insufficient", json);
    }

    [Fact]
    public async Task MyLoads_IncludesActiveBidCount()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var a = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        var b = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        await BidSetup.PlaceAsync(a, loadId, 20000m);
        await BidSetup.PlaceAsync(b, loadId, 21000m);
        await b.Client.DeleteAsync($"/loads/{loadId}/my-bid");
        var json = await shipper.GetStringAsync("/loads/mine");
        Assert.Contains("\"bidCount\":1", json);
    }
}

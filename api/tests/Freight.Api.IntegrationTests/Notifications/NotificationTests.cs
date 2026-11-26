using System.Net;
using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Bids;
using Freight.Api.IntegrationTests.Carriers;
using Freight.Api.IntegrationTests.Delivery;
using Freight.Api.IntegrationTests.Loads;
using Freight.Api.IntegrationTests.Payments;
using Freight.Api.IntegrationTests.Verification;
using Freight.Api.Modules.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.IntegrationTests.Notifications;

public class NotificationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static async Task<string> RegisterDeviceAsync(HttpClient client)
    {
        var token = $"fcm-{Guid.NewGuid():N}";
        (await client.PostAsJsonAsync("/me/devices", new { token, platform = "android" })).EnsureSuccessStatusCode();
        return token;
    }

    private static async Task ShareLocationAsync(VerifiedCarrier c, (double Lat, double Lng) at) =>
        (await c.Client.PostAsJsonAsync("/me/location", new { lat = at.Lat, lng = at.Lng, truckId = c.TruckId })).EnsureSuccessStatusCode();

    [Fact]
    public async Task PublishLoad_NotifiesNearbyMatchingCarriersOnly()
    {
        var near = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        var far = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        var tanker = await VerificationSetup.CreateVerifiedCarrierAsync(factory, truckTypeCode: "tanker", capacityTonnes: 20);
        var (nearDriver, _) = await CarrierSetup.AddDriverAsync(factory, near.Owner, canBid: false);
        await ShareLocationAsync(near, Places.Wukro);
        await ShareLocationAsync(far, Places.Axum);
        await ShareLocationAsync(tanker, Places.Wukro);
        var nearToken = await RegisterDeviceAsync(near.Client);
        var nearDriverToken = await RegisterDeviceAsync(nearDriver);
        var farToken = await RegisterDeviceAsync(far.Client);
        var tankerToken = await RegisterDeviceAsync(tanker.Client);

        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);

        var push = Assert.Single(factory.Push.To(nearToken, NotificationType.NewNearbyLoad));
        Assert.Equal(loadId.ToString(), push.Data["loadId"]);
        Assert.Empty(factory.Push.To(nearDriverToken, NotificationType.NewNearbyLoad)); // can't bid
        Assert.Empty(factory.Push.To(farToken, NotificationType.NewNearbyLoad));
        Assert.Empty(factory.Push.To(tankerToken, NotificationType.NewNearbyLoad));
    }

    [Fact]
    public async Task PublishLoad_StaleTruckLocation_NotNotified()
    {
        var c = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        await ShareLocationAsync(c, Places.Wukro);
        var token = await RegisterDeviceAsync(c.Client);
        factory.Clock.Advance(TimeSpan.FromHours(25));
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        await LoadSetup.PostAsync(factory, shipper);
        Assert.Empty(factory.Push.To(token, NotificationType.NewNearbyLoad));
    }

    [Fact]
    public async Task NewBid_NotifiesShipper()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var token = await RegisterDeviceAsync(shipper);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var c = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        await BidSetup.PlaceAsync(c, loadId, 20000m);
        Assert.Single(factory.Push.To(token, NotificationType.NewBid));
    }

    [Fact]
    public async Task Award_PaidNotifiesWinnerPushAndSms_LosersPushOnly()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        var winnerToken = await RegisterDeviceAsync(s.A.Client);
        var loserToken = await RegisterDeviceAsync(s.B.Client);
        await AwardSetup.AwardAsync(s);
        await AwardSetup.WebhookAsync(factory, factory.Escrow.PayLatest(s.LoadId));

        Assert.Single(factory.Push.To(winnerToken, NotificationType.BidAwarded));
        Assert.Contains(factory.Sms.Sent, m => m.To == s.A.Owner.Phone && !m.Text.Contains("code"));
        var closed = Assert.Single(factory.Push.To(loserToken, NotificationType.LoadClosed));
        Assert.DoesNotContain("20000", closed.Body + string.Join(",", closed.Data.Values));
        Assert.DoesNotContain(factory.Sms.Sent, m => m.To == s.B.Owner.Phone && !m.Text.Contains("code"));
    }

    [Fact]
    public async Task PushFailure_DoesNotFailRequest()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        await RegisterDeviceAsync(shipper);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var c = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        factory.Push.Throw = true;
        try
        {
            Assert.Equal(HttpStatusCode.Created, (await BidSetup.PutBidAsync(c, loadId, 20000m)).StatusCode);
        }
        finally
        {
            factory.Push.Throw = false;
        }
    }

    [Fact]
    public async Task InvalidToken_IsRemoved()
    {
        var (shipper, userId) = await TestAuth.SignInAsync(factory);
        var token = await RegisterDeviceAsync(shipper);
        factory.Push.InvalidTokens[token] = true;
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var c = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        await BidSetup.PlaceAsync(c, loadId, 20000m);
        await factory.WithDbAsync(async db => Assert.False(await db.DeviceTokens.AnyAsync(d => d.Token == token)));
    }

    [Fact]
    public async Task CancelOpenLoad_NotifiesBidders()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        var c = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        var token = await RegisterDeviceAsync(c.Client);
        await BidSetup.PlaceAsync(c, loadId, 20000m);
        await shipper.PostAsync($"/loads/{loadId}/cancel", null);
        Assert.Single(factory.Push.To(token, NotificationType.LoadClosed));
    }

    [Fact]
    public async Task PayoutSent_SmsToOwner()
    {
        var s = await DeliverySetup.DeliveredAsync(factory);
        await VerificationSetup.AddApprovedPayoutAccountAsync(factory, s.A.Owner);
        await s.Shipper.PostAsync($"/loads/{s.LoadId}/confirm-delivery", null);
        Assert.Contains(factory.Sms.Sent, m => m.To == s.A.Owner.Phone && m.Text.Contains("18400"));
    }

    [Fact]
    public async Task Devices_RegisterTwice_OneRow_ThenDelete()
    {
        var (client, userId) = await TestAuth.SignInAsync(factory);
        var token = await RegisterDeviceAsync(client);
        (await client.PostAsJsonAsync("/me/devices", new { token, platform = "android" })).EnsureSuccessStatusCode();
        await factory.WithDbAsync(async db => Assert.Equal(1, await db.DeviceTokens.CountAsync(d => d.Token == token)));
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/me/devices/{token}")).StatusCode);
        await factory.WithDbAsync(async db => Assert.False(await db.DeviceTokens.AnyAsync(d => d.Token == token)));
    }
}

using System.Net;
using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Bids;
using Freight.Api.IntegrationTests.Delivery;
using Freight.Api.IntegrationTests.Loads;
using Freight.Api.IntegrationTests.Payments;
using Freight.Api.Modules.Bids;
using Freight.Api.Modules.Notifications;
using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.IntegrationTests.Admin;

/// <summary>
/// Owner decisions: suspending a person stops new work but lets awarded jobs finish; lock-out is the fraud option;
/// suspending a carrier or truck withdraws its open bids and tells the shippers (no reason given).
/// </summary>
public class SuspensionTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private record Withdrawn(int WithdrawnBids);
    private record ActiveJob(Guid LoadId, string Status, string PickupLandmark, string DropoffLandmark, string Role);
    private record Invite(Guid Id);

    private Task<HttpClient> Admin() => StaffUsers.SignInAsync(factory, Roles.Admin);
    private static object Reason(string r = "Fraud report") => new { reason = r };

    private async Task<BidStatus> BidStatusAsync(Guid bidId)
    {
        BidStatus st = default;
        await factory.WithDbAsync(async db => st = await db.Bids.Where(b => b.Id == bidId).Select(b => b.Status).SingleAsync());
        return st;
    }

    private async Task<string> RegisterDeviceAsync(HttpClient client)
    {
        var token = $"fcm-{Guid.NewGuid():N}";
        (await client.PostAsJsonAsync("/me/devices", new { token, platform = "android" })).EnsureSuccessStatusCode();
        return token;
    }

    [Fact]
    public async Task SuspendedDriver_CanStillDeliverAwardedJob()
    {
        var admin = await Admin();
        var s = await AwardSetup.PaidAsync(factory);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync($"/admin/users/{s.A.UserId}/suspend", Reason(""))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/admin/users/{s.A.UserId}/suspend", Reason())).StatusCode);

        await DeliverySetup.PickUpAsync(s);
        await DeliverySetup.DeliverAsync(factory, s);

        var other = await LoadSetup.PostAsync(factory, s.Shipper);
        var bid = await BidSetup.PutBidAsync(s.A, other, 15000m);
        Assert.Contains("user_suspended", await bid.Content.ReadAsStringAsync());
        Assert.False(bid.IsSuccessStatusCode);
    }

    [Fact]
    public async Task SuspendedUser_CannotPostLoad_OrAcceptInvitation()
    {
        var admin = await Admin();
        var (shipper, shipperId) = await TestAuth.SignInAsync(factory);
        await admin.PostAsJsonAsync($"/admin/users/{shipperId}/suspend", Reason());
        var post = await shipper.PostAsJsonAsync("/loads", LoadSetup.Request(factory));
        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        Assert.Contains("user_suspended", await post.Content.ReadAsStringAsync());

        var owner = await Carriers.CarrierSetup.CreateCarrierAsync(factory);
        var phone = TestAuth.NewPhone();
        (await owner.Client.PostAsJsonAsync("/carriers/me/invitations", new { phone, canBid = false })).EnsureSuccessStatusCode();
        var (driver, driverId) = await TestAuth.SignInAsync(factory, phone);
        await admin.PostAsJsonAsync($"/admin/users/{driverId}/suspend", Reason());
        var invite = (await driver.GetFromJsonAsync<List<Invite>>("/invitations/mine"))!.Single();
        var accept = await driver.PostAsync($"/invitations/{invite.Id}/accept", null);
        Assert.Equal(HttpStatusCode.Forbidden, accept.StatusCode);
        Assert.Contains("user_suspended", await accept.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task LockOut_RefusesSignInAndRefresh()
    {
        var admin = await Admin();
        var phone = TestAuth.NewPhone();
        var tokens = await TestAuth.SignInTokensAsync(factory, phone);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/admin/users/{tokens.UserId}/suspend", Reason())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().PostAsJsonAsync("/auth/refresh", new { refreshToken = tokens.RefreshToken })).StatusCode);

        var tokens2 = await TestAuth.SignInTokensAsync(factory, phone);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/admin/users/{tokens.UserId}/lock-out", Reason())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().PostAsJsonAsync("/auth/refresh", new { refreshToken = tokens2.RefreshToken })).StatusCode);
        var anon = factory.CreateClient();
        (await anon.PostAsJsonAsync("/auth/otp", new { phone })).EnsureSuccessStatusCode();
        var verify = await anon.PostAsJsonAsync("/auth/verify", new { phone, code = factory.Sms.LastCodeFor(phone) });
        Assert.Equal(HttpStatusCode.Forbidden, verify.StatusCode);
        Assert.Contains("user_locked_out", await verify.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/admin/users/{tokens.UserId}/unlock", null)).StatusCode);
        factory.Clock.Advance(TimeSpan.FromMinutes(16)); // OTP allows 3 codes per 15 minutes per phone
        await TestAuth.SignInTokensAsync(factory, phone);
    }

    [Fact]
    public async Task SuspendCarrier_WithdrawsOpenBids_NotifiesShippers_AwardedJobsContinue()
    {
        var admin = await Admin();
        var s = await AwardSetup.BiddingAsync(factory);
        var device = await RegisterDeviceAsync(s.Shipper);
        var paid = await AwardSetup.PaidAsync(factory); // carrier "paid.A" has an awarded job

        var res = await admin.PostAsJsonAsync($"/admin/carriers/{s.A.Owner.CarrierId}/suspend", Reason());
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(1, (await res.Content.ReadFromJsonAsync<Withdrawn>())!.WithdrawnBids);
        Assert.Equal(BidStatus.Withdrawn, await BidStatusAsync(s.BidA));
        Assert.Equal(BidStatus.Active, await BidStatusAsync(s.BidB));
        var push = Assert.Single(factory.Push.To(device, NotificationType.BidWithdrawn));
        Assert.Equal(s.LoadId.ToString(), push.Data["loadId"]);
        Assert.DoesNotContain("reason", push.Data.Keys);
        Assert.DoesNotContain("Fraud", push.Body);
        Assert.Equal(HttpStatusCode.Conflict, (await s.Shipper.PostAsJsonAsync($"/loads/{s.LoadId}/award", new { bidId = s.BidA })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/admin/carriers/{paid.A.Owner.CarrierId}/suspend", Reason())).StatusCode);
        Assert.Equal(BidStatus.Awarded, await BidStatusAsync(paid.BidA));
        await DeliverySetup.PickUpAsync(paid);
    }

    [Fact]
    public async Task SuspendTruck_BidsWithThatTruckWithdrawn_OthersUnaffected()
    {
        var admin = await Admin();
        var s = await AwardSetup.BiddingAsync(factory);
        var res = await admin.PostAsJsonAsync($"/admin/trucks/{s.A.TruckId}/suspend", Reason());
        Assert.Equal(1, (await res.Content.ReadFromJsonAsync<Withdrawn>())!.WithdrawnBids);
        Assert.Equal(BidStatus.Withdrawn, await BidStatusAsync(s.BidA));
        Assert.Equal(BidStatus.Active, await BidStatusAsync(s.BidB));
        var again = await BidSetup.PutBidAsync(s.A, s.LoadId, 19000m);
        Assert.Contains("truck_suspended", await again.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Unsuspend_DoesNotRestoreBids()
    {
        var admin = await Admin();
        var s = await AwardSetup.BiddingAsync(factory);
        await admin.PostAsJsonAsync($"/admin/carriers/{s.A.Owner.CarrierId}/suspend", Reason());
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/admin/carriers/{s.A.Owner.CarrierId}/unsuspend", null)).StatusCode);
        Assert.Equal(BidStatus.Withdrawn, await BidStatusAsync(s.BidA));
        Assert.True((await BidSetup.PutBidAsync(s.A, s.LoadId, 19000m)).IsSuccessStatusCode); // may bid again
    }

    [Fact]
    public async Task Suspension_SendsSmsToOwner_AndIsAudited()
    {
        var admin = await Admin();
        var s = await AwardSetup.BiddingAsync(factory);
        await admin.PostAsJsonAsync($"/admin/carriers/{s.A.Owner.CarrierId}/suspend", Reason());
        Assert.Contains(factory.Sms.Sent, m => m.To == s.A.Owner.Phone && m.Text.Length > 0);
        await factory.WithDbAsync(async db => Assert.True(await db.AuditEntries.AnyAsync(a => a.Action == "carrier.suspend" && a.EntityId == s.A.Owner.CarrierId)));
    }

    [Fact]
    public async Task ActiveJobs_ListsAwardedWork()
    {
        var admin = await Admin();
        var s = await AwardSetup.PaidAsync(factory);
        var driverJobs = await admin.GetFromJsonAsync<List<ActiveJob>>($"/admin/users/{s.A.UserId}/active-jobs");
        Assert.Contains(driverJobs!, j => j.LoadId == s.LoadId && j.Status == "AwardedPaid");
        var shipperJobs = await admin.GetFromJsonAsync<List<ActiveJob>>($"/admin/users/{s.ShipperUserId}/active-jobs");
        Assert.Contains(shipperJobs!, j => j.LoadId == s.LoadId && j.Role == "shipper");
        Assert.Empty((await admin.GetFromJsonAsync<List<ActiveJob>>($"/admin/users/{s.B.UserId}/active-jobs"))!);
    }
}

using System.Net;
using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Bids;
using Freight.Api.IntegrationTests.Carriers;
using Freight.Api.IntegrationTests.Delivery;
using Freight.Api.IntegrationTests.Payments;
using Freight.Api.IntegrationTests.Verification;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Notifications;
using Freight.Api.Modules.Payments;
using Freight.Api.Modules.Release;
using Freight.Api.Modules.Verification;
using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.IntegrationTests.Admin;

public class AdminTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private record EligibilityView(bool Ok, List<string> Reasons);

    private Task<HttpClient> Admin() => StaffUsers.SignInAsync(factory, Roles.Admin);
    private Task<HttpClient> Support() => StaffUsers.SignInAsync(factory, Roles.Support);

    private async Task<LoadStatus> StatusAsync(Guid loadId)
    {
        LoadStatus status = default;
        await factory.WithDbAsync(async db => status = await db.Loads.Where(l => l.Id == loadId).Select(l => l.Status).SingleAsync());
        return status;
    }

    [Fact]
    public async Task ApproveDocument_MakesCarrierEligible()
    {
        var support = await Support();
        var owner = await CarrierSetup.CreateCarrierAsync(factory, ownerAlsoDrives: true);
        var truckId = await CarrierSetup.AddTruckAsync(owner);
        var expiry = DateOnly.FromDateTime(factory.Clock.GetUtcNow().UtcDateTime).AddYears(1);
        var docs = new[]
        {
            await VerificationSetup.UploadAsync(owner.Client, DocumentType.NationalId),
            await VerificationSetup.UploadAsync(owner.Client, DocumentType.DriverLicense, expiry),
            await VerificationSetup.UploadAsync(owner.Client, DocumentType.TruckRegistration, truckId: truckId),
            await VerificationSetup.UploadAsync(owner.Client, DocumentType.TruckInsurance, expiry, truckId),
        };

        var queue = await support.GetStringAsync("/admin/verification/queue");
        Assert.All(docs, d => Assert.Contains(d.ToString(), queue));

        foreach (var d in docs)
            Assert.Equal(HttpStatusCode.NoContent, (await support.PostAsync($"/admin/documents/{d}/approve", null)).StatusCode);
        var eligibility = await owner.Client.GetFromJsonAsync<EligibilityView>($"/me/eligibility?truckId={truckId}&driverUserId={owner.UserId}");
        Assert.True(eligibility!.Ok);
    }

    [Fact]
    public async Task RejectDocument_RequiresReason_NotifiesUser()
    {
        var support = await Support();
        var (client, _) = await TestAuth.SignInAsync(factory);
        var token = $"fcm-{Guid.NewGuid():N}";
        await client.PostAsJsonAsync("/me/devices", new { token, platform = "android" });
        var id = await VerificationSetup.UploadAsync(client, DocumentType.NationalId);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await support.PostAsJsonAsync($"/admin/documents/{id}/reject", new { reason = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await support.PostAsJsonAsync($"/admin/documents/{id}/reject", new { reason = "Photo is blurry" })).StatusCode);
        Assert.Single(factory.Push.To(token, NotificationType.DocumentRejected));
    }

    [Fact]
    public async Task DocumentFileRead_Audited()
    {
        var support = await Support();
        var (client, _) = await TestAuth.SignInAsync(factory);
        var id = await VerificationSetup.UploadAsync(client, DocumentType.NationalId);
        Assert.Contains("https://files.test/", await support.GetStringAsync($"/admin/documents/{id}/file"));
        await factory.WithDbAsync(async db =>
            Assert.True(await db.AuditEntries.AnyAsync(a => a.EntityId == id && a.Action == "document.read" && a.DetailsJson!.Contains("true"))));
    }

    [Fact]
    public async Task PayoutAccount_ApproveViaAdmin()
    {
        var support = await Support();
        var owner = await CarrierSetup.CreateCarrierAsync(factory);
        var id = await VerificationSetup.SubmitPayoutAccountAsync(factory, owner, owner.Phone);
        Assert.Contains(id.ToString(), await support.GetStringAsync("/admin/verification/queue"));
        Assert.Equal(HttpStatusCode.NoContent, (await support.PostAsync($"/admin/payout-accounts/{id}/approve", null)).StatusCode);
        await factory.WithDbAsync(async db => Assert.Equal(DocStatus.Approved, (await db.PayoutAccounts.SingleAsync(a => a.Id == id)).Status));
    }

    [Fact]
    public async Task Support_CannotChangeSettings()
    {
        var support = await Support();
        Assert.Equal(HttpStatusCode.Forbidden, (await support.GetAsync("/admin/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await support.GetAsync("/admin/audit")).StatusCode);
    }

    [Fact]
    public async Task Settings_InvalidValues_422()
    {
        var admin = await Admin();
        var s = (await admin.GetFromJsonAsync<Dictionary<string, object>>("/admin/settings"))!;
        s["commissionPercent"] = 60;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PutAsJsonAsync("/admin/settings", s)).StatusCode);
        s["commissionPercent"] = 8;
        s["defaultRadiusKm"] = 500; // above max
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PutAsJsonAsync("/admin/settings", s)).StatusCode);
    }

    [Fact]
    public async Task SettingsChange_AppliesToNewAwardsOnly()
    {
        var admin = await Admin();
        var first = await AwardSetup.BiddingAsync(factory);
        await AwardSetup.AwardAsync(first);

        var s = (await admin.GetFromJsonAsync<Dictionary<string, object>>("/admin/settings"))!;
        s["commissionPercent"] = 10;
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync("/admin/settings", s)).StatusCode);
        try
        {
            var second = await AwardSetup.BiddingAsync(factory);
            await AwardSetup.AwardAsync(second);
            await factory.WithDbAsync(async db =>
            {
                Assert.Equal(8m, (await db.Loads.SingleAsync(l => l.Id == first.LoadId)).LockedCommissionPercent);
                Assert.Equal(10m, (await db.Loads.SingleAsync(l => l.Id == second.LoadId)).LockedCommissionPercent);
            });
        }
        finally
        {
            s["commissionPercent"] = 8;
            await admin.PutAsJsonAsync("/admin/settings", s);
        }
    }

    [Fact]
    public async Task SuspendUser_BlocksBiddingAndRefresh()
    {
        var support = await Admin(); // Admin-only since the admin web app
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await Loads.LoadSetup.PostAsync(factory, shipper);
        var phone = TestAuth.NewPhone();
        var tokens = await TestAuth.SignInTokensAsync(factory, phone);
        var c = await VerificationSetup.CreateVerifiedCarrierAsync(factory);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await support.PostAsJsonAsync($"/admin/users/{c.UserId}/suspend", new { reason = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await support.PostAsJsonAsync($"/admin/users/{c.UserId}/suspend", new { reason = "Fraud report" })).StatusCode);
        var bid = await BidSetup.PutBidAsync(c, loadId, 20000m);
        Assert.Equal(HttpStatusCode.Conflict, bid.StatusCode);
        Assert.Contains("user_suspended", await bid.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await support.PostAsJsonAsync($"/admin/users/{tokens.UserId}/suspend", new { reason = "Spam" })).StatusCode);
        // Suspension stops new work only; the session stays (lock-out is the separate, Admin-only fraud action).
        Assert.Equal(HttpStatusCode.OK,
            (await factory.CreateClient().PostAsJsonAsync("/auth/refresh", new { refreshToken = tokens.RefreshToken })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await support.PostAsync($"/admin/users/{c.UserId}/unsuspend", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await BidSetup.PutBidAsync(c, loadId, 20000m)).StatusCode);
    }

    [Fact]
    public async Task UserSearch_FindsByPhone()
    {
        var support = await Support();
        var phone = TestAuth.NewPhone();
        await TestAuth.SignInAsync(factory, phone);
        Assert.Contains(phone, await support.GetStringAsync($"/admin/users?query={Uri.EscapeDataString(phone[^6..])}"));
    }

    [Fact]
    public async Task AdminLoadView_IncludesAllBids()
    {
        var support = await Support();
        var s = await AwardSetup.BiddingAsync(factory);
        await s.B.Client.DeleteAsync($"/loads/{s.LoadId}/my-bid");
        var view = await support.GetStringAsync($"/admin/loads/{s.LoadId}");
        Assert.Contains("20000", view);
        Assert.Contains("21000", view);
        Assert.Contains("Withdrawn", view);
        Assert.Contains(s.LoadId.ToString(), await support.GetStringAsync("/admin/loads?status=Open"));
    }

    [Fact]
    public async Task ResolveDispute_ViaAdmin_Works()
    {
        var support = await Support();
        var s = await AwardSetup.PaidAsync(factory);
        var form = new MultipartFormDataContent { { new StringContent("not_picked_up"), "reason" }, { new StringContent("Driver never came"), "description" } };
        var open = await s.Shipper.PostAsync($"/loads/{s.LoadId}/disputes", form);
        var id = (await open.Content.ReadFromJsonAsync<IdResponse>())!.Id;

        Assert.Contains(id.ToString(), await support.GetStringAsync("/admin/disputes?status=Open"));
        var res = await support.PostAsJsonAsync($"/admin/disputes/{id}/resolve", new { outcome = "FullRefund", note = "Driver confirmed no pickup" });
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.Equal(LoadStatus.Refunded, await StatusAsync(s.LoadId));
    }

    [Fact]
    public async Task ManualRefund_MarkDone_Reconciles()
    {
        var support = await Admin(); // Admin-only since the admin web app
        var s = await AwardSetup.PaidAsync(factory);
        var form = new MultipartFormDataContent { { new StringContent("other"), "reason" }, { new StringContent("Cancel please") , "description" } };
        var id = (await (await s.Shipper.PostAsync($"/loads/{s.LoadId}/disputes", form)).Content.ReadFromJsonAsync<IdResponse>())!.Id;
        factory.Escrow.RefundsUnsupported = true;
        try { await support.PostAsJsonAsync($"/admin/disputes/{id}/resolve", new { outcome = "FullRefund", note = "Agreed by both" }); }
        finally { factory.Escrow.RefundsUnsupported = false; }

        var refunds = await support.GetFromJsonAsync<List<Dictionary<string, object>>>("/admin/refunds?status=PendingManual");
        var refundId = refunds!.Single(r => r["loadId"].ToString() == s.LoadId.ToString())["id"].ToString();
        Assert.Equal(HttpStatusCode.NoContent,
            (await support.PostAsJsonAsync($"/admin/refunds/{refundId}/mark-done", new { note = "Bank transfer ref 12345" })).StatusCode);
        using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(factory.Services);
        var ledger = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<ILedger>(scope.ServiceProvider);
        Assert.True(await ledger.ReconcilesAsync(s.LoadId));
    }

    [Fact]
    public async Task FailedPayout_ListedAndRetried()
    {
        var support = await Admin(); // Admin-only since the admin web app
        var s = await DeliverySetup.DeliveredAsync(factory);
        await VerificationSetup.AddApprovedPayoutAccountAsync(factory, s.A.Owner);
        factory.Escrow.FailNextPayouts = 1;
        await s.Shipper.PostAsync($"/loads/{s.LoadId}/confirm-delivery", null);

        var failed = await support.GetFromJsonAsync<List<Dictionary<string, object>>>("/admin/payouts?status=Failed");
        var payoutId = failed!.Single(p => p["loadId"].ToString() == s.LoadId.ToString())["id"].ToString();
        Assert.Equal(HttpStatusCode.NoContent, (await support.PostAsync($"/admin/payouts/{payoutId}/retry", null)).StatusCode);
        await factory.WithDbAsync(async db => Assert.Equal(PayoutStatus.Sent, (await db.Payouts.SingleAsync(p => p.LoadId == s.LoadId)).Status));
    }

    [Fact]
    public async Task Audit_FilterByEntity()
    {
        var admin = await Admin();
        var (client, _) = await TestAuth.SignInAsync(factory);
        var id = await VerificationSetup.UploadAsync(client, DocumentType.NationalId);
        await admin.PostAsync($"/admin/documents/{id}/approve", null);
        var audit = await admin.GetStringAsync($"/admin/audit?entityType=Document&entityId={id}");
        Assert.Contains("document.approve", audit);
    }

    [Fact]
    public async Task Admin_AddsTruckType()
    {
        var admin = await Admin();
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync("/admin/truck-types", new { code = "lowbed", name = "Low-bed" })).StatusCode);
        Assert.Contains("lowbed", await factory.CreateClient().GetStringAsync("/truck-types"));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/admin/truck-types", new { code = "lowbed", name = "Again" })).StatusCode);
    }
}

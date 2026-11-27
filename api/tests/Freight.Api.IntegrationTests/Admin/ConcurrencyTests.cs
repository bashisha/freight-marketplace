using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Freight.Api.IntegrationTests.Carriers;
using Freight.Api.IntegrationTests.Delivery;
using Freight.Api.IntegrationTests.Payments;
using Freight.Api.IntegrationTests.Verification;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Payments;
using Freight.Api.Modules.Release;
using Freight.Api.Modules.Verification;
using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Freight.Api.IntegrationTests.Admin;

/// <summary>Ten staff share the queues: the first action on an item wins, later ones get 409 already_handled naming who.</summary>
public class ConcurrencyTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private record IdResponse(Guid Id);

    private static async Task AssertAlreadyHandledAsync(HttpResponseMessage res, string? by = null)
    {
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        using var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.Equal("already_handled", json.RootElement.GetProperty("code").GetString());
        var details = json.RootElement.GetProperty("details");
        if (by is not null) Assert.Equal(by, details.GetProperty("handledBy").GetString());
        Assert.True(details.TryGetProperty("handledAt", out _));
    }

    private async Task<Guid> OpenDisputeAsync(BiddingScenario s)
    {
        var form = new MultipartFormDataContent { { new StringContent("not_picked_up"), "reason" }, { new StringContent("Driver never came"), "description" } };
        return (await (await s.Shipper.PostAsync($"/loads/{s.LoadId}/disputes", form)).Content.ReadFromJsonAsync<IdResponse>())!.Id;
    }

    private async Task<int> LedgerCountAsync(Guid loadId)
    {
        var n = 0;
        await factory.WithDbAsync(async db => n = await db.LedgerEntries.CountAsync(e => e.LoadId == loadId));
        return n;
    }

    [Fact]
    public async Task ParallelResolve_OneSucceeds_OneMoneyMovement()
    {
        var (a, _) = await StaffUsers.SignInWithUserAsync(factory, Roles.Support);
        var (b, _) = await StaffUsers.SignInWithUserAsync(factory, Roles.Support);
        var s = await AwardSetup.PaidAsync(factory);
        var id = await OpenDisputeAsync(s);

        var results = await Task.WhenAll(
            a.PostAsJsonAsync($"/admin/disputes/{id}/resolve", new { outcome = "FullRefund", note = "No pickup" }),
            b.PostAsJsonAsync($"/admin/disputes/{id}/resolve", new { outcome = "FullRefund", note = "No pickup" }));

        Assert.Single(results, r => r.StatusCode == HttpStatusCode.NoContent);
        await AssertAlreadyHandledAsync(results.Single(r => r.StatusCode != HttpStatusCode.NoContent));
        await factory.WithDbAsync(async db => Assert.Equal(1, await db.Refunds.CountAsync(r => r.LoadId == s.LoadId)));
        using var scope = factory.Services.CreateScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<ILedger>().ReconcilesAsync(s.LoadId));
    }

    [Fact]
    public async Task SecondResolve_NamesFirstStaff()
    {
        var (a, userA) = await StaffUsers.SignInWithUserAsync(factory, Roles.Support);
        var (b, _) = await StaffUsers.SignInWithUserAsync(factory, Roles.Support);
        var s = await AwardSetup.PaidAsync(factory);
        var id = await OpenDisputeAsync(s);
        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsJsonAsync($"/admin/disputes/{id}/resolve", new { outcome = "FullRefund", note = "x" })).StatusCode);
        await AssertAlreadyHandledAsync(await b.PostAsJsonAsync($"/admin/disputes/{id}/resolve", new { outcome = "FullRelease", note = "y" }), userA.Email);
    }

    [Fact]
    public async Task SecondApprove_409_NamesFirstReviewer()
    {
        var (a, userA) = await StaffUsers.SignInWithUserAsync(factory, Roles.Support);
        var (b, _) = await StaffUsers.SignInWithUserAsync(factory, Roles.Support);
        var (client, _) = await TestAuth.SignInAsync(factory);
        var doc = await VerificationSetup.UploadAsync(client, DocumentType.NationalId);
        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsync($"/admin/documents/{doc}/approve", null)).StatusCode);
        await AssertAlreadyHandledAsync(await b.PostAsJsonAsync($"/admin/documents/{doc}/reject", new { reason = "Blurry" }), userA.Email);
        await factory.WithDbAsync(async db => Assert.Equal(DocStatus.Approved, (await db.Documents.SingleAsync(d => d.Id == doc)).Status));

        var owner = await CarrierSetup.CreateCarrierAsync(factory);
        var account = await VerificationSetup.SubmitPayoutAccountAsync(factory, owner, owner.Phone);
        var parallel = await Task.WhenAll(
            a.PostAsync($"/admin/payout-accounts/{account}/approve", null),
            b.PostAsJsonAsync($"/admin/payout-accounts/{account}/reject", new { reason = "Name differs" }));
        Assert.Single(parallel, r => r.StatusCode == HttpStatusCode.NoContent);
        await AssertAlreadyHandledAsync(parallel.Single(r => r.StatusCode != HttpStatusCode.NoContent));
    }

    [Fact]
    public async Task RefundMarkDone_Twice_BookedOnce()
    {
        var (a, userA) = await StaffUsers.SignInWithUserAsync(factory, Roles.Admin);
        var (b, _) = await StaffUsers.SignInWithUserAsync(factory, Roles.Admin);
        var s = await AwardSetup.PaidAsync(factory);
        var id = await OpenDisputeAsync(s);
        factory.Escrow.RefundsUnsupported = true;
        try { (await a.PostAsJsonAsync($"/admin/disputes/{id}/resolve", new { outcome = "FullRefund", note = "Agreed" })).EnsureSuccessStatusCode(); }
        finally { factory.Escrow.RefundsUnsupported = false; }
        Guid refundId = default;
        await factory.WithDbAsync(async db => refundId = await db.Refunds.Where(r => r.LoadId == s.LoadId).Select(r => r.Id).SingleAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsJsonAsync($"/admin/refunds/{refundId}/mark-done", new { note = "Bank ref 1" })).StatusCode);
        var ledger = await LedgerCountAsync(s.LoadId);
        await AssertAlreadyHandledAsync(await b.PostAsJsonAsync($"/admin/refunds/{refundId}/mark-done", new { note = "Bank ref 2" }), userA.Email);
        Assert.Equal(ledger, await LedgerCountAsync(s.LoadId));
    }

    [Fact]
    public async Task PayoutRetry_OnSentPayout_409()
    {
        var admin = await StaffUsers.SignInAsync(factory, Roles.Admin);
        var s = await DeliverySetup.DeliveredAsync(factory);
        await VerificationSetup.AddApprovedPayoutAccountAsync(factory, s.A.Owner);
        await s.Shipper.PostAsync($"/loads/{s.LoadId}/confirm-delivery", null);
        Guid payoutId = default;
        await factory.WithDbAsync(async db =>
        {
            var p = await db.Payouts.SingleAsync(x => x.LoadId == s.LoadId);
            Assert.Equal(PayoutStatus.Sent, p.Status);
            payoutId = p.Id;
        });
        await AssertAlreadyHandledAsync(await admin.PostAsync($"/admin/payouts/{payoutId}/retry", null));
    }

    [Fact]
    public async Task OrphanedPayment_ListedOnce_ResolvedOnce()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        var first = await AwardSetup.AwardAsync(s);
        factory.Clock.Advance(TimeSpan.FromMinutes(31));
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<PaymentJobs>().PaymentTimeoutAsync(s.LoadId);
        var (shipper, _) = await TestAuth.SignInAsync(factory, await PhoneAsync(s.ShipperUserId));
        var second = (await (await shipper.PostAsJsonAsync($"/loads/{s.LoadId}/award", new { bidId = s.BidA })).Content.ReadFromJsonAsync<AwardResponse>())!;
        factory.Escrow.Paid[second.TxRef] = 20000m;
        (await AwardSetup.WebhookAsync(factory, second.TxRef)).EnsureSuccessStatusCode();
        factory.Escrow.Paid[first.TxRef] = 20000m;
        (await AwardSetup.WebhookAsync(factory, first.TxRef)).EnsureSuccessStatusCode();
        (await AwardSetup.WebhookAsync(factory, first.TxRef)).EnsureSuccessStatusCode(); // webhook repeats
        // Staff sign in now: the clock moved past earlier tokens' lifetime.
        var (a, userA) = await StaffUsers.SignInWithUserAsync(factory, Roles.Admin);
        var (b, _) = await StaffUsers.SignInWithUserAsync(factory, Roles.Admin);

        var open = await a.GetFromJsonAsync<List<OrphanRow>>("/admin/payments/orphaned");
        var row = Assert.Single(open!, o => o.TxRef == first.TxRef);
        Assert.Equal(("orphaned", 20000m), (row.Reason, row.Amount));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await a.PostAsJsonAsync($"/admin/orphaned-payments/{row.Id}/resolve", new { note = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.PostAsJsonAsync($"/admin/orphaned-payments/{row.Id}/resolve", new { note = "Refunded in Chapa dashboard" })).StatusCode);
        await AssertAlreadyHandledAsync(await b.PostAsJsonAsync($"/admin/orphaned-payments/{row.Id}/resolve", new { note = "again" }), userA.Email);
        Assert.DoesNotContain(await a.GetFromJsonAsync<List<OrphanRow>>("/admin/payments/orphaned") ?? [], o => o.Id == row.Id);
    }

    private record OrphanRow(Guid Id, string TxRef, decimal Amount, string Reason, Guid? LoadId, DateTimeOffset CreatedAt);

    [Fact]
    public async Task Resolve_AfterLoadMovedOn_409_NoMoney()
    {
        var support = await StaffUsers.SignInAsync(factory, Roles.Support);
        var s = await AwardSetup.PaidAsync(factory);
        var id = await OpenDisputeAsync(s);
        // Something else already settled the load (e.g. an earlier release) while the dispute stayed open.
        await factory.WithDbAsync(async db => await db.Loads.Where(l => l.Id == s.LoadId)
            .ExecuteUpdateAsync(x => x.SetProperty(l => l.Status, LoadStatus.Completed)));
        var ledger = await LedgerCountAsync(s.LoadId);

        var res = await support.PostAsJsonAsync($"/admin/disputes/{id}/resolve", new { outcome = "FullRefund", note = "No pickup" });
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Contains("load_not_disputed", await res.Content.ReadAsStringAsync());
        Assert.Equal(ledger, await LedgerCountAsync(s.LoadId));
        await factory.WithDbAsync(async db => Assert.Equal(0, await db.Refunds.CountAsync(r => r.LoadId == s.LoadId)));
    }

    private async Task<string> PhoneAsync(Guid userId)
    {
        var phone = "";
        await factory.WithDbAsync(async db => phone = (await db.Users.SingleAsync(u => u.Id == userId)).PhoneNumber!);
        return phone;
    }
}

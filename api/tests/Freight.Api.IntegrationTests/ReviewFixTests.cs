using System.Net;
using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Carriers;
using Freight.Api.IntegrationTests.Delivery;
using Freight.Api.IntegrationTests.Payments;
using Freight.Api.IntegrationTests.Verification;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Payments;
using Freight.Api.Modules.Release;
using Freight.Api.Modules.Verification;
using Freight.Api.Shared;
using Freight.Api.Shared.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Freight.Api.IntegrationTests;

/// <summary>Regression tests for the findings of the final whole-branch review.</summary>
public class ReviewFixTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> run)
    {
        using var scope = factory.Services.CreateScope();
        return await run(scope.ServiceProvider);
    }

    private Task RunAsync<TJob>(Func<TJob, Task> run) where TJob : notnull =>
        InScopeAsync(async sp => { await run(sp.GetRequiredService<TJob>()); return 0; });

    private async Task<LoadStatus> StatusAsync(Guid loadId) =>
        await InScopeAsync(sp => sp.GetRequiredService<AppDbContext>().Loads.Where(l => l.Id == loadId).Select(l => l.Status).SingleAsync());

    private async Task<HttpClient> ReloginShipperAsync(BiddingScenario s)
    {
        var phone = await InScopeAsync(sp => sp.GetRequiredService<AppDbContext>().Users.Where(u => u.Id == s.ShipperUserId).Select(u => u.PhoneNumber!).SingleAsync());
        return (await TestAuth.SignInAsync(factory, phone)).Client;
    }

    // Important 1a: a bid edit that read the bid before the award must not land after it.
    [Fact]
    public async Task BidEdit_ReadBeforeAward_SavedAfterAward_Conflicts()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var staleBid = await db.Bids.SingleAsync(b => b.Id == s.BidA);

        await AwardSetup.AwardAsync(s);

        staleBid.Amount = 1000m;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync());
    }

    // Important 1b: the payout is computed from the money actually collected.
    [Fact]
    public async Task Release_PaysFromCollectedAmount_NotBidRow()
    {
        var s = await DeliverySetup.DeliveredAsync(factory);
        await VerificationSetup.AddApprovedPayoutAccountAsync(factory, s.A.Owner);
        await InScopeAsync(sp => sp.GetRequiredService<AppDbContext>().Bids.Where(b => b.Id == s.BidA)
            .ExecuteUpdateAsync(u => u.SetProperty(b => b.Amount, 30000m)));

        await s.Shipper.PostAsync($"/loads/{s.LoadId}/confirm-delivery", null);

        Assert.Equal(18400m, factory.Escrow.Payouts.Single(p => p.LoadId == s.LoadId).Amount);
        Assert.True(await InScopeAsync(sp => sp.GetRequiredService<ILedger>().ReconcilesAsync(s.LoadId)));
    }

    // Important 2: paying an expired checkout after re-awarding the same bid is a double charge staff must see.
    [Fact]
    public async Task LatePaymentOnExpiredAttempt_AfterReaward_IsAudited()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        var first = await AwardSetup.AwardAsync(s);
        factory.Clock.Advance(TimeSpan.FromMinutes(31));
        await RunAsync<PaymentJobs>(j => j.PaymentTimeoutAsync(s.LoadId));
        Assert.Equal(LoadStatus.Open, await StatusAsync(s.LoadId));

        var shipper = await ReloginShipperAsync(s);
        var second = (await (await shipper.PostAsJsonAsync($"/loads/{s.LoadId}/award", new { bidId = s.BidA }))
            .Content.ReadFromJsonAsync<AwardResponse>())!;
        factory.Escrow.Paid[second.TxRef] = 20000m;
        (await AwardSetup.WebhookAsync(factory, second.TxRef)).EnsureSuccessStatusCode();
        Assert.Equal(LoadStatus.AwardedPaid, await StatusAsync(s.LoadId));

        factory.Escrow.Paid[first.TxRef] = 20000m;
        (await AwardSetup.WebhookAsync(factory, first.TxRef)).EnsureSuccessStatusCode();

        Assert.True(await InScopeAsync(sp => sp.GetRequiredService<AppDbContext>().AuditEntries
            .AnyAsync(a => a.EntityId == s.LoadId && a.Action == "payment.orphaned" && a.DetailsJson!.Contains(first.TxRef))));
        // Paying the applied attempt again is not an orphan.
        (await AwardSetup.WebhookAsync(factory, second.TxRef)).EnsureSuccessStatusCode();
        Assert.False(await InScopeAsync(sp => sp.GetRequiredService<AppDbContext>().AuditEntries
            .AnyAsync(a => a.EntityId == s.LoadId && a.Action == "payment.orphaned" && a.DetailsJson!.Contains(second.TxRef))));
    }

    // Important 3: a payout left Pending (crash between commit and send) is picked up again.
    [Fact]
    public async Task StalePendingPayout_IsRetriedByJob()
    {
        var s = await DeliverySetup.DeliveredAsync(factory);
        await s.Shipper.PostAsync($"/loads/{s.LoadId}/confirm-delivery", null); // no account → BlockedNoAccount
        await InScopeAsync(sp => sp.GetRequiredService<AppDbContext>().Payouts.Where(p => p.LoadId == s.LoadId)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, PayoutStatus.Pending)));
        await VerificationSetup.AddApprovedPayoutAccountAsync(factory, s.A.Owner);

        await RunAsync<ReleaseJobs>(j => j.RetryPayoutsAsync());
        Assert.Equal(PayoutStatus.Pending, await PayoutStatusAsync(s.LoadId)); // fresh Pending is left to the in-flight request

        factory.Clock.Advance(TimeSpan.FromMinutes(11));
        await RunAsync<ReleaseJobs>(j => j.RetryPayoutsAsync());
        Assert.Equal(PayoutStatus.Sent, await PayoutStatusAsync(s.LoadId));
    }

    private Task<PayoutStatus> PayoutStatusAsync(Guid loadId) =>
        InScopeAsync(sp => sp.GetRequiredService<AppDbContext>().Payouts.Where(p => p.LoadId == loadId).Select(p => p.Status).SingleAsync());

    // Important 4: award re-checks eligibility (suspension, expired documents).
    [Fact]
    public async Task Award_BidderSuspendedAfterBidding_Rejected()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        await InScopeAsync(sp => sp.GetRequiredService<AppDbContext>().Users.Where(u => u.Id == s.A.UserId)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.IsSuspended, true)));
        var res = await s.Shipper.PostAsJsonAsync($"/loads/{s.LoadId}/award", new { bidId = s.BidA });
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Contains("not_eligible", await res.Content.ReadAsStringAsync());
        Assert.Equal(LoadStatus.Open, await StatusAsync(s.LoadId));
    }

    // Important 5: a transfer that went through but whose response was lost is reconciled, not re-sent.
    [Fact]
    public async Task PayoutAcceptedButReportedFailed_ReconcilesWithoutSecondTransfer()
    {
        var s = await DeliverySetup.DeliveredAsync(factory);
        await VerificationSetup.AddApprovedPayoutAccountAsync(factory, s.A.Owner);
        factory.Escrow.AcceptButReportFailureNext = true;
        await s.Shipper.PostAsync($"/loads/{s.LoadId}/confirm-delivery", null);
        Assert.Equal(PayoutStatus.Failed, await PayoutStatusAsync(s.LoadId));

        factory.Clock.Advance(TimeSpan.FromMinutes(3));
        await RunAsync<ReleaseJobs>(j => j.RetryPayoutsAsync());

        Assert.Equal(PayoutStatus.Sent, await PayoutStatusAsync(s.LoadId));
        Assert.Single(factory.Escrow.Payouts, p => p.LoadId == s.LoadId);
        Assert.True(await InScopeAsync(sp => sp.GetRequiredService<ILedger>().ReconcilesAsync(s.LoadId)));
    }

    // Re-graded minor: fees raised between bid and award must not leave the money stuck at release.
    [Fact]
    public async Task Award_WhenFeesRoseSinceBid_RejectedUpFront()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        await InScopeAsync(async sp =>
        {
            var settings = sp.GetRequiredService<ISettingsService>();
            var cur = await settings.GetAsync();
            cur.CommissionPercent = 50m;
            cur.CollectionFeePercent = 50m;
            await settings.UpdateAsync(cur, Guid.NewGuid());
            return 0;
        });
        try
        {
            var res = await s.Shipper.PostAsJsonAsync($"/loads/{s.LoadId}/award", new { bidId = s.BidA });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
            Assert.Contains("bid_too_low", await res.Content.ReadAsStringAsync());
            Assert.Equal(LoadStatus.Open, await StatusAsync(s.LoadId));
        }
        finally
        {
            await InScopeAsync(async sp =>
            {
                var settings = sp.GetRequiredService<ISettingsService>();
                var cur = await settings.GetAsync();
                cur.CommissionPercent = 8m;
                cur.CollectionFeePercent = 0m;
                await settings.UpdateAsync(cur, Guid.NewGuid());
                return 0;
            });
        }
    }

    // Re-graded minor: if the scheduled payment-timeout job is lost, a recurring sweep reopens the load.
    [Fact]
    public async Task LostPaymentTimeoutJob_SweepReopens()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        await AwardSetup.AwardAsync(s);
        await RunAsync<PaymentJobs>(j => j.ExpireStalePaymentsAsync());
        Assert.Equal(LoadStatus.AwardedPaymentPending, await StatusAsync(s.LoadId));
        factory.Clock.Advance(TimeSpan.FromMinutes(31));
        await RunAsync<PaymentJobs>(j => j.ExpireStalePaymentsAsync());
        Assert.Equal(LoadStatus.Open, await StatusAsync(s.LoadId));
    }

    // Re-graded minor: a carrier owner loses access to a driver's ID once the driver leaves.
    [Fact]
    public async Task FormerOwner_CannotReadExDriversId()
    {
        var owner = await CarrierSetup.CreateCarrierAsync(factory);
        var (driver, driverId) = await CarrierSetup.AddDriverAsync(factory, owner, canBid: false);
        var docId = await VerificationSetup.UploadAsync(driver, DocumentType.NationalId);
        Assert.Equal(HttpStatusCode.OK, (await owner.Client.GetAsync($"/documents/{docId}/file")).StatusCode);

        await owner.Client.DeleteAsync($"/carriers/me/members/{driverId}");
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Client.GetAsync($"/documents/{docId}/file")).StatusCode);
    }
}

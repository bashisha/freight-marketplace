using System.Net;
using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Bids;
using Freight.Api.IntegrationTests.Loads;
using BidStatus = Freight.Api.Modules.Bids.BidStatus;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Payments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Freight.Api.IntegrationTests.Payments;

public class AwardPaymentTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private async Task<Load> LoadAsync(Guid id)
    {
        Load? load = null;
        await factory.WithDbAsync(async db => load = await db.Loads.AsNoTracking().SingleAsync(l => l.Id == id));
        return load!;
    }

    private async Task RunJobAsync<T>(Func<T, Task> run) where T : notnull
    {
        using var scope = factory.Services.CreateScope();
        await run(scope.ServiceProvider.GetRequiredService<T>());
    }

    [Fact]
    public async Task Award_LocksFeesAndSchedulesTimeout()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        var award = await AwardSetup.AwardAsync(s);

        Assert.StartsWith("https://checkout.test/", award.CheckoutUrl);
        var load = await LoadAsync(s.LoadId);
        Assert.Equal(LoadStatus.AwardedPaymentPending, load.Status);
        Assert.Equal(s.BidA, load.AwardedBidId);
        Assert.Equal(8m, load.LockedCommissionPercent);
        Assert.Equal(20000m, factory.Escrow.Collections[award.TxRef].Amount);
        var job = Assert.Single(factory.Jobs.For(nameof(PaymentJobs.PaymentTimeoutAsync), s.LoadId));
        Assert.Equal(TimeSpan.FromMinutes(30), job.Delay);
    }

    [Fact]
    public async Task Award_ByNonShipper_404_AndWithdrawnBid_Rejected()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        Assert.Equal(HttpStatusCode.NotFound, (await s.A.Client.PostAsJsonAsync($"/loads/{s.LoadId}/award", new { bidId = s.BidA })).StatusCode);
        await s.B.Client.DeleteAsync($"/loads/{s.LoadId}/my-bid");
        Assert.Equal(HttpStatusCode.Conflict, (await s.Shipper.PostAsJsonAsync($"/loads/{s.LoadId}/award", new { bidId = s.BidB })).StatusCode);
    }

    [Fact]
    public async Task Award_AfterDeadline_WithinGrace_Allowed_AfterGrace_Rejected()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        factory.Clock.Advance(TimeSpan.FromDays(1).Add(TimeSpan.FromHours(1))); // deadline passed, inside 24 h grace
        var (shipper, _) = await TestAuth.SignInAsync(factory, await PhoneOfAsync(s.ShipperUserId));
        Assert.Equal(HttpStatusCode.OK, (await shipper.PostAsJsonAsync($"/loads/{s.LoadId}/award", new { bidId = s.BidA })).StatusCode);

        var s2 = await AwardSetup.BiddingAsync(factory);
        factory.Clock.Advance(TimeSpan.FromDays(2).Add(TimeSpan.FromMinutes(1))); // deadline + 24 h passed
        var (shipper2, _) = await TestAuth.SignInAsync(factory, await PhoneOfAsync(s2.ShipperUserId));
        var late = await shipper2.PostAsJsonAsync($"/loads/{s2.LoadId}/award", new { bidId = s2.BidA });
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Contains("award_window_closed", await late.Content.ReadAsStringAsync());
    }

    private async Task<string> PhoneOfAsync(Guid userId)
    {
        string phone = "";
        await factory.WithDbAsync(async db => phone = (await db.Users.SingleAsync(u => u.Id == userId)).PhoneNumber!);
        return phone;
    }

    [Fact]
    public async Task Verify_WhileUnpaid_ReturnsCheckoutToReopen_AfterPaid_DoesNot()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        var award = await AwardSetup.AwardAsync(s);

        var pending = await (await s.Shipper.PostAsync($"/loads/{s.LoadId}/payment/verify", null)).Content.ReadFromJsonAsync<VerifyBody>();
        Assert.Equal("AwardedPaymentPending", pending!.Status);
        Assert.Equal(award.CheckoutUrl, pending.CheckoutUrl);
        Assert.Equal(award.TxRef, pending.TxRef);

        await AwardSetup.WebhookAsync(factory, factory.Escrow.PayLatest(s.LoadId));
        var paid = await (await s.Shipper.PostAsync($"/loads/{s.LoadId}/payment/verify", null)).Content.ReadFromJsonAsync<VerifyBody>();
        Assert.Equal("AwardedPaid", paid!.Status);
        Assert.Null(paid.CheckoutUrl);
    }

    private record VerifyBody(string Status, string? CheckoutUrl, string? TxRef);

    [Fact]
    public async Task Webhook_Paid_MarksAwardedPaidAndOthersLost()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        await AwardSetup.AwardAsync(s);
        var res = await AwardSetup.WebhookAsync(factory, factory.Escrow.PayLatest(s.LoadId));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var load = await LoadAsync(s.LoadId);
        Assert.Equal(LoadStatus.AwardedPaid, load.Status);
        Assert.NotNull(load.PaidAt);
        await factory.WithDbAsync(async db =>
        {
            Assert.Equal(BidStatus.Awarded, (await db.Bids.SingleAsync(b => b.Id == s.BidA)).Status);
            Assert.Equal(BidStatus.Lost, (await db.Bids.SingleAsync(b => b.Id == s.BidB)).Status);
        });
        Assert.Equal("Awarded", (await s.A.Client.GetFromJsonAsync<BidView>($"/loads/{s.LoadId}/my-bid"))!.Status);
        Assert.Equal("Lost", (await s.B.Client.GetFromJsonAsync<BidView>($"/loads/{s.LoadId}/my-bid"))!.Status);
    }

    [Fact]
    public async Task Webhook_ProcessedTwice_RecordsOneCollection()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        await AwardSetup.AwardAsync(s);
        var txRef = factory.Escrow.PayLatest(s.LoadId);

        // The webhook arrives twice while the app's own verify call races it.
        var results = await Task.WhenAll(
            AwardSetup.WebhookAsync(factory, txRef),
            AwardSetup.WebhookAsync(factory, txRef),
            s.Shipper.PostAsync($"/loads/{s.LoadId}/payment/verify", null));
        Assert.All(results, r => Assert.True(r.IsSuccessStatusCode, r.StatusCode.ToString()));

        await factory.WithDbAsync(async db =>
        {
            var collections = await db.LedgerEntries.Where(e => e.LoadId == s.LoadId && e.Type == LedgerEntryType.Collection).ToListAsync();
            Assert.Equal(20000m, Assert.Single(collections).Amount);
        });
    }

    [Fact]
    public async Task Webhook_BadSignature_401()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        await AwardSetup.AwardAsync(s);
        var res = await AwardSetup.WebhookAsync(factory, factory.Escrow.PayLatest(s.LoadId), signature: "forged");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Equal(LoadStatus.AwardedPaymentPending, (await LoadAsync(s.LoadId)).Status);
    }

    [Fact]
    public async Task Webhook_UnknownTxRef_Ignored()
    {
        Assert.Equal(HttpStatusCode.OK, (await AwardSetup.WebhookAsync(factory, "load-unknown-1")).StatusCode);
    }

    [Fact]
    public async Task Webhook_AmountMismatch_StaysPending()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        await AwardSetup.AwardAsync(s);
        await AwardSetup.WebhookAsync(factory, factory.Escrow.PayLatest(s.LoadId, amount: 200m));
        Assert.Equal(LoadStatus.AwardedPaymentPending, (await LoadAsync(s.LoadId)).Status);
        await factory.WithDbAsync(async db =>
        {
            Assert.False(await db.LedgerEntries.AnyAsync(e => e.LoadId == s.LoadId));
            Assert.True(await db.AuditEntries.AnyAsync(a => a.EntityId == s.LoadId && a.Action == "payment.amount_mismatch"));
        });
    }

    [Fact]
    public async Task PaymentTimeout_Unpaid_ReopensWithBidsIntact()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        await AwardSetup.AwardAsync(s);
        factory.Clock.Advance(TimeSpan.FromMinutes(31));
        await RunJobAsync<PaymentJobs>(j => j.PaymentTimeoutAsync(s.LoadId));

        var load = await LoadAsync(s.LoadId);
        Assert.Equal(LoadStatus.Open, load.Status);
        Assert.Null(load.AwardedBidId);
        Assert.Null(load.LockedCommissionPercent);
        await factory.WithDbAsync(async db =>
            Assert.Equal(2, await db.Bids.CountAsync(b => b.LoadId == s.LoadId && b.Status == BidStatus.Active)));
    }

    [Fact]
    public async Task PaymentTimeout_PaidLate_DoesNotReopen()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        await AwardSetup.AwardAsync(s);
        factory.Escrow.PayLatest(s.LoadId); // paid, but the webhook never arrived
        factory.Clock.Advance(TimeSpan.FromMinutes(31));
        await RunJobAsync<PaymentJobs>(j => j.PaymentTimeoutAsync(s.LoadId));
        Assert.Equal(LoadStatus.AwardedPaid, (await LoadAsync(s.LoadId)).Status);
    }

    [Fact]
    public async Task ExpireLoads_AfterGrace_Expired()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var loadId = await LoadSetup.PostAsync(factory, shipper);
        factory.Clock.Advance(TimeSpan.FromDays(1).Add(TimeSpan.FromHours(23)));
        await RunJobAsync<PaymentJobs>(j => j.ExpireLoadsAsync());
        Assert.Equal(LoadStatus.Open, (await LoadAsync(loadId)).Status);
        factory.Clock.Advance(TimeSpan.FromHours(2));
        await RunJobAsync<PaymentJobs>(j => j.ExpireLoadsAsync());
        Assert.Equal(LoadStatus.Expired, (await LoadAsync(loadId)).Status);
    }

    [Fact]
    public async Task Contacts_HiddenBeforePayment_VisibleAfter_OnlyToParties()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Shipper.GetAsync($"/loads/{s.LoadId}/contacts")).StatusCode);
        await AwardSetup.AwardAsync(s);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Shipper.GetAsync($"/loads/{s.LoadId}/contacts")).StatusCode);
        await AwardSetup.WebhookAsync(factory, factory.Escrow.PayLatest(s.LoadId));

        var forShipper = await s.Shipper.GetStringAsync($"/loads/{s.LoadId}/contacts");
        Assert.Contains(s.A.Owner.Phone, forShipper);
        Assert.Contains(await PhoneOfAsync(s.ShipperUserId), await s.A.Client.GetStringAsync($"/loads/{s.LoadId}/contacts"));
        Assert.Equal(HttpStatusCode.NotFound, (await s.B.Client.GetAsync($"/loads/{s.LoadId}/contacts")).StatusCode);
    }
}

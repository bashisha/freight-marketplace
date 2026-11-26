using System.Net;
using Freight.Api.IntegrationTests.Delivery;
using Freight.Api.IntegrationTests.Verification;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Payments;
using Freight.Api.Modules.Release;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Freight.Api.IntegrationTests.Release;

public class ReleaseTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private async Task<Load> LoadAsync(Guid id)
    {
        Load? load = null;
        await factory.WithDbAsync(async db => load = await db.Loads.AsNoTracking().SingleAsync(l => l.Id == id));
        return load!;
    }

    private async Task<List<Payout>> PayoutsAsync(Guid loadId)
    {
        List<Payout> list = [];
        await factory.WithDbAsync(async db => list = await db.Payouts.AsNoTracking().Where(p => p.LoadId == loadId).ToListAsync());
        return list;
    }

    private async Task RunAsync(Func<ReleaseJobs, Task> run)
    {
        using var scope = factory.Services.CreateScope();
        await run(scope.ServiceProvider.GetRequiredService<ReleaseJobs>());
    }

    private async Task<Payments.BiddingScenario> DeliveredWithAccountAsync()
    {
        var s = await DeliverySetup.DeliveredAsync(factory);
        await VerificationSetup.AddApprovedPayoutAccountAsync(factory, s.A.Owner);
        return s;
    }

    [Fact]
    public async Task Confirm_ByShipper_CompletesAndPaysOut()
    {
        var s = await DeliveredWithAccountAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await s.Shipper.PostAsync($"/loads/{s.LoadId}/confirm-delivery", null)).StatusCode);

        var load = await LoadAsync(s.LoadId);
        Assert.Equal(LoadStatus.Completed, load.Status);
        Assert.NotNull(load.CompletedAt);
        // 20,000 bid at 8% commission, no gateway fees configured.
        var sent = Assert.Single(factory.Escrow.Payouts, p => p.LoadId == s.LoadId);
        Assert.Equal(18400m, sent.Amount);
        Assert.Equal($"payout-{s.LoadId:N}", sent.Reference);
        Assert.Equal(PayoutStatus.Sent, Assert.Single(await PayoutsAsync(s.LoadId)).Status);
        await factory.WithDbAsync(async db =>
        {
            var entries = await db.LedgerEntries.Where(e => e.LoadId == s.LoadId).ToListAsync();
            Assert.Equal(1600m, entries.Single(e => e.Type == LedgerEntryType.Commission).Amount);
            Assert.Equal(18400m, entries.Single(e => e.Type == LedgerEntryType.Payout).Amount);
        });
    }

    [Fact]
    public async Task Confirm_ByCarrier_404_AndBeforeDelivery_409()
    {
        var s = await DeliveredWithAccountAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await s.A.Client.PostAsync($"/loads/{s.LoadId}/confirm-delivery", null)).StatusCode);
        var paid = await Payments.AwardSetup.PaidAsync(factory);
        Assert.Equal(HttpStatusCode.Conflict, (await paid.Shipper.PostAsync($"/loads/{paid.LoadId}/confirm-delivery", null)).StatusCode);
    }

    [Fact]
    public async Task AutoRelease_Before48h_NoOp()
    {
        var s = await DeliveredWithAccountAsync();
        factory.Clock.Advance(TimeSpan.FromHours(47).Add(TimeSpan.FromMinutes(59)));
        await RunAsync(j => j.AutoReleaseAsync(s.LoadId));
        Assert.Equal(LoadStatus.Delivered, (await LoadAsync(s.LoadId)).Status);
        Assert.Empty(await PayoutsAsync(s.LoadId));
    }

    [Fact]
    public async Task AutoRelease_At48h_Completes()
    {
        var s = await DeliveredWithAccountAsync();
        factory.Clock.Advance(TimeSpan.FromHours(48));
        await RunAsync(j => j.AutoReleaseAsync(s.LoadId));
        Assert.Equal(LoadStatus.Completed, (await LoadAsync(s.LoadId)).Status);
        Assert.Equal(PayoutStatus.Sent, Assert.Single(await PayoutsAsync(s.LoadId)).Status);
    }

    [Fact]
    public async Task AutoRelease_WhenDisputed_NoOp()
    {
        var s = await DeliveredWithAccountAsync();
        await factory.WithDbAsync(async db =>
        {
            (await db.Loads.SingleAsync(l => l.Id == s.LoadId)).Status = LoadStatus.Disputed;
            await db.SaveChangesAsync();
        });
        factory.Clock.Advance(TimeSpan.FromHours(49));
        await RunAsync(j => j.AutoReleaseAsync(s.LoadId));
        Assert.Equal(LoadStatus.Disputed, (await LoadAsync(s.LoadId)).Status);
        Assert.Empty(await PayoutsAsync(s.LoadId));
    }

    [Fact]
    public async Task ConfirmAndAutoRelease_Concurrent_PayOnce()
    {
        var s = await DeliveredWithAccountAsync();
        factory.Clock.Advance(TimeSpan.FromHours(48));
        var (shipper, _) = await TestAuth.SignInAsync(factory, await PhoneAsync(s.ShipperUserId));

        var confirm = shipper.PostAsync($"/loads/{s.LoadId}/confirm-delivery", null);
        var confirmAgain = shipper.PostAsync($"/loads/{s.LoadId}/confirm-delivery", null);
        var auto = RunAsync(j => j.AutoReleaseAsync(s.LoadId));
        await Task.WhenAll(confirm, confirmAgain, auto);

        Assert.Single(await PayoutsAsync(s.LoadId));
        Assert.Single(factory.Escrow.Payouts, p => p.LoadId == s.LoadId);
        await factory.WithDbAsync(async db =>
            Assert.Equal(1, await db.LedgerEntries.CountAsync(e => e.LoadId == s.LoadId && e.Type == LedgerEntryType.Commission)));
    }

    private async Task<string> PhoneAsync(Guid userId)
    {
        string phone = "";
        await factory.WithDbAsync(async db => phone = (await db.Users.SingleAsync(u => u.Id == userId)).PhoneNumber!);
        return phone;
    }

    [Fact]
    public async Task Payout_NoActiveAccount_Blocked_ThenSentOnceAccountApproved()
    {
        var s = await DeliverySetup.DeliveredAsync(factory); // no payout account yet
        await s.Shipper.PostAsync($"/loads/{s.LoadId}/confirm-delivery", null);
        Assert.Equal(PayoutStatus.BlockedNoAccount, Assert.Single(await PayoutsAsync(s.LoadId)).Status);
        Assert.DoesNotContain(factory.Escrow.Payouts, p => p.LoadId == s.LoadId);

        await VerificationSetup.AddApprovedPayoutAccountAsync(factory, s.A.Owner);
        await RunAsync(j => j.RetryPayoutsAsync());
        Assert.Equal(PayoutStatus.Sent, Assert.Single(await PayoutsAsync(s.LoadId)).Status);
    }

    [Fact]
    public async Task Payout_FailsThenRetrySucceeds_SameReference()
    {
        var s = await DeliveredWithAccountAsync();
        factory.Escrow.FailNextPayouts = 1;
        await s.Shipper.PostAsync($"/loads/{s.LoadId}/confirm-delivery", null);
        var failed = Assert.Single(await PayoutsAsync(s.LoadId));
        Assert.Equal(PayoutStatus.Failed, failed.Status);
        Assert.Equal("Insufficient Balance", failed.LastError);

        await RunAsync(j => j.RetryPayoutsAsync()); // too soon: backoff not elapsed
        Assert.Equal(PayoutStatus.Failed, Assert.Single(await PayoutsAsync(s.LoadId)).Status);

        factory.Clock.Advance(TimeSpan.FromMinutes(3));
        await RunAsync(j => j.RetryPayoutsAsync());
        Assert.Equal(PayoutStatus.Sent, Assert.Single(await PayoutsAsync(s.LoadId)).Status);
        var calls = factory.Escrow.Payouts.Where(p => p.LoadId == s.LoadId).ToList();
        Assert.Equal(2, calls.Count);
        Assert.All(calls, c => Assert.Equal($"payout-{s.LoadId:N}", c.Reference));
    }

    [Fact]
    public async Task Completed_LedgerReconciles()
    {
        var s = await DeliveredWithAccountAsync();
        await s.Shipper.PostAsync($"/loads/{s.LoadId}/confirm-delivery", null);
        using var scope = factory.Services.CreateScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<ILedger>().ReconcilesAsync(s.LoadId));
    }

    [Fact]
    public async Task LockedRates_UsedEvenIfSettingsChangeAfterAward()
    {
        var s = await DeliveredWithAccountAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<Freight.Api.Shared.Settings.ISettingsService>();
            var current = await settings.GetAsync();
            current.CommissionPercent = 20m;
            await settings.UpdateAsync(current, Guid.NewGuid());
        }
        try
        {
            await s.Shipper.PostAsync($"/loads/{s.LoadId}/confirm-delivery", null);
            Assert.Equal(18400m, factory.Escrow.Payouts.Single(p => p.LoadId == s.LoadId).Amount);
        }
        finally
        {
            using var scope = factory.Services.CreateScope();
            var settings = scope.ServiceProvider.GetRequiredService<Freight.Api.Shared.Settings.ISettingsService>();
            var current = await settings.GetAsync();
            current.CommissionPercent = 8m;
            await settings.UpdateAsync(current, Guid.NewGuid());
        }
    }
}

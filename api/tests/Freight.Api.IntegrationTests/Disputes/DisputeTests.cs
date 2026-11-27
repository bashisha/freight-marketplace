using System.Net;
using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Carriers;
using Freight.Api.IntegrationTests.Delivery;
using Freight.Api.IntegrationTests.Payments;
using Freight.Api.IntegrationTests.Verification;
using Freight.Api.Modules.Disputes;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Payments;
using Freight.Api.Modules.Release;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Freight.Api.IntegrationTests.Disputes;

public class DisputeTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static MultipartFormDataContent Form(string reason = "damaged", string description = "Two bags torn")
    {
        var form = new MultipartFormDataContent { { new StringContent(reason), "reason" }, { new StringContent(description), "description" } };
        var photo = new ByteArrayContent(new byte[256]);
        photo.Headers.ContentType = new("image/jpeg");
        form.Add(photo, "photos", "torn.jpg");
        return form;
    }

    private async Task<Guid> OpenAsync(HttpClient client, Guid loadId)
    {
        var res = await client.PostAsync($"/loads/{loadId}/disputes", Form());
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<IdResponse>())!.Id;
    }

    private async Task ResolveAsync(Guid disputeId, DisputeOutcome outcome)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IDisputeService>().ResolveAsync(disputeId, outcome, "Checked photos and called both parties", Guid.NewGuid());
    }

    private async Task<LoadStatus> StatusAsync(Guid loadId)
    {
        LoadStatus status = default;
        await factory.WithDbAsync(async db => status = await db.Loads.Where(l => l.Id == loadId).Select(l => l.Status).SingleAsync());
        return status;
    }

    [Fact]
    public async Task OpenDispute_FreezesAndBlocksAutoRelease()
    {
        var s = await DeliverySetup.DeliveredAsync(factory);
        await OpenAsync(s.Shipper, s.LoadId);
        Assert.Equal(LoadStatus.Disputed, await StatusAsync(s.LoadId));

        factory.Clock.Advance(TimeSpan.FromHours(49));
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ReleaseJobs>().AutoReleaseAsync(s.LoadId);
        Assert.Equal(LoadStatus.Disputed, await StatusAsync(s.LoadId));
        Assert.DoesNotContain(factory.Escrow.Payouts, p => p.LoadId == s.LoadId);
    }

    [Fact]
    public async Task OpenDispute_ByCarrierInTransit_Allowed()
    {
        var s = await AwardSetup.PaidAsync(factory);
        await DeliverySetup.PickUpAsync(s);
        await OpenAsync(s.A.Client, s.LoadId);
        Assert.Equal(LoadStatus.Disputed, await StatusAsync(s.LoadId));
        var list = await s.Shipper.GetStringAsync($"/loads/{s.LoadId}/disputes");
        Assert.Contains("Two bags torn", list);
    }

    [Fact]
    public async Task OpenDispute_ByUnrelatedUser_404()
    {
        var s = await AwardSetup.PaidAsync(factory);
        Assert.Equal(HttpStatusCode.NotFound, (await s.B.Client.PostAsync($"/loads/{s.LoadId}/disputes", Form())).StatusCode);
        var (stranger, _) = await TestAuth.SignInAsync(factory);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync($"/loads/{s.LoadId}/disputes", Form())).StatusCode);
    }

    [Fact]
    public async Task OpenDispute_OnCompletedLoad_Rejected()
    {
        var s = await DeliverySetup.DeliveredAsync(factory);
        await VerificationSetup.AddApprovedPayoutAccountAsync(factory, s.A.Owner);
        await s.Shipper.PostAsync($"/loads/{s.LoadId}/confirm-delivery", null);
        Assert.Equal(HttpStatusCode.Conflict, (await s.Shipper.PostAsync($"/loads/{s.LoadId}/disputes", Form())).StatusCode);
    }

    [Fact]
    public async Task OpenDispute_WithoutDescription_422()
    {
        var s = await AwardSetup.PaidAsync(factory);
        var res = await s.Shipper.PostAsync($"/loads/{s.LoadId}/disputes", Form(description: " "));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
    }

    [Fact]
    public async Task Resolve_FullRelease_PaysCarrier()
    {
        var s = await DeliverySetup.DeliveredAsync(factory);
        await VerificationSetup.AddApprovedPayoutAccountAsync(factory, s.A.Owner);
        var id = await OpenAsync(s.Shipper, s.LoadId);
        await ResolveAsync(id, DisputeOutcome.FullRelease);
        Assert.Equal(LoadStatus.Completed, await StatusAsync(s.LoadId));
        Assert.Equal(18400m, factory.Escrow.Payouts.Single(p => p.LoadId == s.LoadId).Amount);
    }

    [Fact]
    public async Task Resolve_FullRefund_RefundsFullBidAndReconciles()
    {
        var s = await AwardSetup.PaidAsync(factory);
        var id = await OpenAsync(s.Shipper, s.LoadId);
        await ResolveAsync(id, DisputeOutcome.FullRefund);

        Assert.Equal(LoadStatus.Refunded, await StatusAsync(s.LoadId));
        var refund = factory.Escrow.Refunds.Single(r => r.LoadId == s.LoadId);
        Assert.Equal(20000m, refund.Amount);
        Assert.Equal($"load-{s.LoadId:N}-1", refund.TxRef);
        using var scope = factory.Services.CreateScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<ILedger>().ReconcilesAsync(s.LoadId));
        Assert.DoesNotContain(factory.Escrow.Payouts, p => p.LoadId == s.LoadId);
    }

    [Fact]
    public async Task Resolve_RefundNotSupported_PendingManual()
    {
        var s = await AwardSetup.PaidAsync(factory);
        var id = await OpenAsync(s.Shipper, s.LoadId);
        factory.Escrow.RefundsUnsupported = true;
        try
        {
            await ResolveAsync(id, DisputeOutcome.FullRefund);
        }
        finally
        {
            factory.Escrow.RefundsUnsupported = false;
        }
        Assert.Equal(LoadStatus.Refunded, await StatusAsync(s.LoadId));
        await factory.WithDbAsync(async db =>
        {
            Assert.Equal(RefundStatus.PendingManual, (await db.Refunds.SingleAsync(r => r.LoadId == s.LoadId)).Status);
            Assert.False(await db.LedgerEntries.AnyAsync(e => e.LoadId == s.LoadId && e.Type == LedgerEntryType.Refund));
        });
    }

    [Fact]
    public async Task Resolve_Twice_Rejected_AndRecordsAudit()
    {
        var s = await AwardSetup.PaidAsync(factory);
        var id = await OpenAsync(s.Shipper, s.LoadId);
        await ResolveAsync(id, DisputeOutcome.FullRefund);
        await Assert.ThrowsAsync<Freight.Api.Shared.AlreadyHandledException>(() => ResolveAsync(id, DisputeOutcome.FullRelease));
        await factory.WithDbAsync(async db =>
            Assert.True(await db.AuditEntries.AnyAsync(a => a.EntityId == id && a.Action == "dispute.resolve")));
    }
}

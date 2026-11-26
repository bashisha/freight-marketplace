using Freight.Api.Modules.Payments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Freight.Api.IntegrationTests.Payments;

public class LedgerTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Ledger_EntryCannotBeModified()
    {
        var loadId = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ILedger>().AppendAsync(loadId, LedgerEntryType.Collection, 100m, "tx");
        var db = scope.ServiceProvider.GetRequiredService<Freight.Api.Shared.AppDbContext>();
        var entry = await db.LedgerEntries.SingleAsync(e => e.LoadId == loadId);
        entry.Amount = 1m;
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        db.LedgerEntries.Remove(await db.LedgerEntries.SingleAsync(e => e.LoadId == loadId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Ledger_HeldAndReconciles()
    {
        var loadId = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        var ledger = scope.ServiceProvider.GetRequiredService<ILedger>();
        await ledger.AppendAsync(loadId, LedgerEntryType.Collection, 20000m, "tx");
        Assert.Equal(20000m, await ledger.HeldAsync(loadId));
        Assert.False(await ledger.ReconcilesAsync(loadId));
        await ledger.AppendAsync(loadId, LedgerEntryType.Commission, 1600m, null);
        await ledger.AppendAsync(loadId, LedgerEntryType.CollectionFee, 300m, null);
        await ledger.AppendAsync(loadId, LedgerEntryType.TransferFee, 10m, null);
        await ledger.AppendAsync(loadId, LedgerEntryType.Payout, 18090m, "payout");
        Assert.Equal(0m, await ledger.HeldAsync(loadId));
        Assert.True(await ledger.ReconcilesAsync(loadId));
    }

    [Fact]
    public async Task Ledger_RefundWithAbsorbedFee_Reconciles()
    {
        var loadId = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        var ledger = scope.ServiceProvider.GetRequiredService<ILedger>();
        await ledger.AppendAsync(loadId, LedgerEntryType.Collection, 20000m, "tx");
        await ledger.AppendAsync(loadId, LedgerEntryType.Refund, 20000m, "refund");
        await ledger.AppendAsync(loadId, LedgerEntryType.PlatformFeeAbsorbed, 300m, null);
        Assert.True(await ledger.ReconcilesAsync(loadId));
    }
}

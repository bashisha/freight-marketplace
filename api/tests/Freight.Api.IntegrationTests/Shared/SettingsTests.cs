using Freight.Api.Shared.Audit;
using Freight.Api.Shared.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Freight.Api.IntegrationTests.Shared;

public class SettingsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Settings_DefaultsMatchSpec()
    {
        using var scope = factory.Services.CreateScope();
        var s = await scope.ServiceProvider.GetRequiredService<ISettingsService>().GetAsync();
        Assert.Equal(80, s.DefaultRadiusKm);
        Assert.Equal(48, s.AutoReleaseHours);
        Assert.Equal(30, s.PaymentTimeoutMinutes);
        Assert.Equal(72, s.PayoutAccountHoldHours);
        Assert.Equal(8m, s.CommissionPercent);
        Assert.Equal(24, s.AwardGraceHours);
    }

    [Fact]
    public async Task Settings_Update_WritesAudit()
    {
        var staff = Guid.NewGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<ISettingsService>();
            var s = await svc.GetAsync();
            s.TransferFeeFlat = 15m;
            await svc.UpdateAsync(s, staff);
        }
        await factory.WithDbAsync(async db =>
        {
            Assert.Equal(15m, (await db.PlatformSettings.SingleAsync()).TransferFeeFlat);
            Assert.True(await db.AuditEntries.AnyAsync(a => a.ActorUserId == staff && a.Action == "settings.update"));
        });
    }
}

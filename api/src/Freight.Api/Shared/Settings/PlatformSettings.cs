using Freight.Api.Shared.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Freight.Api.Shared.Settings;

/// <summary>Staff-editable platform settings. Exactly one row (Id = 1).</summary>
public class PlatformSettings
{
    public int Id { get; set; } = 1;
    public decimal CommissionPercent { get; set; } = 8m;
    public decimal CollectionFeePercent { get; set; }
    public decimal TransferFeePercent { get; set; }
    public decimal TransferFeeFlat { get; set; }
    public int DefaultRadiusKm { get; set; } = 80;
    public int MinRadiusKm { get; set; } = 10;
    public int MaxRadiusKm { get; set; } = 200;
    public int AutoReleaseHours { get; set; } = 48;
    public int PaymentTimeoutMinutes { get; set; } = 30;
    public int AwardGraceHours { get; set; } = 24;
    public int PayoutAccountHoldHours { get; set; } = 72;
}

public class PlatformSettingsConfig : IEntityTypeConfiguration<PlatformSettings>
{
    public void Configure(EntityTypeBuilder<PlatformSettings> b)
    {
        b.Property(x => x.Id).ValueGeneratedNever();
        foreach (var p in new[] { nameof(PlatformSettings.CommissionPercent), nameof(PlatformSettings.CollectionFeePercent), nameof(PlatformSettings.TransferFeePercent) })
            b.Property(p).HasPrecision(5, 2);
        b.Property(x => x.TransferFeeFlat).HasPrecision(18, 2);
        b.HasData(new PlatformSettings());
    }
}

public interface ISettingsService
{
    Task<PlatformSettings> GetAsync();
    Task UpdateAsync(PlatformSettings settings, Guid staffUserId);
}

public class SettingsService(AppDbContext db, IAuditLog audit) : ISettingsService
{
    public Task<PlatformSettings> GetAsync() => db.PlatformSettings.AsNoTracking().SingleAsync();

    public async Task UpdateAsync(PlatformSettings settings, Guid staffUserId)
    {
        var current = await db.PlatformSettings.SingleAsync();
        var before = new PlatformSettings();
        db.Entry(before).CurrentValues.SetValues(current);
        settings.Id = current.Id;
        db.Entry(current).CurrentValues.SetValues(settings);
        await db.SaveChangesAsync();
        await audit.RecordAsync(staffUserId, "settings.update", nameof(PlatformSettings), Guid.Empty, new { before, after = settings });
    }
}

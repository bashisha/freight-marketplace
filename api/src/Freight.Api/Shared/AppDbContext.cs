using Freight.Api.Modules.Accounts;
using Freight.Api.Modules.Bids;
using Freight.Api.Modules.Carriers;
using Freight.Api.Modules.Delivery;
using Freight.Api.Modules.Disputes;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Notifications;
using Freight.Api.Modules.Shippers;
using Freight.Api.Modules.Verification;
using Freight.Api.Modules.Payments;
using Freight.Api.Modules.Release;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Freight.Api.Shared.Audit;
using Freight.Api.Shared.Settings;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.Shared;

public class AppDbContext(DbContextOptions<AppDbContext> options, TimeProvider clock) : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<PlatformSettings> PlatformSettings => Set<PlatformSettings>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<OtpCode> OtpCodes => Set<OtpCode>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<StaffSetupToken> StaffSetupTokens => Set<StaffSetupToken>();
    public DbSet<OrphanedPayment> OrphanedPayments => Set<OrphanedPayment>();
    public DbSet<Carrier> Carriers => Set<Carrier>();
    public DbSet<CarrierMember> CarrierMembers => Set<CarrierMember>();
    public DbSet<TruckType> TruckTypes => Set<TruckType>();
    public DbSet<Truck> Trucks => Set<Truck>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<ShipperOrg> ShipperOrgs => Set<ShipperOrg>();
    public DbSet<ShipperMember> ShipperMembers => Set<ShipperMember>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<PayoutAccount> PayoutAccounts => Set<PayoutAccount>();
    public DbSet<CargoType> CargoTypes => Set<CargoType>();
    public DbSet<Load> Loads => Set<Load>();
    public DbSet<Bid> Bids => Set<Bid>();
    public DbSet<PaymentAttempt> PaymentAttempts => Set<PaymentAttempt>();
    public DbSet<DeliveryCheckpoint> DeliveryCheckpoints => Set<DeliveryCheckpoint>();
    public DbSet<Payout> Payouts => Set<Payout>();
    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<Dispute> Disputes => Set<Dispute>();
    public DbSet<DeviceToken> DeviceTokens => Set<DeviceToken>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        BeforeSave();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        BeforeSave();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    private void BeforeSave()
    {
        var now = clock.GetUtcNow();
        foreach (var e in ChangeTracker.Entries())
        {
            if (e.Entity is LedgerEntry && e.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Ledger entries are append-only.");
            if (e.Entity is AuditEntry && e.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("Audit entries are append-only.");
            if (e.State == EntityState.Added && e.Entity is Entity entity && entity.CreatedAt == default)
                entity.CreatedAt = now;
        }
    }
}

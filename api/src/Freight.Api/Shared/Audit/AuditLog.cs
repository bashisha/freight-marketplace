using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Freight.Api.Shared.Audit;

public class AuditEntry : Entity
{
    public Guid? ActorUserId { get; set; }
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public Guid EntityId { get; set; }
    public string? DetailsJson { get; set; }
}

public class AuditEntryConfig : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> b)
    {
        b.Property(x => x.Action).HasMaxLength(100);
        b.Property(x => x.EntityType).HasMaxLength(100);
        b.HasIndex(x => new { x.EntityType, x.EntityId });
        b.HasIndex(x => x.ActorUserId);
        b.HasIndex(x => x.CreatedAt);
    }
}

public interface IAuditLog
{
    Task RecordAsync(Guid? actorUserId, string action, string entityType, Guid entityId, object? details = null);
}

/// <summary>Writes audit entries in their own save so they are kept even if the caller later fails.</summary>
public class AuditLog(AppDbContext db) : IAuditLog
{
    public async Task RecordAsync(Guid? actorUserId, string action, string entityType, Guid entityId, object? details = null)
    {
        db.AuditEntries.Add(new AuditEntry
        {
            ActorUserId = actorUserId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            DetailsJson = details is null ? null : JsonSerializer.Serialize(details),
        });
        await db.SaveChangesAsync();
    }
}

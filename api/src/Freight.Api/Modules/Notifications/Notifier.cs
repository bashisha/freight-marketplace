using System.Text.Json;
using Freight.Api.Modules.Accounts;
using Freight.Api.Modules.Bids;
using Freight.Api.Modules.Loads;
using Freight.Api.Shared;
using Freight.Api.Shared.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Freight.Api.Modules.Notifications;

public class DeviceToken : Entity
{
    public Guid UserId { get; set; }
    public string Token { get; set; } = "";
    public string Platform { get; set; } = "";
}

public class DeviceTokenConfig : IEntityTypeConfiguration<DeviceToken>
{
    public void Configure(EntityTypeBuilder<DeviceToken> b)
    {
        b.Property(x => x.Token).HasMaxLength(400);
        b.Property(x => x.Platform).HasMaxLength(20);
        b.HasIndex(x => x.Token).IsUnique();
        b.HasIndex(x => x.UserId);
    }
}

public record NotificationText(string Title, string Body);

/// <summary>
/// Notification copy, loaded from notification-templates.{culture}.json next to the app. The default culture is Tigrinya;
/// missing Tigrinya entries fall back to English until the owner provides them.
/// </summary>
public class NotificationTemplates
{
    private readonly Dictionary<string, Dictionary<string, NotificationText>> _byCulture = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _culture;

    public NotificationTemplates(IConfiguration config)
    {
        _culture = config["Notifications:Culture"] ?? "ti";
        var dir = Path.Combine(AppContext.BaseDirectory, "Modules", "Notifications");
        foreach (var file in Directory.Exists(dir) ? Directory.GetFiles(dir, "notification-templates.*.json") : [])
        {
            var culture = Path.GetFileNameWithoutExtension(file).Split('.').Last();
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var map = new Dictionary<string, NotificationText>();
            foreach (var p in doc.RootElement.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Object))
                map[p.Name] = new NotificationText(p.Value.GetProperty("title").GetString()!, p.Value.GetProperty("body").GetString()!);
            _byCulture[culture] = map;
        }
    }

    public NotificationText For(NotificationType type, IReadOnlyDictionary<string, string> data)
    {
        var key = type.ToString();
        var text = _byCulture.GetValueOrDefault(_culture)?.GetValueOrDefault(key)
                   ?? _byCulture.GetValueOrDefault("en")?.GetValueOrDefault(key)
                   ?? new NotificationText(key, key);
        string Fill(string s) => data.Aggregate(s, (acc, kv) => acc.Replace("{" + kv.Key + "}", kv.Value));
        return new NotificationText(Fill(text.Title), Fill(text.Body));
    }
}

public class Notifier(AppDbContext db, IPushSender push, ISmsSender sms, NotificationTemplates templates, ILogger<Notifier> log) : INotifier
{
    /// <summary>Events important enough to also send by SMS, since push is unreliable on many Android phones.</summary>
    public static readonly HashSet<NotificationType> Critical =
    [
        NotificationType.BidAwarded, NotificationType.PaymentReceived, NotificationType.PayoutSent,
        NotificationType.DisputeOpened, NotificationType.DisputeResolved, NotificationType.AccountSuspended,
    ];

    public async Task NotifyAsync(Guid userId, NotificationType type, IReadOnlyDictionary<string, string> data)
    {
        try
        {
            var text = templates.For(type, data);
            var payload = new Dictionary<string, string>(data) { ["type"] = type.ToString() };
            var tokens = await db.DeviceTokens.Where(d => d.UserId == userId).Select(d => d.Token).ToListAsync();
            foreach (var token in tokens)
            {
                try
                {
                    if (await push.SendAsync(token, text.Title, text.Body, payload) == PushResult.InvalidToken)
                        await db.DeviceTokens.Where(d => d.Token == token).ExecuteDeleteAsync();
                }
                catch (Exception ex)
                {
                    log.LogWarning(ex, "Push {Type} to user {UserId} failed", type, userId);
                }
            }

            if (Critical.Contains(type))
            {
                var phone = await db.Users.Where(u => u.Id == userId).Select(u => u.PhoneNumber).SingleOrDefaultAsync();
                if (phone is not null) await sms.SendAsync(phone, text.Body);
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Notification {Type} to user {UserId} failed", type, userId);
        }
    }
}

/// <summary>When a load opens, tell carriers whose trucks were recently seen nearby and can carry it.</summary>
public class NearbyLoadNotifier(AppDbContext db, INotifier notifier, ISettingsService settings, TimeProvider clock) : ILoadPublishedHook
{
    public static readonly TimeSpan LocationFreshness = TimeSpan.FromHours(24);

    public async Task OnPublishedAsync(Load load)
    {
        var radiusMeters = (await settings.GetAsync()).DefaultRadiusKm * 1000.0;
        var since = clock.GetUtcNow() - LocationFreshness;
        var carrierIds = await db.Trucks.AsNoTracking()
            .Where(t => t.LastKnownLocation != null && t.LastLocationAt >= since
                        && t.TruckTypeId == load.RequiredTruckTypeId && t.CapacityTonnes >= load.WeightTonnes
                        && t.LastKnownLocation.IsWithinDistance(load.Pickup, radiusMeters))
            .Select(t => t.CarrierId).Distinct().ToListAsync();
        var users = await db.CarrierMembers.AsNoTracking()
            .Where(m => carrierIds.Contains(m.CarrierId) && (m.IsOwner || m.CanBid))
            .Select(m => m.UserId).Distinct().ToListAsync();
        foreach (var user in users)
            await notifier.NotifyAsync(user, NotificationType.NewNearbyLoad, new Dictionary<string, string> { ["loadId"] = load.Id.ToString() });
    }
}

public record DeviceRequest(string Token, string Platform);

public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotifications(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/me/devices").RequireAuthorization();

        g.MapPost("/", async (DeviceRequest req, ICurrentUser me, AppDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(req.Token) || req.Token.Length > 400)
                throw new DomainException("token_invalid", "Invalid device token.", StatusCodes.Status422UnprocessableEntity);
            // A device token belongs to whoever signed in on that phone most recently.
            var existing = await db.DeviceTokens.SingleOrDefaultAsync(d => d.Token == req.Token);
            if (existing is null) db.DeviceTokens.Add(new DeviceToken { UserId = me.UserId, Token = req.Token, Platform = req.Platform ?? "" });
            else existing.UserId = me.UserId;
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        g.MapDelete("/{token}", async (string token, ICurrentUser me, AppDbContext db) =>
        {
            await db.DeviceTokens.Where(d => d.Token == token && d.UserId == me.UserId).ExecuteDeleteAsync();
            return Results.NoContent();
        });

        return app;
    }
}

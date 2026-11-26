namespace Freight.Api.Modules.Notifications;

public enum NotificationType
{
    NewNearbyLoad, NewBid, BidAwarded, LoadClosed, PaymentReceived, PaymentFailed, PickedUp, Delivered, DeliveryConfirmed,
    AutoReleased, PayoutSent, PayoutFailed, DocumentApproved, DocumentRejected, DisputeOpened, DisputeResolved,
}

public interface INotifier
{
    /// <summary>Best-effort: never throws to the caller.</summary>
    Task NotifyAsync(Guid userId, NotificationType type, IReadOnlyDictionary<string, string> data);
}

/// <summary>Placeholder until the push/SMS notifier is wired (Task 14).</summary>
public class NullNotifier : INotifier
{
    public Task NotifyAsync(Guid userId, NotificationType type, IReadOnlyDictionary<string, string> data) => Task.CompletedTask;
}

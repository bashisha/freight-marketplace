namespace Freight.Api.Modules.Notifications;

public enum NotificationType
{
    NewNearbyLoad, NewBid, BidAwarded, LoadClosed, PaymentReceived, PaymentFailed, PickedUp, Delivered, DeliveryConfirmed,
    AutoReleased, PayoutSent, PayoutFailed, DocumentApproved, DocumentRejected, DisputeOpened, DisputeResolved,
    BidWithdrawn, AccountSuspended,
}

public interface INotifier
{
    /// <summary>Best-effort: never throws to the caller.</summary>
    Task NotifyAsync(Guid userId, NotificationType type, IReadOnlyDictionary<string, string> data);
}

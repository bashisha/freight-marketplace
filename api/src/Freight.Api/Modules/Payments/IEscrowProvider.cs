using Freight.Api.Modules.Verification;

namespace Freight.Api.Modules.Payments;

public record CollectionRequest(Guid LoadId, string TxRef, decimal Amount, string PayerPhone, string? ReturnUrl);
public record CheckoutSession(string CheckoutUrl, string TxRef);
public record CollectionStatus(bool Paid, decimal Amount, string? ProviderRef);
public record PayoutRequest(Guid LoadId, string Reference, decimal Amount, PayoutAccount Account);
public record TransferResult(bool Accepted, string? ProviderRef, string? Error);
public record RefundRequest(Guid LoadId, string TxRef, decimal Amount, string Reference, string Reason);
public record RefundResult(bool Accepted, string? Error);

/// <summary>
/// Everything that moves the shipper's money: collect into escrow, pay the carrier, refund the shipper.
/// The swap point if legal advice rules out the platform holding funds (licensed escrow partner, split-at-release, ...).
/// </summary>
public interface IEscrowProvider
{
    Task<CheckoutSession> StartCollectionAsync(CollectionRequest r);
    /// <summary>Asks the provider directly; webhook bodies are never trusted on their own.</summary>
    Task<CollectionStatus> VerifyCollectionAsync(string txRef);
    Task<TransferResult> PayOutAsync(PayoutRequest r);
    Task<RefundResult> RefundAsync(RefundRequest r);
    bool VerifyWebhookSignature(string body, Microsoft.AspNetCore.Http.IHeaderDictionary headers);
}

using System.Collections.Concurrent;
using Freight.Api.Modules.Payments;
using Microsoft.AspNetCore.Http;

namespace Freight.Api.IntegrationTests.Fakes;

/// <summary>Stands in for Chapa. Tests decide what each tx_ref has been paid and whether payouts succeed.</summary>
public class FakeEscrowProvider : IEscrowProvider
{
    public const string GoodSignature = "good-signature";

    public ConcurrentDictionary<string, CollectionRequest> Collections { get; } = new();
    public ConcurrentDictionary<string, decimal> Paid { get; } = new();
    public ConcurrentQueue<PayoutRequest> Payouts { get; } = new();
    public ConcurrentQueue<RefundRequest> Refunds { get; } = new();
    /// <summary>Number of upcoming payout calls that should fail.</summary>
    public int FailNextPayouts;
    public bool RefundsUnsupported;
    /// <summary>Next payout is carried out by the provider but the response is lost (we see a failure).</summary>
    public bool AcceptButReportFailureNext;
    public ConcurrentDictionary<string, bool> Transferred { get; } = new();

    public Task<CheckoutSession> StartCollectionAsync(CollectionRequest r)
    {
        Collections[r.TxRef] = r;
        return Task.FromResult(new CheckoutSession($"https://checkout.test/{r.TxRef}", r.TxRef));
    }

    public Task<CollectionStatus> VerifyCollectionAsync(string txRef) =>
        Task.FromResult(Paid.TryGetValue(txRef, out var amount)
            ? new CollectionStatus(true, amount, $"chapa-{txRef}")
            : new CollectionStatus(false, 0m, null));

    public Task<TransferResult> PayOutAsync(PayoutRequest r)
    {
        Payouts.Enqueue(r);
        if (AcceptButReportFailureNext)
        {
            AcceptButReportFailureNext = false;
            Transferred[r.Reference] = true;
            return Task.FromResult(new TransferResult(false, null, "timeout"));
        }
        if (Interlocked.Decrement(ref FailNextPayouts) >= 0) return Task.FromResult(new TransferResult(false, null, "Insufficient Balance"));
        Interlocked.Exchange(ref FailNextPayouts, 0);
        Transferred[r.Reference] = true;
        return Task.FromResult(new TransferResult(true, $"chapa-{r.Reference}", null));
    }

    public Task<PayoutCheck> VerifyPayoutAsync(string reference) =>
        Task.FromResult(Transferred.ContainsKey(reference) ? PayoutCheck.Succeeded : PayoutCheck.NotFound);

    public Task<RefundResult> RefundAsync(RefundRequest r)
    {
        Refunds.Enqueue(r);
        return Task.FromResult(RefundsUnsupported ? new RefundResult(false, "manual_refund_required") : new RefundResult(true, null));
    }

    public bool VerifyWebhookSignature(string body, IHeaderDictionary headers) => headers["x-chapa-signature"] == GoodSignature;

    /// <summary>Simulates the shipper completing checkout for the most recent collection on the load.</summary>
    public string PayLatest(Guid loadId, decimal? amount = null)
    {
        var c = Collections.Values.Where(x => x.LoadId == loadId).OrderBy(x => x.TxRef).Last();
        Paid[c.TxRef] = amount ?? c.Amount;
        return c.TxRef;
    }
}

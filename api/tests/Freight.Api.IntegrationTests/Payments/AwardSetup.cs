using System.Net.Http.Json;
using System.Text;
using Freight.Api.IntegrationTests.Bids;
using Freight.Api.IntegrationTests.Fakes;
using Freight.Api.IntegrationTests.Loads;
using Freight.Api.IntegrationTests.Verification;

namespace Freight.Api.IntegrationTests.Payments;

public record AwardResponse(string CheckoutUrl, string TxRef);

/// <summary>A load with bids from two verified carriers; A bids 20,000 and B bids 21,000.</summary>
public record BiddingScenario(HttpClient Shipper, Guid ShipperUserId, Guid LoadId, VerifiedCarrier A, Guid BidA, VerifiedCarrier B, Guid BidB);

public static class AwardSetup
{
    public static async Task<BiddingScenario> BiddingAsync(ApiFactory f, Action<Dictionary<string, object?>>? loadChange = null)
    {
        var (shipper, shipperId) = await TestAuth.SignInAsync(f);
        var loadId = await LoadSetup.PostAsync(f, shipper, loadChange);
        var a = await VerificationSetup.CreateVerifiedCarrierAsync(f);
        var b = await VerificationSetup.CreateVerifiedCarrierAsync(f);
        var bidA = await BidSetup.PlaceAsync(a, loadId, 20000m);
        var bidB = await BidSetup.PlaceAsync(b, loadId, 21000m);
        return new BiddingScenario(shipper, shipperId, loadId, a, bidA, b, bidB);
    }

    public static async Task<AwardResponse> AwardAsync(BiddingScenario s, Guid? bidId = null)
    {
        var res = await s.Shipper.PostAsJsonAsync($"/loads/{s.LoadId}/award", new { bidId = bidId ?? s.BidA });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<AwardResponse>())!;
    }

    public static Task<HttpResponseMessage> WebhookAsync(ApiFactory f, string txRef, string signature = FakeEscrowProvider.GoodSignature)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/payments/chapa/webhook")
        {
            Content = new StringContent($$"""{"event":"charge.success","tx_ref":"{{txRef}}","status":"success"}""", Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("x-chapa-signature", signature);
        return f.CreateClient().SendAsync(req);
    }

    /// <summary>Awards bid A and completes payment: the load ends AwardedPaid.</summary>
    public static async Task<BiddingScenario> PaidAsync(ApiFactory f, Action<Dictionary<string, object?>>? loadChange = null)
    {
        var s = await BiddingAsync(f, loadChange);
        await AwardAsync(s);
        (await WebhookAsync(f, f.Escrow.PayLatest(s.LoadId))).EnsureSuccessStatusCode();
        return s;
    }
}

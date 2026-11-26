using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Freight.Api.Modules.Verification;
using Microsoft.Extensions.Options;

namespace Freight.Api.Modules.Payments;

public class ChapaOptions
{
    public string SecretKey { get; set; } = "";
    /// <summary>The webhook secret hash set in the Chapa dashboard (Profile settings → Webhooks).</summary>
    public string WebhookSecret { get; set; } = "";
    public string BaseUrl { get; set; } = "https://api.chapa.co/v1/";
    /// <summary>Chapa's bank_code for telebirr wallets. Not documented: read it from GET /v1/banks for the merchant account.</summary>
    public string TelebirrBankCode { get; set; } = "";
    /// <summary>Where Chapa sends the shipper after checkout (a page or deep link in the mobile app).</summary>
    public string? ReturnUrl { get; set; }
    public string? CallbackUrl { get; set; }
}

/// <summary>
/// Chapa (Ethiopian payment gateway) as the escrow provider: collect the full bid into the platform's Chapa balance,
/// later pay the carrier with the Transfers API, or refund the shipper. Endpoints per developer.chapa.co (checked 2026-11-25).
/// </summary>
public class ChapaEscrowProvider(HttpClient http, IOptions<ChapaOptions> options) : IEscrowProvider
{
    private ChapaOptions O => options.Value;

    private HttpRequestMessage Request(HttpMethod method, string path, HttpContent? content = null)
    {
        var req = new HttpRequestMessage(method, path) { Content = content };
        req.Headers.Authorization = new("Bearer", O.SecretKey);
        return req;
    }

    /// <summary>Chapa wants 10-digit local numbers (09…/07…).</summary>
    private static string Local(string e164) => e164.StartsWith("+251") ? "0" + e164[4..] : e164;

    public async Task<CheckoutSession> StartCollectionAsync(CollectionRequest r)
    {
        var body = new Dictionary<string, object?>
        {
            ["amount"] = r.Amount,
            ["currency"] = "ETB",
            ["tx_ref"] = r.TxRef,
            ["phone_number"] = Local(r.PayerPhone),
            ["return_url"] = r.ReturnUrl ?? O.ReturnUrl,
            ["callback_url"] = O.CallbackUrl,
            ["customization"] = new { title = "Load payment" },
        };
        using var res = await http.SendAsync(Request(HttpMethod.Post, "transaction/initialize", JsonContent.Create(body)));
        using var json = await ReadAsync(res);
        if (!res.IsSuccessStatusCode || Str(json.RootElement, "status") != "success")
            throw new InvalidOperationException($"Chapa initialize failed: {Str(json.RootElement, "message")}");
        return new CheckoutSession(json.RootElement.GetProperty("data").GetProperty("checkout_url").GetString()!, r.TxRef);
    }

    public async Task<CollectionStatus> VerifyCollectionAsync(string txRef)
    {
        using var res = await http.SendAsync(Request(HttpMethod.Get, $"transaction/verify/{Uri.EscapeDataString(txRef)}"));
        if (!res.IsSuccessStatusCode) return new CollectionStatus(false, 0m, null);
        using var json = await ReadAsync(res);
        if (!json.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return new CollectionStatus(false, 0m, null);
        var paid = Str(data, "status") == "success" && (Str(data, "currency") ?? "ETB") == "ETB";
        return new CollectionStatus(paid, Dec(data, "amount"), Str(data, "reference"));
    }

    public async Task<TransferResult> PayOutAsync(PayoutRequest r)
    {
        var a = r.Account;
        var body = new Dictionary<string, object?>
        {
            ["account_name"] = a.AccountName,
            ["account_number"] = a.Kind == PayoutKind.Telebirr ? Local(a.AccountNumber) : a.AccountNumber,
            ["amount"] = r.Amount,
            ["currency"] = "ETB",
            ["reference"] = r.Reference,
            ["bank_code"] = a.Kind == PayoutKind.Telebirr ? O.TelebirrBankCode : a.BankCode,
        };
        using var res = await http.SendAsync(Request(HttpMethod.Post, "transfers", JsonContent.Create(body)));
        using var json = await ReadAsync(res);
        var ok = res.IsSuccessStatusCode && Str(json.RootElement, "status") == "success";
        return ok
            ? new TransferResult(true, json.RootElement.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : r.Reference, null)
            : new TransferResult(false, null, Str(json.RootElement, "message") ?? $"HTTP {(int)res.StatusCode}");
    }

    /// <summary>
    /// GET transfers/verify/{reference}. When the answer is unclear (network error, unexpected body) this reports Pending,
    /// so the caller waits and asks again instead of sending money twice.
    /// </summary>
    public async Task<PayoutCheck> VerifyPayoutAsync(string reference)
    {
        try
        {
            using var res = await http.SendAsync(Request(HttpMethod.Get, $"transfers/verify/{Uri.EscapeDataString(reference)}"));
            if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return PayoutCheck.NotFound;
            using var json = await ReadAsync(res);
            if (!res.IsSuccessStatusCode || !json.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                return PayoutCheck.Pending;
            return Str(data, "status")?.ToLowerInvariant() switch
            {
                "success" or "successful" => PayoutCheck.Succeeded,
                "failed" or "cancelled" or "reversed" => PayoutCheck.Failed,
                _ => PayoutCheck.Pending,
            };
        }
        catch (HttpRequestException)
        {
            return PayoutCheck.Pending;
        }
    }

    public async Task<RefundResult> RefundAsync(RefundRequest r)
    {
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["reason"] = r.Reason,
            ["amount"] = r.Amount.ToString("0.00", CultureInfo.InvariantCulture),
            ["reference"] = r.Reference,
        });
        using var res = await http.SendAsync(Request(HttpMethod.Post, $"refund/{Uri.EscapeDataString(r.TxRef)}", form));
        using var json = await ReadAsync(res);
        return res.IsSuccessStatusCode && Str(json.RootElement, "status") == "success"
            ? new RefundResult(true, null)
            : new RefundResult(false, Str(json.RootElement, "message") ?? "manual_refund_required");
    }

    /// <summary>
    /// Chapa sends x-chapa-signature = HMAC-SHA256(payload, webhook secret) and chapa-signature = HMAC-SHA256(secret, secret).
    /// Either is accepted, per Chapa's docs; payment state is still confirmed with a verify call before anything changes.
    /// </summary>
    public bool VerifyWebhookSignature(string body, Microsoft.AspNetCore.Http.IHeaderDictionary headers)
    {
        if (string.IsNullOrEmpty(O.WebhookSecret)) return false;
        var key = Encoding.UTF8.GetBytes(O.WebhookSecret);
        static bool Same(string expectedHex, string? actual) =>
            actual is not null && CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(expectedHex), Encoding.ASCII.GetBytes(actual.Trim().ToLowerInvariant()));

        var payloadSig = Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
        if (Same(payloadSig, headers["x-chapa-signature"].FirstOrDefault())) return true;
        var secretSig = Convert.ToHexString(HMACSHA256.HashData(key, key)).ToLowerInvariant();
        return Same(secretSig, headers["chapa-signature"].FirstOrDefault());
    }

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage res)
    {
        var text = await res.Content.ReadAsStringAsync();
        try { return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text); }
        catch (JsonException) { return JsonDocument.Parse("{}"); }
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static decimal Dec(JsonElement e, string name) =>
        !e.TryGetProperty(name, out var v) ? 0m
        : v.ValueKind == JsonValueKind.Number ? v.GetDecimal()
        : decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 0m;
}

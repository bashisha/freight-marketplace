using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Freight.Api.Modules.Payments;
using Freight.Api.Modules.Verification;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Freight.Api.Tests.Payments;

public class ChapaEscrowProviderTests
{
    private class StubHandler(Func<HttpRequestMessage, string> respond) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request, body));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(respond(request), Encoding.UTF8, "application/json") };
        }
    }

    private static readonly ChapaOptions Options = new()
    {
        SecretKey = "CHASECK_TEST-abc", WebhookSecret = "whsec", TelebirrBankCode = "855", BaseUrl = "https://api.chapa.co/v1/",
    };

    private static (ChapaEscrowProvider Provider, StubHandler Handler) Create(Func<HttpRequestMessage, string> respond)
    {
        var handler = new StubHandler(respond);
        var http = new HttpClient(handler) { BaseAddress = new Uri(Options.BaseUrl) };
        return (new ChapaEscrowProvider(http, Microsoft.Extensions.Options.Options.Create(Options)), handler);
    }

    [Fact]
    public async Task Initialize_SendsAmountTxRefAndBearer()
    {
        var (provider, handler) = Create(_ => """{"status":"success","data":{"checkout_url":"https://checkout.chapa.co/checkout/payment/xyz"}}""");
        var session = await provider.StartCollectionAsync(new CollectionRequest(Guid.NewGuid(), "load-1-1", 20000m, "+251911234567", "https://app/return"));

        Assert.Equal("https://checkout.chapa.co/checkout/payment/xyz", session.CheckoutUrl);
        var (req, body) = Assert.Single(handler.Calls);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("https://api.chapa.co/v1/transaction/initialize", req.RequestUri!.ToString());
        Assert.Equal("Bearer", req.Headers.Authorization!.Scheme);
        Assert.Equal("CHASECK_TEST-abc", req.Headers.Authorization.Parameter);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(20000m, json.RootElement.GetProperty("amount").GetDecimal());
        Assert.Equal("ETB", json.RootElement.GetProperty("currency").GetString());
        Assert.Equal("load-1-1", json.RootElement.GetProperty("tx_ref").GetString());
        Assert.Equal("0911234567", json.RootElement.GetProperty("phone_number").GetString()); // Chapa wants 10-digit local format
    }

    [Fact]
    public async Task Verify_ParsesPaidAmount()
    {
        var (provider, handler) = Create(_ => """{"status":"success","data":{"status":"success","amount":20000,"currency":"ETB","reference":"APabc"}}""");
        var status = await provider.VerifyCollectionAsync("load-1-1");
        Assert.True(status.Paid);
        Assert.Equal(20000m, status.Amount);
        Assert.Equal("APabc", status.ProviderRef);
        Assert.Equal("https://api.chapa.co/v1/transaction/verify/load-1-1", handler.Calls.Single().Request.RequestUri!.ToString());
    }

    [Fact]
    public async Task Verify_Pending_NotPaid()
    {
        var (provider, _) = Create(_ => """{"status":"success","data":{"status":"pending","amount":20000,"currency":"ETB"}}""");
        Assert.False((await provider.VerifyCollectionAsync("x")).Paid);
    }

    [Fact]
    public async Task Transfer_Telebirr_UsesConfiguredTelebirrBankCode()
    {
        var (provider, handler) = Create(_ => """{"status":"success","message":"Transfer Queued Successfully","data":"payout-1"}""");
        var account = new PayoutAccount { Kind = PayoutKind.Telebirr, BankCode = "telebirr", AccountNumber = "+251911234567", AccountName = "Haile G" };
        var result = await provider.PayOutAsync(new PayoutRequest(Guid.NewGuid(), "payout-1", 18090m, account));

        Assert.True(result.Accepted);
        var (req, body) = handler.Calls.Single();
        Assert.Equal("https://api.chapa.co/v1/transfers", req.RequestUri!.ToString());
        using var json = JsonDocument.Parse(body);
        Assert.Equal("855", json.RootElement.GetProperty("bank_code").GetString());
        Assert.Equal("0911234567", json.RootElement.GetProperty("account_number").GetString());
        Assert.Equal("payout-1", json.RootElement.GetProperty("reference").GetString());
        Assert.Equal(18090m, json.RootElement.GetProperty("amount").GetDecimal());
    }

    [Fact]
    public async Task Transfer_ErrorResponse_NotAccepted()
    {
        var handler = new StubHandler(_ => "");
        var http = new HttpClient(new FailingHandler()) { BaseAddress = new Uri(Options.BaseUrl) };
        var provider = new ChapaEscrowProvider(http, Microsoft.Extensions.Options.Options.Create(Options));
        var account = new PayoutAccount { Kind = PayoutKind.Bank, BankCode = "656", AccountNumber = "1000123", AccountName = "x" };
        var result = await provider.PayOutAsync(new PayoutRequest(Guid.NewGuid(), "payout-2", 100m, account));
        Assert.False(result.Accepted);
        Assert.Contains("Insufficient Balance", result.Error);
    }

    private class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("""{"status":"failed","message":"Insufficient Balance"}"""),
            });
    }

    [Fact]
    public void WebhookSignature_ValidAndTampered()
    {
        var (provider, _) = Create(_ => "");
        const string body = """{"event":"charge.success","tx_ref":"load-1-1"}""";
        var sig = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes("whsec"), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

        Assert.True(provider.VerifyWebhookSignature(body, new HeaderDictionary { ["x-chapa-signature"] = sig }));
        Assert.False(provider.VerifyWebhookSignature(body.Replace("load-1-1", "load-9-9"), new HeaderDictionary { ["x-chapa-signature"] = sig }));
        Assert.False(provider.VerifyWebhookSignature(body, new HeaderDictionary()));
    }

    [Theory]
    [InlineData("success", PayoutCheck.Succeeded)]
    [InlineData("pending", PayoutCheck.Pending)]
    [InlineData("failed", PayoutCheck.Failed)]
    public async Task VerifyPayout_MapsStatus(string chapaStatus, PayoutCheck expected)
    {
        var (provider, handler) = Create(_ => "{\"status\":\"success\",\"data\":{\"status\":\"" + chapaStatus + "\",\"reference\":\"payout-1\"}}");
        Assert.Equal(expected, await provider.VerifyPayoutAsync("payout-1"));
        Assert.Equal("https://api.chapa.co/v1/transfers/verify/payout-1", handler.Calls.Single().Request.RequestUri!.ToString());
    }
}

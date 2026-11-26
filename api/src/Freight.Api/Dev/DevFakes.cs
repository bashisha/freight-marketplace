using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using Freight.Api.Modules.Accounts;
using Freight.Api.Modules.Payments;
using Freight.Api.Shared;

namespace Freight.Api.Dev;

/// <summary>
/// Local-demo and end-to-end-test helpers. Registered only when the environment is Development AND Dev:Fakes is true;
/// they are never available in Testing, Staging or Production.
/// </summary>
public static class DevFakes
{
    public static bool Enabled(IHostEnvironment env, IConfiguration config) =>
        env.IsDevelopment() && config.GetValue("Dev:Fakes", false);

    public static IServiceCollection AddDevFakes(this IServiceCollection services)
    {
        // Registered after the real providers, so these win when the services are resolved.
        services.AddSingleton<CapturingSmsSender>();
        services.AddSingleton<ISmsSender>(sp => sp.GetRequiredService<CapturingSmsSender>());
        services.AddSingleton<DevEscrowProvider>();
        services.AddSingleton<IEscrowProvider>(sp => sp.GetRequiredService<DevEscrowProvider>());
        return services;
    }

    public static IEndpointRouteBuilder MapDevFakes(this IEndpointRouteBuilder app)
    {
        var dev = app.MapGroup("/dev").AllowAnonymous();

        dev.MapGet("/last-sms", (string phone, CapturingSmsSender sms) =>
            PhoneNumber.TryNormalize(phone, out var e164) && sms.Last.TryGetValue(e164, out var text)
                ? Results.Ok(new { text })
                : Results.NotFound());

        dev.MapGet("/checkout/{txRef}", (string txRef, DevEscrowProvider escrow) =>
        {
            if (!escrow.Collections.TryGetValue(txRef, out var c)) return Results.NotFound();
            var amount = c.Amount.ToString("N0", CultureInfo.InvariantCulture);
            var html = $$"""
                <!doctype html><html><head><meta name="viewport" content="width=device-width,initial-scale=1">
                <title>Dev checkout</title>
                <style>body{font-family:system-ui;margin:2rem;max-width:28rem}button{font-size:1.2rem;padding:.8rem 1.6rem}</style></head>
                <body><p><strong>Development checkout</strong> — no real money moves.</p>
                <p>Pay <strong>ETB {{amount}}</strong> for {{WebUtility.HtmlEncode(txRef)}}</p>
                <form method="post" action="/dev/checkout/{{WebUtility.UrlEncode(txRef)}}/pay"><button type="submit">Pay</button></form>
                </body></html>
                """;
            return Results.Content(html, "text/html");
        });

        dev.MapPost("/checkout/{txRef}/pay", async (string txRef, DevEscrowProvider escrow, IPaymentService payments, IConfiguration config) =>
        {
            if (!escrow.MarkPaid(txRef)) return Results.NotFound();
            await payments.HandleCollectionAsync(txRef); // what Chapa's webhook would trigger
            return Results.Redirect(config["Chapa:ReturnUrl"] ?? "/");
        }).DisableAntiforgery();

        return app;
    }
}

/// <summary>Keeps the last SMS per phone so the demo / e2e tests can read sign-in codes.</summary>
public class CapturingSmsSender(ILogger<CapturingSmsSender> log) : ISmsSender
{
    public ConcurrentDictionary<string, string> Last { get; } = new();

    public Task SendAsync(string e164, string text)
    {
        Last[e164] = text;
        log.LogInformation("Dev SMS to {Phone}: {Text}", e164, text);
        return Task.CompletedTask;
    }
}

/// <summary>Pretend Chapa: checkout is a local page; payouts and refunds always succeed.</summary>
public class DevEscrowProvider(IConfiguration config) : IEscrowProvider
{
    public ConcurrentDictionary<string, CollectionRequest> Collections { get; } = new();
    private readonly ConcurrentDictionary<string, bool> _paid = new();
    private readonly ConcurrentDictionary<string, bool> _transfers = new();

    public Task<CheckoutSession> StartCollectionAsync(CollectionRequest r)
    {
        Collections[r.TxRef] = r;
        var baseUrl = (config["Dev:PublicBaseUrl"] ?? "http://localhost:5219").TrimEnd('/');
        return Task.FromResult(new CheckoutSession($"{baseUrl}/dev/checkout/{Uri.EscapeDataString(r.TxRef)}", r.TxRef));
    }

    public bool MarkPaid(string txRef)
    {
        if (!Collections.ContainsKey(txRef)) return false;
        _paid[txRef] = true;
        return true;
    }

    public Task<CollectionStatus> VerifyCollectionAsync(string txRef) =>
        Task.FromResult(_paid.ContainsKey(txRef) && Collections.TryGetValue(txRef, out var c)
            ? new CollectionStatus(true, c.Amount, $"dev-{txRef}")
            : new CollectionStatus(false, 0m, null));

    public Task<TransferResult> PayOutAsync(PayoutRequest r)
    {
        _transfers[r.Reference] = true;
        return Task.FromResult(new TransferResult(true, $"dev-{r.Reference}", null));
    }

    public Task<PayoutCheck> VerifyPayoutAsync(string reference) =>
        Task.FromResult(_transfers.ContainsKey(reference) ? PayoutCheck.Succeeded : PayoutCheck.NotFound);

    public Task<RefundResult> RefundAsync(RefundRequest r) => Task.FromResult(new RefundResult(true, null));

    public bool VerifyWebhookSignature(string body, IHeaderDictionary headers) => false;
}

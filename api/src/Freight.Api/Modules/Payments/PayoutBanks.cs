namespace Freight.Api.Modules.Payments;

/// <summary>A bank carriers can be paid into. Codes are Chapa bank codes (GET https://api.chapa.co/v1/banks).</summary>
public record PayoutBank(string Code, string Name);

public static class PayoutBankEndpoints
{
    public static IEndpointRouteBuilder MapPayoutBanks(this IEndpointRouteBuilder app)
    {
        app.MapGet("/payout-banks", (IConfiguration config) =>
            Results.Ok(config.GetSection("Chapa:Banks").Get<List<PayoutBank>>() ?? []));
        return app;
    }

    /// <summary>Config gaps worth a warning at startup: without banks, carriers can't add a payout account.</summary>
    public static IEnumerable<string> StartupWarnings(IConfiguration config)
    {
        if ((config.GetSection("Chapa:Banks").Get<List<PayoutBank>>() ?? []).Count == 0)
            yield return "Chapa:Banks is empty: carriers cannot add a payout account until it lists the supported banks.";
    }
}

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
}

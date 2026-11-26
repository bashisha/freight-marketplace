using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Verification;

namespace Freight.Api.IntegrationTests.Bids;

public record BidTruck(string Type, decimal CapacityTonnes, string Plate);
public record BidDriver(Guid UserId, string? DisplayName, bool Verified, int CompletedLoads);
public record BidCarrier(Guid Id, string Name, int CompletedLoads);
public record BidView(Guid BidId, decimal Amount, string? Note, BidTruck Truck, BidDriver Driver, BidCarrier Carrier, DateTimeOffset CreatedAt, string Status);
public record Quote(decimal Bid, decimal Commission, decimal CollectionFee, decimal TransferFee, decimal Payout);

public static class BidSetup
{
    public static Task<HttpResponseMessage> PutBidAsync(VerifiedCarrier c, Guid loadId, decimal amount, string? note = null) =>
        c.Client.PutAsJsonAsync($"/loads/{loadId}/my-bid", new { amount, truckId = c.TruckId, driverUserId = c.UserId, note });

    public static async Task<Guid> PlaceAsync(VerifiedCarrier c, Guid loadId, decimal amount)
    {
        var res = await PutBidAsync(c, loadId, amount);
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<Carriers.IdResponse>())!.Id;
    }

    /// <summary>Signs the same phone in again, e.g. after a test moved the clock past the access token's lifetime.</summary>
    public static async Task<VerifiedCarrier> ReloginAsync(ApiFactory f, VerifiedCarrier c)
    {
        var (client, _) = await TestAuth.SignInAsync(f, c.Owner.Phone);
        return c with { Owner = c.Owner with { Client = client } };
    }
}

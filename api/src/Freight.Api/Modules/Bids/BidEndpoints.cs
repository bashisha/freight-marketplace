using Freight.Api.Shared;
using Freight.Api.Shared.Settings;

namespace Freight.Api.Modules.Bids;

public static class BidEndpoints
{
    public static IEndpointRouteBuilder MapBids(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/loads/{loadId:guid}").RequireAuthorization();

        g.MapGet("/bid-quote", async (Guid loadId, decimal amount, ISettingsService settings) =>
            Results.Ok(PayoutCalculator.Calculate(amount, FeeRates.From(await settings.GetAsync()))));

        g.MapPut("/my-bid", async (Guid loadId, PlaceBidRequest req, ICurrentUser me, IBidService bids) =>
        {
            var (id, created) = await bids.PlaceOrUpdateAsync(loadId, me.UserId, req);
            return created ? Results.Created($"/loads/{loadId}/my-bid", new { id }) : Results.Ok(new { id });
        });

        g.MapDelete("/my-bid", async (Guid loadId, ICurrentUser me, IBidService bids) =>
        {
            await bids.WithdrawAsync(loadId, me.UserId);
            return Results.NoContent();
        });

        g.MapGet("/my-bid", async (Guid loadId, ICurrentUser me, IBidQueries queries) =>
            await queries.MineAsync(loadId, me.UserId) is { } bid ? Results.Ok(bid) : throw new NotFoundException());

        g.MapGet("/bids", async (Guid loadId, string? sort, ICurrentUser me, IBidQueries queries) =>
            Results.Ok(await queries.ForShipperAsync(loadId, me.UserId, sort)));

        return app;
    }
}

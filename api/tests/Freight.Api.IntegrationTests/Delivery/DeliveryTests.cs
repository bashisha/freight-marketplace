using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Loads;
using Freight.Api.IntegrationTests.Payments;
using Freight.Api.Modules.Delivery;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Release;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.IntegrationTests.Delivery;

public static class DeliverySetup
{
    public static MultipartFormDataContent DeliveryForm(double lat, double lng, DateTimeOffset capturedAt, int photos = 1)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(lat.ToString(CultureInfo.InvariantCulture)), "lat" },
            { new StringContent(lng.ToString(CultureInfo.InvariantCulture)), "lng" },
            { new StringContent(capturedAt.ToString("O")), "capturedAt" },
        };
        for (var i = 0; i < photos; i++)
        {
            var file = new ByteArrayContent(new byte[1024]);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(file, "photos", $"pod{i}.jpg");
        }
        return form;
    }

    public static async Task PickUpAsync(BiddingScenario s) =>
        (await s.A.Client.PostAsJsonAsync($"/loads/{s.LoadId}/pickup", new { lat = Places.Mekelle.Lat, lng = Places.Mekelle.Lng })).EnsureSuccessStatusCode();

    public static async Task DeliverAsync(ApiFactory f, BiddingScenario s) =>
        (await s.A.Client.PostAsync($"/loads/{s.LoadId}/deliver",
            DeliveryForm(Places.Adigrat.Lat, Places.Adigrat.Lng, f.Clock.GetUtcNow()))).EnsureSuccessStatusCode();

    /// <summary>Paid, picked up and delivered: the load is waiting for the shipper's confirmation.</summary>
    public static async Task<BiddingScenario> DeliveredAsync(ApiFactory f)
    {
        var s = await AwardSetup.PaidAsync(f);
        await PickUpAsync(s);
        await DeliverAsync(f, s);
        return s;
    }
}

public class DeliveryTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private async Task<Load> LoadAsync(Guid id)
    {
        Load? load = null;
        await factory.WithDbAsync(async db => load = await db.Loads.AsNoTracking().SingleAsync(l => l.Id == id));
        return load!;
    }

    [Fact]
    public async Task Pickup_ByNamedDriver_InTransit()
    {
        var s = await AwardSetup.PaidAsync(factory);
        await DeliverySetup.PickUpAsync(s);
        var load = await LoadAsync(s.LoadId);
        Assert.Equal(LoadStatus.InTransit, load.Status);
        Assert.NotNull(load.PickedUpAt);
    }

    [Fact]
    public async Task Pickup_ByOtherCarrier_404_ByShipper_404()
    {
        var s = await AwardSetup.PaidAsync(factory);
        var body = new { lat = Places.Mekelle.Lat, lng = Places.Mekelle.Lng };
        Assert.Equal(HttpStatusCode.NotFound, (await s.B.Client.PostAsJsonAsync($"/loads/{s.LoadId}/pickup", body)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Shipper.PostAsJsonAsync($"/loads/{s.LoadId}/pickup", body)).StatusCode);
    }

    [Fact]
    public async Task Pickup_BeforePayment_Rejected()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        await AwardSetup.AwardAsync(s);
        var res = await s.A.Client.PostAsJsonAsync($"/loads/{s.LoadId}/pickup", new { lat = Places.Mekelle.Lat, lng = Places.Mekelle.Lng });
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
    }

    [Fact]
    public async Task Deliver_WithoutPhoto_Rejected()
    {
        var s = await AwardSetup.PaidAsync(factory);
        await DeliverySetup.PickUpAsync(s);
        var res = await s.A.Client.PostAsync($"/loads/{s.LoadId}/deliver",
            DeliverySetup.DeliveryForm(Places.Adigrat.Lat, Places.Adigrat.Lng, factory.Clock.GetUtcNow(), photos: 0));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Contains("photo_required", await res.Content.ReadAsStringAsync());
        Assert.Equal(LoadStatus.InTransit, (await LoadAsync(s.LoadId)).Status);
    }

    [Fact]
    public async Task Deliver_WithPhoto_DeliveredAndAutoReleaseScheduled48h()
    {
        var s = await AwardSetup.PaidAsync(factory);
        await DeliverySetup.PickUpAsync(s);
        var res = await s.A.Client.PostAsync($"/loads/{s.LoadId}/deliver",
            DeliverySetup.DeliveryForm(Places.Adigrat.Lat, Places.Adigrat.Lng, factory.Clock.GetUtcNow(), photos: 2));
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);

        var load = await LoadAsync(s.LoadId);
        Assert.Equal(LoadStatus.Delivered, load.Status);
        Assert.NotNull(load.DeliveredAt);
        var job = Assert.Single(factory.Jobs.For(nameof(ReleaseJobs.AutoReleaseAsync), s.LoadId));
        Assert.Equal(TimeSpan.FromHours(48), job.Delay);
        await factory.WithDbAsync(async db =>
        {
            var proof = await db.DeliveryCheckpoints.SingleAsync(c => c.LoadId == s.LoadId && c.Kind == CheckpointKind.Delivery);
            Assert.Equal(2, proof.PhotoKeys.Count);
            Assert.Equal(Places.Adigrat.Lat, proof.Location.Y, 4);
        });
    }

    [Fact]
    public async Task Deliver_CapturedOfflineEarlier_Accepted()
    {
        var s = await AwardSetup.PaidAsync(factory);
        await DeliverySetup.PickUpAsync(s);
        factory.Clock.Advance(TimeSpan.FromMinutes(10));
        var capturedOffline = factory.Clock.GetUtcNow().AddMinutes(-5);
        var res = await s.A.Client.PostAsync($"/loads/{s.LoadId}/deliver",
            DeliverySetup.DeliveryForm(Places.Adigrat.Lat, Places.Adigrat.Lng, capturedOffline));
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        await factory.WithDbAsync(async db =>
            Assert.Equal(capturedOffline, (await db.DeliveryCheckpoints.SingleAsync(c => c.LoadId == s.LoadId && c.Kind == CheckpointKind.Delivery)).CapturedAt));
    }

    [Fact]
    public async Task Deliver_CapturedBeforePickupOrInFuture_Rejected()
    {
        var s = await AwardSetup.PaidAsync(factory);
        await DeliverySetup.PickUpAsync(s);
        var before = await s.A.Client.PostAsync($"/loads/{s.LoadId}/deliver",
            DeliverySetup.DeliveryForm(Places.Adigrat.Lat, Places.Adigrat.Lng, factory.Clock.GetUtcNow().AddHours(-1)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, before.StatusCode);
        var future = await s.A.Client.PostAsync($"/loads/{s.LoadId}/deliver",
            DeliverySetup.DeliveryForm(Places.Adigrat.Lat, Places.Adigrat.Lng, factory.Clock.GetUtcNow().AddMinutes(10)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, future.StatusCode);
    }

    [Fact]
    public async Task Deliver_BeforePickup_Rejected()
    {
        var s = await AwardSetup.PaidAsync(factory);
        var res = await s.A.Client.PostAsync($"/loads/{s.LoadId}/deliver",
            DeliverySetup.DeliveryForm(Places.Adigrat.Lat, Places.Adigrat.Lng, factory.Clock.GetUtcNow()));
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
    }

    [Fact]
    public async Task ShipperCanViewProof()
    {
        var s = await DeliverySetup.DeliveredAsync(factory);
        var proof = await s.Shipper.GetStringAsync($"/loads/{s.LoadId}/delivery");
        Assert.Contains("photoUrls", proof);
        Assert.Contains("https://files.test/", proof);
        Assert.Equal(HttpStatusCode.NotFound, (await s.B.Client.GetAsync($"/loads/{s.LoadId}/delivery")).StatusCode);
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Carriers;

namespace Freight.Api.IntegrationTests.Loads;

public class PostLoadTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private async Task<HttpResponseMessage> PostRawAsync(HttpClient client, Action<Dictionary<string, object?>> change) =>
        await client.PostAsJsonAsync("/loads", LoadSetup.Request(factory, change));

    private static async Task AssertProblem(HttpResponseMessage res, HttpStatusCode status, string code)
    {
        Assert.Equal(status, res.StatusCode);
        Assert.Contains(code, await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PostLoad_ComputesDistanceKm()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var id = await LoadSetup.PostAsync(factory, shipper);
        var load = await shipper.GetFromJsonAsync<LoadView>($"/loads/{id}");
        Assert.Equal("Open", load!.Status);
        Assert.InRange(load.DistanceKm, 86, 88);
        Assert.Equal("grain", load.CargoTypeCode);
        Assert.Equal("flatbed", load.RequiredTruckTypeCode);
    }

    [Fact]
    public async Task PostLoad_Unpublished_IsDraft_ThenPublish()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var id = await LoadSetup.PostAsync(factory, shipper, r => r["publish"] = false);
        Assert.Equal("Draft", (await shipper.GetFromJsonAsync<LoadView>($"/loads/{id}"))!.Status);
        Assert.Equal(HttpStatusCode.NoContent, (await shipper.PatchAsJsonAsync($"/loads/{id}", new { publish = true })).StatusCode);
        Assert.Equal("Open", (await shipper.GetFromJsonAsync<LoadView>($"/loads/{id}"))!.Status);
    }

    [Fact]
    public async Task PostLoad_DeadlineAfterPickup_Rejected()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var res = await PostRawAsync(shipper, r => r["bidDeadline"] = factory.Clock.GetUtcNow().AddDays(3));
        await AssertProblem(res, HttpStatusCode.UnprocessableEntity, "deadline_invalid");
    }

    [Fact]
    public async Task PostLoad_DeadlineInPast_Rejected()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var res = await PostRawAsync(shipper, r => r["bidDeadline"] = factory.Clock.GetUtcNow().AddMinutes(-1));
        await AssertProblem(res, HttpStatusCode.UnprocessableEntity, "deadline_invalid");
    }

    [Fact]
    public async Task PostLoad_WindowEndBeforeStart_Rejected()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var res = await PostRawAsync(shipper, r => r["pickupWindowEnd"] = factory.Clock.GetUtcNow().AddDays(1).AddHours(1));
        await AssertProblem(res, HttpStatusCode.UnprocessableEntity, "pickup_window_invalid");
    }

    [Fact]
    public async Task PostLoad_OutsideEthiopia_Rejected()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var res = await PostRawAsync(shipper, LoadSetup.PickupAt(Places.Nairobi));
        await AssertProblem(res, HttpStatusCode.UnprocessableEntity, "location_outside_ethiopia");
    }

    [Theory]
    [InlineData("weightTonnes", 0)]
    [InlineData("targetPrice", -5)]
    [InlineData("pickupLandmark", "  ")]
    [InlineData("cargoTypeCode", "unicorns")]
    [InlineData("requiredTruckTypeCode", "spaceship")]
    public async Task PostLoad_InvalidField_422(string field, object value)
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var res = await PostRawAsync(shipper, r => r[field] = value);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
    }

    [Fact]
    public async Task OtherCargo_RequiresDescription()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        await AssertProblem(await PostRawAsync(shipper, r => r["cargoTypeCode"] = "other"), HttpStatusCode.UnprocessableEntity, "cargo_other_required");
        var ok = await PostRawAsync(shipper, r => { r["cargoTypeCode"] = "other"; r["cargoOther"] = "Solar panels"; });
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
    }

    [Fact]
    public async Task CancelOpenLoad_Cancelled()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var id = await LoadSetup.PostAsync(factory, shipper);
        Assert.Equal(HttpStatusCode.NoContent, (await shipper.PostAsync($"/loads/{id}/cancel", null)).StatusCode);
        Assert.Equal("Cancelled", (await shipper.GetFromJsonAsync<LoadView>($"/loads/{id}"))!.Status);
        // Can't cancel twice
        Assert.Equal(HttpStatusCode.Conflict, (await shipper.PostAsync($"/loads/{id}/cancel", null)).StatusCode);
    }

    [Fact]
    public async Task OtherUser_CannotSeeDraftOrCancelOrEdit()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var id = await LoadSetup.PostAsync(factory, shipper, r => r["publish"] = false);
        var (other, _) = await TestAuth.SignInAsync(factory);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/loads/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/loads/{id}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PatchAsJsonAsync($"/loads/{id}", new { notes = "x" })).StatusCode);
    }

    [Fact]
    public async Task CarrierMember_CanSeeOpenLoad()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var id = await LoadSetup.PostAsync(factory, shipper);
        var carrier = await CarrierSetup.CreateCarrierAsync(factory);
        Assert.Equal(HttpStatusCode.OK, (await carrier.Client.GetAsync($"/loads/{id}")).StatusCode);
    }

    [Fact]
    public async Task ExtendDeadline_Allowed_ShortenIntoPast_Rejected()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var id = await LoadSetup.PostAsync(factory, shipper);
        var later = factory.Clock.GetUtcNow().AddDays(1).AddHours(12);
        Assert.Equal(HttpStatusCode.NoContent, (await shipper.PatchAsJsonAsync($"/loads/{id}", new { bidDeadline = later })).StatusCode);
        Assert.Equal(later, (await shipper.GetFromJsonAsync<LoadView>($"/loads/{id}"))!.BidDeadline);
        var past = await shipper.PatchAsJsonAsync($"/loads/{id}", new { bidDeadline = factory.Clock.GetUtcNow().AddMinutes(-5) });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, past.StatusCode);
    }

    [Fact]
    public async Task MyLoads_ListsOnlyMine()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var id = await LoadSetup.PostAsync(factory, shipper);
        var (other, _) = await TestAuth.SignInAsync(factory);
        await LoadSetup.PostAsync(factory, other);
        var mine = await shipper.GetFromJsonAsync<List<LoadView>>("/loads/mine");
        Assert.Equal(id, Assert.Single(mine!).Id);
    }

    [Fact]
    public async Task AddPhoto_StoredForLoad()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var id = await LoadSetup.PostAsync(factory, shipper);
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(new byte[512]);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "file", "cargo.jpg");
        Assert.Equal(HttpStatusCode.Created, (await shipper.PostAsync($"/loads/{id}/photos", form)).StatusCode);
        Assert.Contains(factory.Files.Files.Keys, k => k.StartsWith($"loads/{id:N}/"));
    }
}

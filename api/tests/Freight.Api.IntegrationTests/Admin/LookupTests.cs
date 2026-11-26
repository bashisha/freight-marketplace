using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Freight.Api.IntegrationTests.Delivery;
using Freight.Api.IntegrationTests.Loads;
using Freight.Api.IntegrationTests.Payments;
using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.IntegrationTests.Admin;

/// <summary>What staff need to decide a dispute and find people, carriers, trucks and loads.</summary>
public class LookupTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private record IdResponse(Guid Id);
    private record Link(string Url);

    private Task<HttpClient> Support() => StaffUsers.SignInAsync(factory, Roles.Support);
    private Task<HttpClient> Admin() => StaffUsers.SignInAsync(factory, Roles.Admin);

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage res)
    {
        res.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private async Task<(BiddingScenario S, Guid DisputeId)> DisputedAfterDeliveryAsync()
    {
        var s = await DeliverySetup.DeliveredAsync(factory);
        var photo = new ByteArrayContent(new byte[512]);
        photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        var form = new MultipartFormDataContent
        {
            { new StringContent("damaged"), "reason" }, { new StringContent("Two sacks torn") , "description" }, { photo, "photos", "torn.jpg" },
        };
        var res = await s.Shipper.PostAsync($"/loads/{s.LoadId}/disputes", form);
        res.EnsureSuccessStatusCode();
        return (s, (await res.Content.ReadFromJsonAsync<IdResponse>())!.Id);
    }

    [Fact]
    public async Task DisputeDetail_IncludesEvidenceAndAmounts()
    {
        var support = await Support();
        var (s, id) = await DisputedAfterDeliveryAsync();
        var d = await JsonAsync(await support.GetAsync($"/admin/disputes/{id}"));

        Assert.Equal("damaged", d.GetProperty("dispute").GetProperty("reason").GetString());
        Assert.Equal(1, d.GetProperty("dispute").GetProperty("photoCount").GetInt32());
        Assert.Equal(s.LoadId, d.GetProperty("load").GetProperty("id").GetGuid());
        var amounts = d.GetProperty("amounts");
        Assert.Equal(20000m, amounts.GetProperty("held").GetDecimal());
        Assert.Equal(20000m, amounts.GetProperty("refundToShipper").GetDecimal());
        Assert.InRange(amounts.GetProperty("releaseToCarrier").GetDecimal(), 1m, 19999m);
        var kinds = d.GetProperty("checkpoints").EnumerateArray().Select(c => c.GetProperty("kind").GetString()).ToList();
        Assert.Equal(["Pickup", "Delivery"], kinds);
        Assert.Contains(d.GetProperty("timeline").EnumerateArray(), t => t.GetProperty("event").GetString() == "Delivered");
        Assert.False(string.IsNullOrEmpty(d.GetProperty("shipper").GetProperty("phone").GetString()));
        Assert.Equal(s.A.Owner.Phone, d.GetProperty("carrier").GetProperty("driverPhone").GetString());
        Assert.InRange(d.GetProperty("dropoffDistanceKm").GetDouble(), 0, 1); // delivered at the drop-off point
    }

    [Fact]
    public async Task EvidencePhoto_ShortLivedLink_NoStore_AndAudited()
    {
        var support = await Support();
        var (s, id) = await DisputedAfterDeliveryAsync();

        var res = await support.GetAsync($"/admin/disputes/{id}/photos/0");
        Assert.StartsWith("https://files.test/", (await res.Content.ReadFromJsonAsync<Link>())!.Url);
        Assert.True(res.Headers.CacheControl?.NoStore);
        Assert.Equal(HttpStatusCode.NotFound, (await support.GetAsync($"/admin/disputes/{id}/photos/5")).StatusCode);

        var pod = await support.GetAsync($"/admin/loads/{s.LoadId}/checkpoints/Delivery/photos/0");
        Assert.StartsWith("https://files.test/", (await pod.Content.ReadFromJsonAsync<Link>())!.Url);
        Assert.True(pod.Headers.CacheControl?.NoStore);

        await factory.WithDbAsync(async db =>
            Assert.Equal(2, await db.AuditEntries.CountAsync(a => a.Action == "evidence.read" && (a.EntityId == id || a.EntityId == s.LoadId))));
    }

    [Fact]
    public async Task CarrierSearch_ByPlate_DetailHasTrucksMembersAndBids()
    {
        var support = await Support();
        var s = await AwardSetup.BiddingAsync(factory);
        string plate = "";
        await factory.WithDbAsync(async db => plate = await db.Trucks.Where(t => t.Id == s.A.TruckId).Select(t => t.PlateNumber).SingleAsync());

        var found = await JsonAsync(await support.GetAsync($"/admin/carriers?query={Uri.EscapeDataString(plate)}"));
        Assert.Contains(found.EnumerateArray(), c => c.GetProperty("id").GetGuid() == s.A.Owner.CarrierId);
        var byPhone = await JsonAsync(await support.GetAsync($"/admin/carriers?query={Uri.EscapeDataString(s.A.Owner.Phone)}"));
        Assert.Contains(byPhone.EnumerateArray(), c => c.GetProperty("id").GetGuid() == s.A.Owner.CarrierId);

        var detail = await JsonAsync(await support.GetAsync($"/admin/carriers/{s.A.Owner.CarrierId}"));
        Assert.False(detail.GetProperty("isSuspended").GetBoolean());
        Assert.Contains(detail.GetProperty("trucks").EnumerateArray(), t => t.GetProperty("plateNumber").GetString() == plate);
        Assert.Contains(detail.GetProperty("members").EnumerateArray(), m => m.GetProperty("userId").GetGuid() == s.A.UserId);
        Assert.Contains(detail.GetProperty("recentBids").EnumerateArray(), b => b.GetProperty("id").GetGuid() == s.BidA);

        var user = await JsonAsync(await support.GetAsync($"/admin/users/{s.A.UserId}"));
        Assert.Equal(s.A.Owner.Phone, user.GetProperty("phone").GetString());
        Assert.Equal(s.A.Owner.CarrierId, user.GetProperty("carrierId").GetGuid());
    }

    [Fact]
    public async Task LoadSearch_ByLoadBidOrPaymentReference()
    {
        var support = await Support();
        var s = await AwardSetup.BiddingAsync(factory);
        var award = await AwardSetup.AwardAsync(s);
        foreach (var q in new[] { s.LoadId.ToString(), s.BidA.ToString(), award.TxRef })
        {
            var rows = await JsonAsync(await support.GetAsync($"/admin/loads?query={Uri.EscapeDataString(q)}"));
            Assert.Equal(s.LoadId, Assert.Single(rows.EnumerateArray()).GetProperty("id").GetGuid());
        }
    }

    [Fact]
    public async Task Paging_SetsTotalCount()
    {
        var support = await Support();
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        for (var i = 0; i < 3; i++) await LoadSetup.PostAsync(factory, shipper);

        var res = await support.GetAsync("/admin/loads?page=1&pageSize=2");
        var total = int.Parse(res.Headers.GetValues("X-Total-Count").Single());
        Assert.True(total >= 3);
        Assert.Equal(2, (await JsonAsync(res)).GetArrayLength());
        var page2 = await support.GetAsync($"/admin/loads?page=2&pageSize={total - 1}");
        Assert.Equal(1, (await JsonAsync(page2)).GetArrayLength());
        foreach (var path in new[] { "/admin/users", "/admin/carriers", "/admin/disputes", "/admin/payouts", "/admin/refunds" })
            Assert.True((await support.GetAsync($"{path}?page=1&pageSize=1")).Headers.Contains("X-Total-Count"), path);
        var queue = await JsonAsync(await support.GetAsync("/admin/verification/queue"));
        Assert.True(queue.TryGetProperty("documentsTotal", out _));
        Assert.True(queue.TryGetProperty("payoutAccountsTotal", out _));
    }

    [Fact]
    public async Task RetiredType_HiddenFromNewLoadsAndPickers_StillListedForStaff()
    {
        var admin = await Admin();
        var code = $"tmp_{Guid.NewGuid():N}"[..20];
        var created = await JsonAsync(await admin.PostAsJsonAsync("/admin/truck-types", new { code, name = "Temporary" }));
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PatchAsJsonAsync($"/admin/truck-types/{id}", new { name = "Old flatbed", isRetired = true })).StatusCode);

        Assert.DoesNotContain(await factory.CreateClient().GetStringAsync("/truck-types"), code);
        var staffList = await JsonAsync(await admin.GetAsync("/admin/truck-types"));
        var row = Assert.Single(staffList.EnumerateArray(), t => t.GetProperty("code").GetString() == code);
        Assert.True(row.GetProperty("isRetired").GetBoolean());
        Assert.Equal("Old flatbed", row.GetProperty("name").GetString());

        var (shipper, _) = await TestAuth.SignInAsync(factory);
        var post = await shipper.PostAsJsonAsync("/loads", LoadSetup.Request(factory, r => r["requiredTruckTypeCode"] = code));
        Assert.False(post.IsSuccessStatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PatchAsJsonAsync($"/admin/truck-types/{id}", new { isRetired = false })).StatusCode);
        Assert.Contains(code, await factory.CreateClient().GetStringAsync("/truck-types"));
        var cargo = await JsonAsync(await admin.GetAsync("/admin/cargo-types"));
        Assert.True(cargo.GetArrayLength() > 0);
    }
}

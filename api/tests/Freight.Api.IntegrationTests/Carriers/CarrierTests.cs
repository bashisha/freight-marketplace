using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.IntegrationTests.Carriers;

public class CarrierTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task CreateCarrier_MakesCallerOwner()
    {
        var (client, userId) = await TestAuth.SignInAsync(factory);
        var res = await client.PostAsJsonAsync("/carriers", new { name = "Haile Transport", isCompany = false, ownerAlsoDrives = false });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var me = await client.GetFromJsonAsync<CarrierView>("/carriers/me");
        var member = Assert.Single(me!.Members);
        Assert.Equal(userId, member.UserId);
        Assert.True(member.IsOwner);
        Assert.False(member.IsDriver);
    }

    [Fact]
    public async Task OwnerAlsoDrives_SetsIsDriver()
    {
        var (client, _) = await TestAuth.SignInAsync(factory);
        await client.PostAsJsonAsync("/carriers", new { name = "Solo", ownerAlsoDrives = true });
        var me = await client.GetFromJsonAsync<CarrierView>("/carriers/me");
        Assert.True(me!.Members.Single().IsDriver);
    }

    [Fact]
    public async Task InviteDriver_AcceptByInvitedPhoneOnly()
    {
        var owner = await CarrierSetup.CreateCarrierAsync(factory);
        var driverPhone = TestAuth.NewPhone();
        var inv = await owner.Client.PostAsJsonAsync("/carriers/me/invitations", new { phone = driverPhone, canBid = true });
        Assert.Equal(HttpStatusCode.Created, inv.StatusCode);
        var invitationId = (await inv.Content.ReadFromJsonAsync<IdResponse>())!.Id;

        var (stranger, _) = await TestAuth.SignInAsync(factory);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync($"/invitations/{invitationId}/accept", null)).StatusCode);

        var (driver, driverId) = await TestAuth.SignInAsync(factory, driverPhone);
        Assert.Contains((await driver.GetFromJsonAsync<List<InvitationView>>("/invitations/mine"))!, i => i.Id == invitationId);
        Assert.Equal(HttpStatusCode.NoContent, (await driver.PostAsync($"/invitations/{invitationId}/accept", null)).StatusCode);
        var me = await owner.Client.GetFromJsonAsync<CarrierView>("/carriers/me");
        var member = me!.Members.Single(m => m.UserId == driverId);
        Assert.True(member.IsDriver);
        Assert.True(member.CanBid);
        Assert.False(member.IsOwner);
    }

    [Fact]
    public async Task UserInAnotherCarrier_CannotAccept()
    {
        var ownerA = await CarrierSetup.CreateCarrierAsync(factory);
        var ownerB = await CarrierSetup.CreateCarrierAsync(factory);
        var res = await ownerA.Client.PostAsJsonAsync("/carriers/me/invitations", new { phone = ownerB.Phone, canBid = false });
        var id = (await res.Content.ReadFromJsonAsync<IdResponse>())!.Id;
        var accept = await ownerB.Client.PostAsync($"/invitations/{id}/accept", null);
        Assert.Equal(HttpStatusCode.Conflict, accept.StatusCode);
        Assert.Contains("already_member", await accept.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task NonOwner_CannotAddTruckOrChangeCanBid()
    {
        var owner = await CarrierSetup.CreateCarrierAsync(factory);
        var (driver, driverId) = await CarrierSetup.AddDriverAsync(factory, owner, canBid: true);
        var truck = await driver.PostAsJsonAsync("/carriers/me/trucks", new { plateNumber = "3-12345", truckTypeCode = "flatbed", capacityTonnes = 8 });
        Assert.Equal(HttpStatusCode.Forbidden, truck.StatusCode);
        var patch = await driver.PatchAsJsonAsync($"/carriers/me/members/{driverId}", new { canBid = false });
        Assert.Equal(HttpStatusCode.Forbidden, patch.StatusCode);
        var ownerPatch = await owner.Client.PatchAsJsonAsync($"/carriers/me/members/{driverId}", new { canBid = false });
        Assert.Equal(HttpStatusCode.NoContent, ownerPatch.StatusCode);
    }

    [Fact]
    public async Task DuplicatePlate_Rejected()
    {
        var a = await CarrierSetup.CreateCarrierAsync(factory);
        var b = await CarrierSetup.CreateCarrierAsync(factory);
        var plate = $"3-{Random.Shared.Next(10000, 99999)}";
        Assert.Equal(HttpStatusCode.Created, (await a.Client.PostAsJsonAsync("/carriers/me/trucks", new { plateNumber = plate, truckTypeCode = "flatbed", capacityTonnes = 8 })).StatusCode);
        var dup = await b.Client.PostAsJsonAsync("/carriers/me/trucks", new { plateNumber = " " + plate.ToLowerInvariant() + " ", truckTypeCode = "box", capacityTonnes = 5 });
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        Assert.Contains("plate_taken", await dup.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task OwnerCannotBeRemoved()
    {
        var owner = await CarrierSetup.CreateCarrierAsync(factory);
        var res = await owner.Client.DeleteAsync($"/carriers/me/members/{owner.UserId}");
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
    }

    [Fact]
    public async Task PostLocation_UpdatesTruck_LonLatOrder()
    {
        var owner = await CarrierSetup.CreateCarrierAsync(factory, ownerAlsoDrives: true);
        var truckId = await CarrierSetup.AddTruckAsync(owner);
        var res = await owner.Client.PostAsJsonAsync("/me/location", new { lat = 13.4967, lng = 39.4753, truckId });
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        await factory.WithDbAsync(async db =>
        {
            var truck = await db.Trucks.SingleAsync(t => t.Id == truckId);
            Assert.Equal(39.4753, truck.LastKnownLocation!.X, 4);
            Assert.Equal(13.4967, truck.LastKnownLocation!.Y, 4);
            Assert.Equal(4326, truck.LastKnownLocation.SRID);
        });
    }

    [Fact]
    public async Task PostLocation_OtherCarriersTruck_404()
    {
        var a = await CarrierSetup.CreateCarrierAsync(factory);
        var b = await CarrierSetup.CreateCarrierAsync(factory);
        var truckId = await CarrierSetup.AddTruckAsync(a);
        var res = await b.Client.PostAsJsonAsync("/me/location", new { lat = 13.5, lng = 39.5, truckId });
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task TruckTypes_Seeded()
    {
        var types = await factory.CreateClient().GetFromJsonAsync<List<TruckTypeView>>("/truck-types");
        Assert.Equal(new[] { "box", "flatbed", "livestock", "refrigerated", "tanker", "tipper" }, types!.Select(t => t.Code).Order());
    }
}

public class ShipperTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task GetOrCreate_IndividualOrgOfOne_Idempotent()
    {
        var (_, userId) = await TestAuth.SignInAsync(factory);
        using var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(factory.Services);
        var svc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<Freight.Api.Modules.Shippers.IShipperService>(scope.ServiceProvider);
        var first = await svc.GetOrCreateForUserAsync(userId);
        var second = await svc.GetOrCreateForUserAsync(userId);
        Assert.Equal(first, second);
        Assert.True(await svc.IsMemberAsync(first, userId));
        Assert.False(await svc.IsMemberAsync(first, Guid.NewGuid()));
    }
}

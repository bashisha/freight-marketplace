using System.Net.Http.Json;

namespace Freight.Api.IntegrationTests.Carriers;

public record IdResponse(Guid Id);
public record MemberView(Guid UserId, string? Phone, string? DisplayName, bool IsOwner, bool IsDriver, bool CanBid);
public record TruckView(Guid Id, string PlateNumber, string TruckTypeCode, decimal CapacityTonnes);
public record CarrierView(Guid Id, string Name, bool IsCompany, List<MemberView> Members, List<TruckView> Trucks);
public record InvitationView(Guid Id, string CarrierName, bool CanBid);
public record TruckTypeView(Guid Id, string Code, string Name);

public record CarrierOwner(HttpClient Client, Guid UserId, string Phone, Guid CarrierId);

/// <summary>Builds carriers through the public API, the way the mobile app would.</summary>
public static class CarrierSetup
{
    public static async Task<CarrierOwner> CreateCarrierAsync(ApiFactory f, bool ownerAlsoDrives = false, bool isCompany = false)
    {
        var phone = TestAuth.NewPhone();
        var (client, userId) = await TestAuth.SignInAsync(f, phone);
        var res = await client.PostAsJsonAsync("/carriers", new { name = $"Carrier {phone[^4..]}", isCompany, ownerAlsoDrives });
        res.EnsureSuccessStatusCode();
        var id = (await res.Content.ReadFromJsonAsync<IdResponse>())!.Id;
        return new CarrierOwner(client, userId, phone, id);
    }

    public static async Task<(HttpClient Client, Guid UserId)> AddDriverAsync(ApiFactory f, CarrierOwner owner, bool canBid)
    {
        var phone = TestAuth.NewPhone();
        var inv = await owner.Client.PostAsJsonAsync("/carriers/me/invitations", new { phone, canBid });
        inv.EnsureSuccessStatusCode();
        var id = (await inv.Content.ReadFromJsonAsync<IdResponse>())!.Id;
        var (client, userId) = await TestAuth.SignInAsync(f, phone);
        (await client.PostAsync($"/invitations/{id}/accept", null)).EnsureSuccessStatusCode();
        return (client, userId);
    }

    public static async Task<Guid> AddTruckAsync(CarrierOwner owner, string truckTypeCode = "flatbed", decimal capacityTonnes = 8)
    {
        var res = await owner.Client.PostAsJsonAsync("/carriers/me/trucks",
            new { plateNumber = $"3-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}", truckTypeCode, capacityTonnes });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<IdResponse>())!.Id;
    }
}

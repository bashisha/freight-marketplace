using System.Net.Http.Headers;
using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Carriers;
using Freight.Api.Modules.Verification;
using Microsoft.Extensions.DependencyInjection;

namespace Freight.Api.IntegrationTests.Verification;

public record VerifiedCarrier(CarrierOwner Owner, Guid TruckId)
{
    public HttpClient Client => Owner.Client;
    public Guid UserId => Owner.UserId;
}

public static class VerificationSetup
{
    public static MultipartFormDataContent DocumentForm(DocumentType type, DateOnly? expiresOn = null, Guid? truckId = null,
        string contentType = "image/jpeg", int size = 2048)
    {
        var form = new MultipartFormDataContent { { new StringContent(type.ToString()), "type" } };
        if (expiresOn is { } e) form.Add(new StringContent(e.ToString("yyyy-MM-dd")), "expiresOn");
        if (truckId is { } t) form.Add(new StringContent(t.ToString()), "truckId");
        var file = new ByteArrayContent(new byte[size]);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", "doc.jpg");
        return form;
    }

    public static async Task<Guid> UploadAsync(HttpClient client, DocumentType type, DateOnly? expiresOn = null, Guid? truckId = null)
    {
        var res = await client.PostAsync("/documents", DocumentForm(type, expiresOn, truckId));
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<IdResponse>())!.Id;
    }

    public static async Task ApproveAsync(ApiFactory f, Guid documentId)
    {
        using var scope = f.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IVerificationService>().ReviewDocumentAsync(documentId, true, null, Guid.NewGuid());
    }

    /// <summary>Uploads and approves a driver's ID and licence.</summary>
    public static async Task VerifyDriverAsync(ApiFactory f, HttpClient driver)
    {
        var expiry = DateOnly.FromDateTime(f.Clock.GetUtcNow().UtcDateTime).AddYears(2);
        await ApproveAsync(f, await UploadAsync(driver, DocumentType.NationalId));
        await ApproveAsync(f, await UploadAsync(driver, DocumentType.DriverLicense, expiry));
    }

    public static async Task VerifyTruckAsync(ApiFactory f, HttpClient owner, Guid truckId)
    {
        var expiry = DateOnly.FromDateTime(f.Clock.GetUtcNow().UtcDateTime).AddYears(1);
        await ApproveAsync(f, await UploadAsync(owner, DocumentType.TruckRegistration, truckId: truckId));
        await ApproveAsync(f, await UploadAsync(owner, DocumentType.TruckInsurance, expiry, truckId));
    }

    /// <summary>An owner-driver with one verified truck: everything needed to bid.</summary>
    public static async Task<VerifiedCarrier> CreateVerifiedCarrierAsync(ApiFactory f, string truckTypeCode = "flatbed", decimal capacityTonnes = 8)
    {
        var owner = await CarrierSetup.CreateCarrierAsync(f, ownerAlsoDrives: true);
        var truckId = await CarrierSetup.AddTruckAsync(owner, truckTypeCode, capacityTonnes);
        await VerifyDriverAsync(f, owner.Client);
        await VerifyTruckAsync(f, owner.Client, truckId);
        return new VerifiedCarrier(owner, truckId);
    }

    /// <summary>Requests the payout-change OTP, submits a telebirr account and approves it.</summary>
    public static async Task<Guid> AddApprovedPayoutAccountAsync(ApiFactory f, CarrierOwner owner, string? telebirr = null)
    {
        var id = await SubmitPayoutAccountAsync(f, owner, telebirr ?? owner.Phone);
        using var scope = f.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IVerificationService>().ReviewPayoutAccountAsync(id, true, null, Guid.NewGuid());
        return id;
    }

    public static async Task<Guid> SubmitPayoutAccountAsync(ApiFactory f, CarrierOwner owner, string telebirr)
    {
        (await owner.Client.PostAsync("/carriers/me/payout-account/otp", null)).EnsureSuccessStatusCode();
        var res = await owner.Client.PostAsJsonAsync("/carriers/me/payout-account", new
        {
            kind = "Telebirr", accountNumber = telebirr, accountName = "Owner Name", otpCode = f.Sms.LastCodeFor(owner.Phone),
        });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<IdResponse>())!.Id;
    }
}

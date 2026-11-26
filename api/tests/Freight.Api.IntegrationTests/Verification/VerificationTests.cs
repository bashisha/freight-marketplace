using System.Net;
using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Carriers;
using Freight.Api.Modules.Verification;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.IntegrationTests.Verification;

public class VerificationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private record EligibilityView(bool Ok, List<string> Reasons);

    [Fact]
    public async Task Upload_InvalidType_Rejected()
    {
        var (client, _) = await TestAuth.SignInAsync(factory);
        var res = await client.PostAsync("/documents", VerificationSetup.DocumentForm(DocumentType.NationalId, contentType: "application/zip"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Contains("file_invalid", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Upload_TooLarge_Rejected()
    {
        var (client, _) = await TestAuth.SignInAsync(factory);
        var res = await client.PostAsync("/documents", VerificationSetup.DocumentForm(DocumentType.NationalId, size: 10 * 1024 * 1024 + 1));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
    }

    [Fact]
    public async Task DriverLicenseWithoutExpiry_Rejected()
    {
        var (client, _) = await TestAuth.SignInAsync(factory);
        var res = await client.PostAsync("/documents", VerificationSetup.DocumentForm(DocumentType.DriverLicense));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Contains("expiry_required", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TruckDocument_ForOtherCarriersTruck_404()
    {
        var a = await CarrierSetup.CreateCarrierAsync(factory);
        var b = await CarrierSetup.CreateCarrierAsync(factory);
        var truckId = await CarrierSetup.AddTruckAsync(a);
        var res = await b.Client.PostAsync("/documents", VerificationSetup.DocumentForm(DocumentType.TruckRegistration, truckId: truckId));
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task UploadedDocument_ListedAsPending()
    {
        var (client, _) = await TestAuth.SignInAsync(factory);
        var id = await VerificationSetup.UploadAsync(client, DocumentType.NationalId);
        var docs = await client.GetFromJsonAsync<List<DocumentListItem>>("/documents/me");
        Assert.Equal("Pending", docs!.Single(d => d.Id == id).Status);
    }

    [Fact]
    public async Task Eligibility_AllDocsApproved_Ok_ThenUnverifiedDriverListsReasons()
    {
        var carrier = await VerificationSetup.CreateVerifiedCarrierAsync(factory);
        var ok = await carrier.Client.GetFromJsonAsync<EligibilityView>($"/me/eligibility?truckId={carrier.TruckId}&driverUserId={carrier.UserId}");
        Assert.True(ok!.Ok);

        var (_, driverId) = await CarrierSetup.AddDriverAsync(factory, carrier.Owner, canBid: false);
        var notOk = await carrier.Client.GetFromJsonAsync<EligibilityView>($"/me/eligibility?truckId={carrier.TruckId}&driverUserId={driverId}");
        Assert.False(notOk!.Ok);
        Assert.Contains("driver_license_missing_or_expired", notOk.Reasons);
        Assert.Contains("driver_id_missing", notOk.Reasons);
    }

    [Fact]
    public async Task RejectedDocument_KeepsReason()
    {
        var (client, _) = await TestAuth.SignInAsync(factory);
        var id = await VerificationSetup.UploadAsync(client, DocumentType.NationalId);
        using (var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(factory.Services))
        {
            var svc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<IVerificationService>(scope.ServiceProvider);
            await Assert.ThrowsAsync<Freight.Api.Shared.DomainException>(() => svc.ReviewDocumentAsync(id, false, " ", Guid.NewGuid()));
            await svc.ReviewDocumentAsync(id, false, "Photo is blurry", Guid.NewGuid());
        }
        var docs = await client.GetFromJsonAsync<List<DocumentListItem>>("/documents/me");
        var doc = docs!.Single(d => d.Id == id);
        Assert.Equal("Rejected", doc.Status);
        Assert.Equal("Photo is blurry", doc.RejectReason);
    }

    [Fact]
    public async Task DocumentRead_IsAudited()
    {
        var (client, userId) = await TestAuth.SignInAsync(factory);
        var id = await VerificationSetup.UploadAsync(client, DocumentType.NationalId);
        var res = await client.GetAsync($"/documents/{id}/file");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        await factory.WithDbAsync(async db =>
            Assert.True(await db.AuditEntries.AnyAsync(a => a.EntityId == id && a.Action == "document.read" && a.ActorUserId == userId)));
    }

    [Fact]
    public async Task DocumentRead_ByStranger_404()
    {
        var (owner, _) = await TestAuth.SignInAsync(factory);
        var id = await VerificationSetup.UploadAsync(owner, DocumentType.NationalId);
        var (stranger, _) = await TestAuth.SignInAsync(factory);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/documents/{id}/file")).StatusCode);
    }

    private record DocumentListItem(Guid Id, string Type, string Status, string? RejectReason, DateOnly? ExpiresOn, Guid? TruckId);
}

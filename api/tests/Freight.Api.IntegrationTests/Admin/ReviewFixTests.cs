using System.Net;
using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Payments;
using Freight.Api.Modules.Disputes;
using Freight.Api.Modules.Loads;
using Freight.Api.Modules.Payments;
using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Freight.Api.IntegrationTests.Admin;

/// <summary>Fixes from the final review of the admin web app branch.</summary>
public class AdminReviewFixTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private record IdResponse(Guid Id);
    private record Tokens(string AccessToken, string RefreshToken);
    private record Created(Guid Id, string SetupUrl);
    private record Unfinished(Guid Id, Guid LoadId, string Outcome, string LoadStatus);

    private async Task<Guid> OpenDisputeAsync(BiddingScenario s)
    {
        var form = new MultipartFormDataContent { { new StringContent("not_picked_up"), "reason" }, { new StringContent("Driver never came"), "description" } };
        return (await (await s.Shipper.PostAsync($"/loads/{s.LoadId}/disputes", form)).Content.ReadFromJsonAsync<IdResponse>())!.Id;
    }

    /// <summary>The resolution was saved but the money step never ran (crash, provider or database error).</summary>
    private Task SimulateResolvedWithoutMoneyAsync(Guid disputeId, Guid loadId, DisputeOutcome outcome, LoadStatus loadStatus, Guid staffId) =>
        factory.WithDbAsync(async db =>
        {
            await db.Disputes.Where(d => d.Id == disputeId).ExecuteUpdateAsync(x => x
                .SetProperty(d => d.Status, DisputeStatus.Resolved).SetProperty(d => d.Outcome, outcome)
                .SetProperty(d => d.ResolvedBy, staffId).SetProperty(d => d.ResolvedAt, factory.Clock.GetUtcNow())
                .SetProperty(d => d.ResolutionNote, "Decided"));
            await db.Loads.Where(l => l.Id == loadId).ExecuteUpdateAsync(x => x.SetProperty(l => l.Status, loadStatus));
        });

    // Important #3
    [Fact]
    public async Task Reset2fa_OldPasswordCannotEnrolANewAuthenticator()
    {
        var admin = await StaffUsers.SignInAsync(factory, Roles.Admin);
        var user = await StaffUsers.CreateAsync(factory, Roles.Support, enableTotp: true);
        var reset = (await (await admin.PostAsync($"/admin/staff/{user.Id}/reset-2fa", null)).Content.ReadFromJsonAsync<Created>())!;

        var anon = factory.CreateClient();
        var stolen = await anon.PostAsJsonAsync("/staff/auth/totp/setup", new { email = user.Email, password = user.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, stolen.StatusCode);

        // Only the new link sets a password, and then the authenticator can be connected.
        var token = reset.SetupUrl[(reset.SetupUrl.IndexOf('#') + 1)..];
        (await anon.PostAsJsonAsync("/staff/auth/setup", new { token, password = "A-brand-new-pass-1!" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await anon.PostAsJsonAsync("/staff/auth/totp/setup", new { email = user.Email, password = "A-brand-new-pass-1!" })).StatusCode);
    }

    // Important #5
    [Fact]
    public async Task DisabledStaff_RefreshSaysAccessRevoked()
    {
        var admin = await StaffUsers.SignInAsync(factory, Roles.Admin);
        var user = await StaffUsers.CreateAsync(factory, Roles.Support, enableTotp: true);
        var login = await factory.CreateClient().PostAsJsonAsync("/staff/auth/login",
            new { email = user.Email, password = user.Password, totpCode = Totp.Code(user.TotpKey!, factory.Clock.GetUtcNow()) });
        var tokens = (await login.Content.ReadFromJsonAsync<Tokens>())!;
        (await admin.PostAsync($"/admin/staff/{user.Id}/disable", null)).EnsureSuccessStatusCode();

        var refresh = await factory.CreateClient().PostAsJsonAsync("/auth/refresh", new { refreshToken = tokens.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        Assert.Contains("access_revoked", await refresh.Content.ReadAsStringAsync());
    }

    // Important #2 — release never happened
    [Fact]
    public async Task ResolvedReleaseWithoutPayout_IsListed_AndCanBeFinishedOnce()
    {
        var (admin, adminUser) = await StaffUsers.SignInWithUserAsync(factory, Roles.Admin);
        var (other, _) = await StaffUsers.SignInWithUserAsync(factory, Roles.Admin);
        var s = await AwardSetup.PaidAsync(factory);
        var id = await OpenDisputeAsync(s);
        await SimulateResolvedWithoutMoneyAsync(id, s.LoadId, DisputeOutcome.FullRelease, LoadStatus.Disputed, adminUser.Id);

        var list = await admin.GetFromJsonAsync<List<Unfinished>>("/admin/disputes/unfinished");
        var row = Assert.Single(list!, u => u.Id == id);
        Assert.Equal(("FullRelease", "Disputed"), (row.Outcome, row.LoadStatus));

        var both = await Task.WhenAll(admin.PostAsync($"/admin/disputes/{id}/finish", null), other.PostAsync($"/admin/disputes/{id}/finish", null));
        Assert.Single(both, r => r.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(both, r => r.StatusCode == HttpStatusCode.Conflict);
        await factory.WithDbAsync(async db =>
        {
            Assert.Equal(LoadStatus.Completed, await db.Loads.Where(l => l.Id == s.LoadId).Select(l => l.Status).SingleAsync());
            Assert.Equal(1, await db.Payouts.CountAsync(p => p.LoadId == s.LoadId));
        });
        Assert.DoesNotContain(await admin.GetFromJsonAsync<List<Unfinished>>("/admin/disputes/unfinished") ?? [], u => u.Id == id);
    }

    // Important #2 — refund never recorded
    [Fact]
    public async Task ResolvedRefundWithoutRefundRow_IsListed_AndFinishingRefundsOnce()
    {
        var (admin, adminUser) = await StaffUsers.SignInWithUserAsync(factory, Roles.Admin);
        var s = await AwardSetup.PaidAsync(factory);
        var id = await OpenDisputeAsync(s);
        await SimulateResolvedWithoutMoneyAsync(id, s.LoadId, DisputeOutcome.FullRefund, LoadStatus.Refunded, adminUser.Id);

        Assert.Contains(await admin.GetFromJsonAsync<List<Unfinished>>("/admin/disputes/unfinished") ?? [], u => u.Id == id);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/admin/disputes/{id}/finish", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/admin/disputes/{id}/finish", null)).StatusCode);
        await factory.WithDbAsync(async db => Assert.Equal(1, await db.Refunds.CountAsync(r => r.LoadId == s.LoadId)));
        using var scope = factory.Services.CreateScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<ILedger>().ReconcilesAsync(s.LoadId));
    }

    [Fact]
    public async Task FinishMoney_IsAdminOnly_AndNormalResolutionsAreNotListed()
    {
        var support = await StaffUsers.SignInAsync(factory, Roles.Support);
        var admin = await StaffUsers.SignInAsync(factory, Roles.Admin);
        Assert.Equal(HttpStatusCode.Forbidden, (await support.GetAsync("/admin/disputes/unfinished")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await support.PostAsync($"/admin/disputes/{Guid.NewGuid()}/finish", null)).StatusCode);

        var s = await AwardSetup.PaidAsync(factory);
        var id = await OpenDisputeAsync(s);
        (await support.PostAsJsonAsync($"/admin/disputes/{id}/resolve", new { outcome = "FullRefund", note = "No pickup" })).EnsureSuccessStatusCode();
        Assert.DoesNotContain(await admin.GetFromJsonAsync<List<Unfinished>>("/admin/disputes/unfinished") ?? [], u => u.Id == id);
    }
}

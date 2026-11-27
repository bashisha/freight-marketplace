using System.Net;
using System.Net.Http.Json;
using Freight.Api.Shared;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.IntegrationTests.Admin;

public class StaffManagementTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private record Created(Guid Id, string SetupUrl);
    private record StaffRow(Guid Id, string Email, string Name, string Role, string Status, DateTimeOffset? LastSignInAt);
    private record Me(Guid Id, string Email, string Name, string Role);
    private record TotpSetup(string SetupKey, string OtpAuthUri);
    private record Tokens(string AccessToken, string RefreshToken);

    private static string NewEmail() => $"new-{Guid.NewGuid():N}@example.test";
    private static string TokenOf(string setupUrl) => setupUrl[(setupUrl.IndexOf('#') + 1)..];
    private const string Password = "A-strong-password-1!";

    private async Task<(HttpClient Client, StaffUser User)> SignInAsync(string role)
    {
        var user = await StaffUsers.CreateAsync(factory, role, enableTotp: true);
        return (await LoginAsync(user), user);
    }

    private async Task<HttpClient> LoginAsync(StaffUser user)
    {
        var res = await LoginRawAsync(user.Email, user.Password, Totp.Code(user.TotpKey!, factory.Clock.GetUtcNow()));
        res.EnsureSuccessStatusCode();
        return TestAuth.Bearer(factory, (await res.Content.ReadFromJsonAsync<Tokens>())!.AccessToken);
    }

    private Task<HttpResponseMessage> LoginRawAsync(string email, string password, string code) =>
        factory.CreateClient().PostAsJsonAsync("/staff/auth/login", new { email, password, totpCode = code });

    private async Task<Created> CreateStaffAsync(HttpClient admin, string role, string? email = null)
    {
        var res = await admin.PostAsJsonAsync("/admin/staff", new { email = email ?? NewEmail(), name = "Selam Tesfay", role });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<Created>())!;
    }

    /// <summary>Completes setup through the link: password, then authenticator. Returns the TOTP key.</summary>
    private async Task<string> CompleteSetupAsync(string email, string setupUrl)
    {
        var anon = factory.CreateClient();
        (await anon.PostAsJsonAsync("/staff/auth/setup", new { token = TokenOf(setupUrl), password = Password })).EnsureSuccessStatusCode();
        var totp = (await (await anon.PostAsJsonAsync("/staff/auth/totp/setup", new { email, password = Password })).Content.ReadFromJsonAsync<TotpSetup>())!;
        (await anon.PostAsJsonAsync("/staff/auth/totp/confirm",
            new { email, password = Password, totpCode = Totp.Code(totp.SetupKey, factory.Clock.GetUtcNow()) })).EnsureSuccessStatusCode();
        return totp.SetupKey;
    }

    private async Task<int> AuditCountAsync(string action, Guid entityId)
    {
        var n = 0;
        await factory.WithDbAsync(async db => n = await db.AuditEntries.CountAsync(a => a.Action == action && a.EntityId == entityId));
        return n;
    }

    [Fact]
    public async Task AdminCreatesSupport_SetupLinkWorksOnce()
    {
        var (admin, _) = await SignInAsync(Roles.Admin);
        var email = NewEmail();
        var created = await CreateStaffAsync(admin, Roles.Support, email);
        Assert.StartsWith("https://admin.freight.test/setup#", created.SetupUrl);
        Assert.Equal(1, await AuditCountAsync("staff.create", created.Id));

        var key = await CompleteSetupAsync(email, created.SetupUrl);
        var again = await factory.CreateClient().PostAsJsonAsync("/staff/auth/setup", new { token = TokenOf(created.SetupUrl), password = Password });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("setup_link_invalid", await again.Content.ReadAsStringAsync());

        var login = await LoginRawAsync(email, Password, Totp.Code(key, factory.Clock.GetUtcNow()));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var rows = await admin.GetFromJsonAsync<List<StaffRow>>("/admin/staff");
        var row = Assert.Single(rows!, r => r.Id == created.Id);
        Assert.Equal(("Support", "Active", "Selam Tesfay"), (row.Role, row.Status, row.Name));
        Assert.NotNull(row.LastSignInAt);
    }

    [Fact]
    public async Task SetupLink_ExpiresAfter24h()
    {
        var (admin, _) = await SignInAsync(Roles.Admin);
        var created = await CreateStaffAsync(admin, Roles.Support);
        Assert.Equal("SetupPending", (await admin.GetFromJsonAsync<List<StaffRow>>("/admin/staff"))!.Single(r => r.Id == created.Id).Status);
        factory.Clock.Advance(TimeSpan.FromHours(24).Add(TimeSpan.FromMinutes(1)));
        var res = await factory.CreateClient().PostAsJsonAsync("/staff/auth/setup", new { token = TokenOf(created.SetupUrl), password = Password });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Support_CannotManageStaff()
    {
        var (support, _) = await SignInAsync(Roles.Support);
        var id = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await support.GetAsync("/admin/staff")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await support.PostAsJsonAsync("/admin/staff", new { email = NewEmail(), name = "X", role = "Admin" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await support.PatchAsJsonAsync($"/admin/staff/{id}", new { role = "Admin" })).StatusCode);
        foreach (var action in new[] { "disable", "enable", "reset-2fa" })
            Assert.Equal(HttpStatusCode.Forbidden, (await support.PostAsync($"/admin/staff/{id}/{action}", null)).StatusCode);
    }

    [Fact]
    public async Task Admin_CannotDisableOrDemoteSelf()
    {
        var (admin, me) = await SignInAsync(Roles.Admin);
        var disable = await admin.PostAsync($"/admin/staff/{me.Id}/disable", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, disable.StatusCode);
        Assert.Contains("cannot_change_self", await disable.Content.ReadAsStringAsync());
        var demote = await admin.PatchAsJsonAsync($"/admin/staff/{me.Id}", new { role = "Support" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, demote.StatusCode);
    }

    [Fact]
    public async Task DisabledStaff_NextRequest401()
    {
        var (admin, _) = await SignInAsync(Roles.Admin);
        var (support, supportUser) = await SignInAsync(Roles.Support);
        Assert.Equal(HttpStatusCode.OK, (await support.GetAsync("/admin/verification/queue")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/admin/staff/{supportUser.Id}/disable", null)).StatusCode);
        var refused = await support.GetAsync("/admin/verification/queue");
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Contains("staff_access_revoked", await refused.Content.ReadAsStringAsync()); // the app says "disabled", not "expired"
        var login = await LoginRawAsync(supportUser.Email, supportUser.Password, Totp.Code(supportUser.TotpKey!, factory.Clock.GetUtcNow()));
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.Equal(1, await AuditCountAsync("staff.disable", supportUser.Id));

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/admin/staff/{supportUser.Id}/enable", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await (await LoginAsync(supportUser)).GetAsync("/admin/verification/queue")).StatusCode);
    }

    [Fact]
    public async Task RoleChange_AppliesOnNextRequest()
    {
        var (a, _) = await SignInAsync(Roles.Admin);
        var (b, userB) = await SignInAsync(Roles.Admin);
        Assert.Equal(HttpStatusCode.OK, (await b.GetAsync("/admin/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.PatchAsJsonAsync($"/admin/staff/{userB.Id}", new { role = "Support" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await b.GetAsync("/admin/settings")).StatusCode); // same token
        Assert.Equal(HttpStatusCode.OK, (await b.GetAsync("/admin/verification/queue")).StatusCode);
        Assert.Equal(1, await AuditCountAsync("staff.role", userB.Id));
    }

    [Fact]
    public async Task WrongCodes_FiveTimes_LocksFifteenMinutes()
    {
        var user = await StaffUsers.CreateAsync(factory, Roles.Support, enableTotp: true);
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginRawAsync(user.Email, user.Password, "000000")).StatusCode);
        var locked = await LoginRawAsync(user.Email, user.Password, Totp.Code(user.TotpKey!, factory.Clock.GetUtcNow()));
        Assert.Equal(HttpStatusCode.Locked, locked.StatusCode);
        await factory.WithDbAsync(async db =>
        {
            var end = await db.Users.Where(u => u.Id == user.Id).Select(u => u.LockoutEnd).SingleAsync();
            Assert.NotNull(end);
            Assert.InRange(end!.Value - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(16));
        });
    }

    [Fact]
    public async Task Reset2fa_RequiresNewSetup()
    {
        var (admin, _) = await SignInAsync(Roles.Admin);
        var user = await StaffUsers.CreateAsync(factory, Roles.Support, enableTotp: true);
        var res = await admin.PostAsync($"/admin/staff/{user.Id}/reset-2fa", null);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("#", (await res.Content.ReadFromJsonAsync<Created>())!.SetupUrl);
        // The reset also removes the password: only the new setup link can set one (see AdminReviewFixTests).
        var login = await LoginRawAsync(user.Email, user.Password, Totp.Code(user.TotpKey!, factory.Clock.GetUtcNow()));
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.Equal(1, await AuditCountAsync("staff.reset_2fa", user.Id));
    }

    [Fact]
    public async Task StaffMe_ReturnsRole()
    {
        var (support, user) = await SignInAsync(Roles.Support);
        var me = await support.GetFromJsonAsync<Me>("/staff/me");
        Assert.Equal((user.Id, user.Email, "Support"), (me!.Id, me.Email, me.Role));
    }

    [Fact]
    public async Task ChangePassword_RequiresCurrent()
    {
        var (support, user) = await SignInAsync(Roles.Support);
        var wrong = await support.PostAsJsonAsync("/staff/auth/password", new { currentPassword = "nope", newPassword = Password });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await support.PostAsJsonAsync("/staff/auth/password", new { currentPassword = user.Password, newPassword = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginRawAsync(user.Email, Password, Totp.Code(user.TotpKey!, factory.Clock.GetUtcNow()))).StatusCode);
    }
}

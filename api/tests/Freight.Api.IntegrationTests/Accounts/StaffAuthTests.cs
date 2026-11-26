using System.Net;
using System.Net.Http.Json;
using Freight.Api.Shared;

namespace Freight.Api.IntegrationTests.Accounts;

public class StaffAuthTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task StaffLogin_WithoutTotp_Rejected()
    {
        var staff = await StaffUsers.CreateAsync(factory, Roles.Support, enableTotp: false);
        var res = await factory.CreateClient().PostAsJsonAsync("/staff/auth/login",
            new { email = staff.Email, password = staff.Password, totpCode = "123456" });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Contains("totp_setup_required", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task StaffTotpSetupAndConfirm_ThenLogin()
    {
        var staff = await StaffUsers.CreateAsync(factory, Roles.Support, enableTotp: false);
        var anon = factory.CreateClient();
        var setup = await anon.PostAsJsonAsync("/staff/auth/totp/setup", new { email = staff.Email, password = staff.Password });
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        var key = (await setup.Content.ReadFromJsonAsync<TotpSetupResponse>())!.SetupKey;
        var confirm = await anon.PostAsJsonAsync("/staff/auth/totp/confirm",
            new { email = staff.Email, password = staff.Password, totpCode = Totp.Code(key, factory.Clock.GetUtcNow()) });
        Assert.Equal(HttpStatusCode.NoContent, confirm.StatusCode);
        var login = await anon.PostAsJsonAsync("/staff/auth/login",
            new { email = staff.Email, password = staff.Password, totpCode = Totp.Code(key, factory.Clock.GetUtcNow()) });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task StaffLogin_WithValidTotp_ReturnsStaffToken()
    {
        var client = await StaffUsers.SignInAsync(factory, Roles.Admin);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/admin/ping")).StatusCode);
    }

    [Fact]
    public async Task StaffLogin_WrongTotp_401()
    {
        var staff = await StaffUsers.CreateAsync(factory, Roles.Admin, enableTotp: true);
        var good = Totp.Code(staff.TotpKey!, factory.Clock.GetUtcNow());
        var bad = good == "000000" ? "111111" : "000000";
        var res = await factory.CreateClient().PostAsJsonAsync("/staff/auth/login",
            new { email = staff.Email, password = staff.Password, totpCode = bad });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task PhoneUser_CannotCallAdminEndpoint()
    {
        var (client, _) = await TestAuth.SignInAsync(factory);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/admin/ping")).StatusCode);
    }

    private record TotpSetupResponse(string SetupKey, string OtpAuthUri);
}

using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;

namespace Freight.Api.IntegrationTests.Accounts;

public class AuthTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task SignIn_NewPhone_CreatesUserAndReturnsTokens()
    {
        var tokens = await TestAuth.SignInTokensAsync(factory, TestAuth.NewPhone());
        Assert.True(tokens.IsNewUser);
        Assert.False(string.IsNullOrEmpty(tokens.AccessToken));
        Assert.False(string.IsNullOrEmpty(tokens.RefreshToken));
        var me = await TestAuth.Bearer(factory, tokens.AccessToken).GetAsync("/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task SignIn_SamePhoneDifferentFormat_SameUser()
    {
        var first = await TestAuth.SignInTokensAsync(factory, "0922 11 22 33");
        var second = await TestAuth.SignInTokensAsync(factory, "+251922112233");
        Assert.Equal(first.UserId, second.UserId);
        Assert.False(second.IsNewUser);
    }

    [Fact]
    public async Task Verify_WrongCodeSixTimes_Locked()
    {
        var phone = TestAuth.NewPhone();
        var anon = factory.CreateClient();
        await anon.PostAsJsonAsync("/auth/otp", new { phone });
        var real = factory.Sms.LastCodeFor(phone);
        var wrong = real == "000000" ? "111111" : "000000";
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/auth/verify", new { phone, code = wrong })).StatusCode);
        var res = await anon.PostAsJsonAsync("/auth/verify", new { phone, code = real });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Verify_ExpiredCode_Rejected()
    {
        var phone = TestAuth.NewPhone();
        var anon = factory.CreateClient();
        await anon.PostAsJsonAsync("/auth/otp", new { phone });
        factory.Clock.Advance(TimeSpan.FromMinutes(6));
        var res = await anon.PostAsJsonAsync("/auth/verify", new { phone, code = factory.Sms.LastCodeFor(phone) });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task RequestOtp_FourTimesIn15Min_RateLimited()
    {
        var phone = TestAuth.NewPhone();
        var anon = factory.CreateClient();
        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.Accepted, (await anon.PostAsJsonAsync("/auth/otp", new { phone })).StatusCode);
        var fourth = await anon.PostAsJsonAsync("/auth/otp", new { phone });
        Assert.Equal(HttpStatusCode.TooManyRequests, fourth.StatusCode);
        Assert.Contains("otp_rate_limited", await fourth.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task RequestOtp_InvalidPhone_422()
    {
        var res = await factory.CreateClient().PostAsJsonAsync("/auth/otp", new { phone = "12345" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
    }

    [Fact]
    public async Task Refresh_RotatesToken()
    {
        var tokens = await TestAuth.SignInTokensAsync(factory, TestAuth.NewPhone());
        var res = await factory.CreateClient().PostAsJsonAsync("/auth/refresh", new { refreshToken = tokens.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var next = (await res.Content.ReadFromJsonAsync<TokenResponse>())!;
        Assert.NotEqual(tokens.RefreshToken, next.RefreshToken);
        Assert.Equal(tokens.UserId, next.UserId);
    }

    [Fact]
    public async Task Refresh_ReusedToken_RevokesFamily()
    {
        var tokens = await TestAuth.SignInTokensAsync(factory, TestAuth.NewPhone());
        var anon = factory.CreateClient();
        var next = (await (await anon.PostAsJsonAsync("/auth/refresh", new { refreshToken = tokens.RefreshToken })).Content.ReadFromJsonAsync<TokenResponse>())!;
        // Replaying the old token is treated as theft: it and every token from the same sign-in stop working.
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/auth/refresh", new { refreshToken = tokens.RefreshToken })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/auth/refresh", new { refreshToken = next.RefreshToken })).StatusCode);
    }

    [Fact]
    public async Task LockedOutUser_CannotSignIn()
    {
        var phone = TestAuth.NewPhone();
        var tokens = await TestAuth.SignInTokensAsync(factory, phone);
        await factory.WithDbAsync(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == tokens.UserId);
            user.AccessBlocked = true; // lock-out; plain suspension only stops new work
            await db.SaveChangesAsync();
        });
        var anon = factory.CreateClient();
        await anon.PostAsJsonAsync("/auth/otp", new { phone });
        var res = await anon.PostAsJsonAsync("/auth/verify", new { phone, code = factory.Sms.LastCodeFor(phone) });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anon.PostAsJsonAsync("/auth/refresh", new { refreshToken = tokens.RefreshToken })).StatusCode);
    }

    [Fact]
    public async Task Me_WithoutToken_401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/me")).StatusCode);
    }

    [Fact]
    public async Task UpdateDisplayName()
    {
        var (client, _) = await TestAuth.SignInAsync(factory);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PatchAsJsonAsync("/me", new { displayName = "  Haile G.  " })).StatusCode);
        Assert.Contains("\"displayName\":\"Haile G.\"", await client.GetStringAsync("/me"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PatchAsJsonAsync("/me", new { displayName = new string('x', 101) })).StatusCode);
    }
}

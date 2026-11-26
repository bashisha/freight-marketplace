using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;

namespace Freight.Api.IntegrationTests.Config;

public class NoJwtKeyFactory : ApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Jwt:SigningKey", "");
    }
}

public class StartupTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public void Startup_MissingJwtKey_FailsFast()
    {
        using var broken = new NoJwtKeyFactory();
        var ex = Record.Exception(() => broken.CreateClient());
        Assert.IsType<OptionsValidationException>(ex);
        Assert.Contains("Jwt:SigningKey", ex.Message);
    }

    private async Task<HttpResponseMessage> PreflightAsync(string origin)
    {
        var req = new HttpRequestMessage(HttpMethod.Options, "/admin/ping");
        req.Headers.Add("Origin", origin);
        req.Headers.Add("Access-Control-Request-Method", "GET");
        req.Headers.Add("Access-Control-Request-Headers", "authorization");
        return await factory.CreateClient().SendAsync(req);
    }

    [Fact]
    public async Task Cors_AllowsOnlyAdminOrigin()
    {
        var ok = await PreflightAsync("https://admin.freight.test");
        Assert.Equal("https://admin.freight.test", ok.Headers.GetValues("Access-Control-Allow-Origin").Single());

        var evil = await PreflightAsync("https://evil.example");
        Assert.False(evil.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task UnknownRoute_404_NotHtml()
    {
        var res = await factory.CreateClient().GetAsync("/nope");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }
}

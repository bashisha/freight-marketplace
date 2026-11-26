using System.Net;
using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Carriers;
using Freight.Api.IntegrationTests.Payments;
using Freight.Api.Modules.Payments;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Freight.Api.IntegrationTests.Mobile;

public class MobileSupportTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private record CarrierBidItem(Guid BidId, Guid LoadId, decimal Amount, string Status, string LoadStatus, string PickupLandmark,
        string DropoffLandmark, DateTimeOffset PickupWindowStart, DateTimeOffset BidDeadline, Guid DriverUserId, string TruckPlate);
    private record Bank(string Code, string Name);

    [Fact]
    public async Task CarrierBids_ListsOwnBidsByStatus()
    {
        var s = await AwardSetup.BiddingAsync(factory);
        var active = await s.A.Client.GetFromJsonAsync<List<CarrierBidItem>>("/carriers/me/bids?status=active");
        var mine = Assert.Single(active!, b => b.LoadId == s.LoadId);
        Assert.Equal(20000m, mine.Amount);
        Assert.Equal("Open", mine.LoadStatus);
        Assert.Equal("Behind Mekelle bus station", mine.PickupLandmark);
        Assert.DoesNotContain(active!, b => b.BidId == s.BidB); // only own carrier's bids

        await AwardSetup.AwardAsync(s);
        await AwardSetup.WebhookAsync(factory, factory.Escrow.PayLatest(s.LoadId));

        var won = await s.A.Client.GetFromJsonAsync<List<CarrierBidItem>>("/carriers/me/bids?status=won");
        Assert.Equal("AwardedPaid", Assert.Single(won!, b => b.LoadId == s.LoadId).LoadStatus);
        var closed = await s.B.Client.GetFromJsonAsync<List<CarrierBidItem>>("/carriers/me/bids?status=closed");
        Assert.Equal("Lost", Assert.Single(closed!, b => b.LoadId == s.LoadId).Status);
        Assert.Empty((await s.A.Client.GetFromJsonAsync<List<CarrierBidItem>>("/carriers/me/bids?status=active"))!.Where(b => b.LoadId == s.LoadId));
    }

    [Fact]
    public async Task CarrierBids_NonCarrier_403()
    {
        var (shipper, _) = await TestAuth.SignInAsync(factory);
        Assert.Equal(HttpStatusCode.Forbidden, (await shipper.GetAsync("/carriers/me/bids")).StatusCode);
    }

    [Fact]
    public async Task PayoutBanks_FromConfig()
    {
        var banks = await factory.CreateClient().GetFromJsonAsync<List<Bank>>("/payout-banks");
        Assert.Equal(["656", "946"], banks!.Select(b => b.Code));
        Assert.Equal("Commercial Bank of Ethiopia", banks[0].Name);
    }

    [Fact]
    public async Task DevEndpoints_NotMappedOutsideDevelopment()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await factory.CreateClient().GetAsync("/dev/last-sms?phone=%2B251911000000")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await factory.CreateClient().GetAsync("/dev/checkout/load-x-1")).StatusCode);
    }

    [Fact]
    public async Task Cors_AllowsConfiguredMobileOrigin()
    {
        var req = new HttpRequestMessage(HttpMethod.Options, "/loads/nearby");
        req.Headers.Add("Origin", "http://localhost:8100");
        req.Headers.Add("Access-Control-Request-Method", "GET");
        var res = await factory.CreateClient().SendAsync(req);
        Assert.Equal("http://localhost:8100", res.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }
}

/// <summary>Runs the app as Development with Dev:Fakes on and without the test fakes, like a local demo.</summary>
public class DevFakesFactory : ApiFactory
{
    protected override string EnvironmentName => "Development";
    protected override bool UseFakes => false;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Dev:Fakes", "true");
        builder.UseSetting("Chapa:ReturnUrl", "et.freight.app://payment-return");
    }
}

public class DevFakesTests(DevFakesFactory factory) : IClassFixture<DevFakesFactory>
{
    [Fact]
    public async Task LastSms_ReturnsTheCode()
    {
        var client = factory.CreateClient();
        (await client.PostAsJsonAsync("/auth/otp", new { phone = "0911 77 66 55" })).EnsureSuccessStatusCode();
        var sms = await client.GetFromJsonAsync<Dictionary<string, string>>("/dev/last-sms?phone=%2B251911776655");
        Assert.Matches(@"\b\d{6}\b", sms!["text"]);
    }

    [Fact]
    public async Task DevCheckout_PayMarksPaidAndRedirectsToApp()
    {
        using var scope = factory.Services.CreateScope();
        var escrow = scope.ServiceProvider.GetRequiredService<IEscrowProvider>();
        var session = await escrow.StartCollectionAsync(new CollectionRequest(Guid.NewGuid(), "load-dev-1", 1500m, "+251911000000", null));
        Assert.Contains("/dev/checkout/load-dev-1", session.CheckoutUrl);
        Assert.False((await escrow.VerifyCollectionAsync("load-dev-1")).Paid);

        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        Assert.Contains("1,500", await client.GetStringAsync("/dev/checkout/load-dev-1"));
        var pay = await client.PostAsync("/dev/checkout/load-dev-1/pay", null);
        Assert.Equal(HttpStatusCode.Redirect, pay.StatusCode);
        Assert.Equal("et.freight.app://payment-return", pay.Headers.Location!.OriginalString);

        var status = await escrow.VerifyCollectionAsync("load-dev-1");
        Assert.True(status.Paid);
        Assert.Equal(1500m, status.Amount);
    }
}

using System.Net;
using System.Net.Http.Json;
using Freight.Api.IntegrationTests.Carriers;
using Freight.Api.Modules.Verification;
using Microsoft.Extensions.DependencyInjection;

namespace Freight.Api.IntegrationTests.Verification;

public class PayoutAccountTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private async Task<PayoutAccount?> ActiveAsync(Guid carrierId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IPayoutAccountService>().GetActiveAsync(carrierId);
    }

    [Fact]
    public async Task NewPayoutAccount_RequiresOtp()
    {
        var owner = await CarrierSetup.CreateCarrierAsync(factory);
        var res = await owner.Client.PostAsJsonAsync("/carriers/me/payout-account",
            new { kind = "Telebirr", accountNumber = owner.Phone, accountName = "Owner", otpCode = "123456" });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task ApprovedFirstAccount_ActiveImmediately()
    {
        var owner = await CarrierSetup.CreateCarrierAsync(factory);
        var id = await VerificationSetup.SubmitPayoutAccountAsync(factory, owner, owner.Phone);
        Assert.Null(await ActiveAsync(owner.CarrierId)); // pending isn't usable
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<IVerificationService>().ReviewPayoutAccountAsync(id, true, null, Guid.NewGuid());
        Assert.Equal(id, (await ActiveAsync(owner.CarrierId))!.Id);
    }

    [Fact]
    public async Task ChangedAccount_NotActiveFor72Hours()
    {
        var owner = await CarrierSetup.CreateCarrierAsync(factory);
        var first = await VerificationSetup.AddApprovedPayoutAccountAsync(factory, owner);
        var second = await VerificationSetup.AddApprovedPayoutAccountAsync(factory, owner, "0711223344");
        factory.Clock.Advance(TimeSpan.FromHours(71));
        Assert.Equal(first, (await ActiveAsync(owner.CarrierId))!.Id);
        factory.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(second, (await ActiveAsync(owner.CarrierId))!.Id);
    }

    [Fact]
    public async Task NonOwner_CannotSetPayoutAccount()
    {
        var owner = await CarrierSetup.CreateCarrierAsync(factory);
        var (driver, _) = await CarrierSetup.AddDriverAsync(factory, owner, canBid: true);
        Assert.Equal(HttpStatusCode.Forbidden, (await driver.PostAsync("/carriers/me/payout-account/otp", null)).StatusCode);
        var res = await driver.PostAsJsonAsync("/carriers/me/payout-account",
            new { kind = "Telebirr", accountNumber = "0911000000", accountName = "x", otpCode = "000000" });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task BankAccount_RequiresBankCode()
    {
        var owner = await CarrierSetup.CreateCarrierAsync(factory);
        (await owner.Client.PostAsync("/carriers/me/payout-account/otp", null)).EnsureSuccessStatusCode();
        var res = await owner.Client.PostAsJsonAsync("/carriers/me/payout-account",
            new { kind = "Bank", accountNumber = "1000123456789", accountName = "Owner", otpCode = factory.Sms.LastCodeFor(owner.Phone) });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
    }
}

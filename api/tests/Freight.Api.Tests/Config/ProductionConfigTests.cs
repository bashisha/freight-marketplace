using Freight.Api.Modules.Payments;
using Microsoft.Extensions.Configuration;

namespace Freight.Api.Tests.Config;

public class ProductionConfigTests
{
    private static IConfiguration Production()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "Freight.Api", "appsettings.Production.json"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var api = Path.Combine(dir!.FullName, "src", "Freight.Api");
        return new ConfigurationBuilder().AddJsonFile(Path.Combine(api, "appsettings.json")).AddJsonFile(Path.Combine(api, "appsettings.Production.json")).Build();
    }

    [Fact]
    public void Production_AllowsTheAndroidAppOrigin()
    {
        // Capacitor on Android serves the app from https://localhost (androidScheme https).
        var origins = (Production()["Cors:Origins"] ?? "").Split(',', StringSplitOptions.TrimEntries);
        Assert.Contains("https://localhost", origins);
    }

    [Fact]
    public void MissingPayoutBanks_IsWarnedAbout()
    {
        var empty = new ConfigurationBuilder().AddInMemoryCollection([]).Build();
        Assert.Contains(PayoutBankEndpoints.StartupWarnings(empty), w => w.Contains("Chapa:Banks"));

        var set = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Chapa:Banks:0:Code"] = "656", ["Chapa:Banks:0:Name"] = "Commercial Bank of Ethiopia",
        }).Build();
        Assert.Empty(PayoutBankEndpoints.StartupWarnings(set));
    }
}

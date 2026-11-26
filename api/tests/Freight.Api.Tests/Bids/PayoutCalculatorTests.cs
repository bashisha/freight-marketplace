using Freight.Api.Modules.Bids;
using Freight.Api.Shared;

namespace Freight.Api.Tests.Bids;

public class PayoutCalculatorTests
{
    [Fact]
    public void Calculate_SpecExample()
    {
        var b = PayoutCalculator.Calculate(20000m, new FeeRates(8m, 1.5m, 0m, 10m));
        Assert.Equal(20000m, b.Bid);
        Assert.Equal(1600m, b.Commission);
        Assert.Equal(300m, b.CollectionFee);
        Assert.Equal(10m, b.TransferFee);
        Assert.Equal(18090m, b.Payout);
    }

    [Fact]
    public void Calculate_RoundsEachComponentAwayFromZero()
    {
        var b = PayoutCalculator.Calculate(333.33m, new FeeRates(8m, 0m, 0m, 0m));
        Assert.Equal(26.67m, b.Commission); // 26.6664 → 26.67
        Assert.Equal(306.66m, b.Payout);
    }

    [Fact]
    public void Calculate_TransferPercentAndFlatCombine()
    {
        var b = PayoutCalculator.Calculate(10000m, new FeeRates(0m, 0m, 1m, 5m));
        Assert.Equal(105m, b.TransferFee);
        Assert.Equal(9895m, b.Payout);
    }

    [Fact]
    public void Calculate_PartsAlwaysSumToBid()
    {
        foreach (var bid in new[] { 10m, 99.99m, 1234.57m, 18500m, 250000.01m })
        {
            var b = PayoutCalculator.Calculate(bid, new FeeRates(8.25m, 1.75m, 0.5m, 3.33m));
            Assert.Equal(b.Bid, b.Commission + b.CollectionFee + b.TransferFee + b.Payout);
        }
    }

    [Fact]
    public void Calculate_PayoutNotPositive_Throws()
    {
        var ex = Assert.Throws<DomainException>(() => PayoutCalculator.Calculate(10m, new FeeRates(8m, 0m, 0m, 10m)));
        Assert.Equal("bid_too_low", ex.Code);
    }

    [Fact]
    public void Calculate_NonPositiveBid_Throws() =>
        Assert.Equal("bid_invalid", Assert.Throws<DomainException>(() => PayoutCalculator.Calculate(0m, new FeeRates(8m, 0m, 0m, 0m))).Code);
}

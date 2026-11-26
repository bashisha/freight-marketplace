using Freight.Api.Modules.Loads;
using Freight.Api.Shared;
using static Freight.Api.Modules.Loads.LoadStatus;

namespace Freight.Api.Tests.Loads;

public class LoadStateMachineTests
{
    public static TheoryData<LoadStatus, LoadStatus> Allowed => new()
    {
        { Draft, Open }, { Draft, Cancelled },
        { Open, AwardedPaymentPending }, { Open, Cancelled }, { Open, Expired },
        { AwardedPaymentPending, AwardedPaid }, { AwardedPaymentPending, Open },
        { AwardedPaid, InTransit }, { AwardedPaid, Disputed },
        { InTransit, Delivered }, { InTransit, Disputed },
        { Delivered, Completed }, { Delivered, Disputed },
        { Disputed, Completed }, { Disputed, Refunded },
    };

    [Theory, MemberData(nameof(Allowed))]
    public void AllowedTransitions_True(LoadStatus from, LoadStatus to) => Assert.True(LoadStateMachine.CanTransition(from, to));

    [Fact]
    public void EverythingElse_False()
    {
        var allowed = Allowed.Select(r => ((LoadStatus)r[0], (LoadStatus)r[1])).ToHashSet();
        foreach (var from in Enum.GetValues<LoadStatus>())
        foreach (var to in Enum.GetValues<LoadStatus>())
            if (!allowed.Contains((from, to)))
                Assert.False(LoadStateMachine.CanTransition(from, to), $"{from} -> {to} should be disallowed");
    }

    [Theory]
    [InlineData(Open, Completed)]
    [InlineData(Completed, Disputed)]
    [InlineData(Refunded, Completed)]
    [InlineData(AwardedPaymentPending, InTransit)]
    public void DisallowedTransitions_False(LoadStatus from, LoadStatus to) => Assert.False(LoadStateMachine.CanTransition(from, to));

    [Fact]
    public void TransitionTo_Invalid_ThrowsDomainException()
    {
        var load = new Load { Status = Open };
        var ex = Assert.Throws<DomainException>(() => load.TransitionTo(Completed, DateTimeOffset.UtcNow));
        Assert.Equal("invalid_transition", ex.Code);
        Assert.Equal(Open, load.Status);
    }

    [Fact]
    public void TransitionTo_StampsTimes()
    {
        var now = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        var load = new Load { Status = AwardedPaid };
        load.TransitionTo(InTransit, now);
        Assert.Equal(now, load.PickedUpAt);
        load.TransitionTo(Delivered, now.AddHours(5));
        Assert.Equal(now.AddHours(5), load.DeliveredAt);
    }
}

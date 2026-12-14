using Bateia.Core.Distribution;

namespace Bateia.Core.Tests.Distribution;

public class CursorPolicyTests
{
    private static readonly TimeSpan OneHour = TimeSpan.FromHours(1);
    private static readonly TimeSpan Short = TimeSpan.FromMinutes(59);

    [Fact]
    public void Default_is_conservative()
    {
        var policy = CursorPolicy.Default;

        policy.CaughtUpPause.Should().Be(OneHour);
        policy.ConsumptionBlockedPause.Should().Be(OneHour);
        policy.RejectedPause.Should().Be(OneHour);
        policy.FailurePause.Should().Be(TimeSpan.FromMinutes(30));
    }

    [Fact]
    public void Pause_after_catching_up_cannot_be_shorter_than_one_hour()
    {
        var act = () => new CursorPolicy(Short, OneHour, OneHour, OneHour);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Pause_after_consumption_blocked_cannot_be_shorter_than_one_hour()
    {
        var act = () => new CursorPolicy(OneHour, Short, OneHour, OneHour);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Other_pauses_must_be_positive()
    {
        var zeroRejected = () => new CursorPolicy(OneHour, OneHour, TimeSpan.Zero, OneHour);
        var zeroFailure = () => new CursorPolicy(OneHour, OneHour, OneHour, TimeSpan.Zero);

        zeroRejected.Should().Throw<ArgumentOutOfRangeException>();
        zeroFailure.Should().Throw<ArgumentOutOfRangeException>();
    }
}

namespace Bateia.Core.Distribution;

/// <summary>
/// How long a cursor waits before querying the tax authority again. Defaults are deliberately conservative.
/// </summary>
/// <remarks>
/// The pause after catching up (ultNSU == maxNSU) and after "consumo indevido" can never be shorter than one hour:
/// that is the authority's rule, and the minimum is enforced here so that no configuration can create a query loop.
/// </remarks>
public sealed record CursorPolicy
{
    public static readonly TimeSpan MinimumAuthorityPause = TimeSpan.FromHours(1);

    public static CursorPolicy Default { get; } = new(
        caughtUpPause: TimeSpan.FromHours(1),
        consumptionBlockedPause: TimeSpan.FromHours(1),
        rejectedPause: TimeSpan.FromHours(1),
        failurePause: TimeSpan.FromMinutes(30));

    public CursorPolicy(TimeSpan caughtUpPause, TimeSpan consumptionBlockedPause, TimeSpan rejectedPause, TimeSpan failurePause)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(caughtUpPause, MinimumAuthorityPause);
        ArgumentOutOfRangeException.ThrowIfLessThan(consumptionBlockedPause, MinimumAuthorityPause);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(rejectedPause, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(failurePause, TimeSpan.Zero);

        CaughtUpPause = caughtUpPause;
        ConsumptionBlockedPause = consumptionBlockedPause;
        RejectedPause = rejectedPause;
        FailurePause = failurePause;
    }

    /// <summary>After reaching maxNSU or receiving "no documents".</summary>
    public TimeSpan CaughtUpPause { get; }

    /// <summary>After "consumo indevido".</summary>
    public TimeSpan ConsumptionBlockedPause { get; }

    /// <summary>After any other rejection. These usually need a human (wrong certificate, wrong CNPJ...).</summary>
    public TimeSpan RejectedPause { get; }

    /// <summary>After a call that did not get an answer (timeout, network error).</summary>
    public TimeSpan FailurePause { get; }
}

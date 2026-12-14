using Bateia.Core.Documents;

namespace Bateia.Core.Distribution;

/// <summary>
/// Capture position for one (CNPJ, source) pair, and the rules for moving it.
/// </summary>
/// <remarks>
/// This class only decides the new state. Persisting it together with the received XMLs, in a single transaction,
/// is the repository's job: if the process dies between the call and the commit, the next run repeats the call
/// from the old NSU and nothing is lost or duplicated.
/// </remarks>
public sealed class DistributionCursor
{
    public DistributionCursor(Cnpj cnpj, DocumentSource source, Nsu startAfter = default)
    {
        ArgumentNullException.ThrowIfNull(cnpj);

        Cnpj = cnpj;
        Source = source;
        LastNsu = startAfter;
        MaxNsu = startAfter;
    }

    public Cnpj Cnpj { get; private set; }

    public DocumentSource Source { get; private set; }

    /// <summary>Last NSU already captured. The next call asks for documents after it.</summary>
    public Nsu LastNsu { get; private set; }

    /// <summary>Highest NSU the authority reported in the last successful answer.</summary>
    public Nsu MaxNsu { get; private set; }

    /// <summary>The cursor must not query the authority before this moment.</summary>
    public DateTimeOffset? PausedUntil { get; private set; }

    /// <summary>Last answer that was not a rejection. Used for the "no successful query in 24h" alert.</summary>
    public DateTimeOffset? LastSuccessAt { get; private set; }

    public bool IsDue(DateTimeOffset now) => PausedUntil is null || now >= PausedUntil;

    /// <summary>Applies the authority's answer: moves the NSU forward and decides whether to pause.</summary>
    public void Apply(DistributionResult result, DateTimeOffset now, CursorPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(policy);

        switch (result.Status)
        {
            case DistributionStatus.DocumentsFound:
                Advance(result, now);
                // Keep going while there is more; once caught up, wait as the authority requires.
                PausedUntil = LastNsu >= MaxNsu ? now + policy.CaughtUpPause : null;
                break;

            case DistributionStatus.NoDocuments:
                Advance(result, now);
                PausedUntil = now + policy.CaughtUpPause;
                break;

            case DistributionStatus.ConsumptionBlocked:
                PausedUntil = now + policy.ConsumptionBlockedPause;
                break;

            case DistributionStatus.Rejected:
                PausedUntil = now + policy.RejectedPause;
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(result), result.Status, "Unknown distribution status.");
        }
    }

    /// <summary>The call got no answer (timeout, network error). The NSU stays where it was.</summary>
    public void RegisterFailure(DateTimeOffset now, CursorPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        PausedUntil = now + policy.FailurePause;
    }

    private void Advance(DistributionResult result, DateTimeOffset now)
    {
        // Never move backwards: an older ultNSU would make us download (and store) documents again.
        LastNsu = Nsu.Max(LastNsu, result.LastNsu);
        MaxNsu = Nsu.Max(LastNsu, result.MaxNsu);
        LastSuccessAt = now;
    }
}

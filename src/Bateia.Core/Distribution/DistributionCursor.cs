using Bateia.Core.Documents;

namespace Bateia.Core.Distribution;

/// <summary>
/// Capture position for one (CNPJ, source) pair, and the rules for moving it.
/// </summary>
/// <remarks>
/// This class only decides the new state. Persisting it together with the received XMLs, in a single transaction,
/// is the job of <see cref="ICaptureStore"/>.
/// If the process dies between the answer and the commit, the next run asks from the old NSU. The authority treats
/// that as out of sequence (NT 2014.002, item 3.11.4.1): it answers 656 with the last NSU it delivered. The cursor
/// then resumes from there and records what it missed in <see cref="Gaps"/>, so the loss is never silent.
/// </remarks>
public sealed class DistributionCursor
{
    private readonly List<NsuGap> _gaps = [];

    public DistributionCursor(Cnpj cnpj, DocumentSource source, Nsu startAfter = default)
    {
        ArgumentNullException.ThrowIfNull(cnpj);

        Cnpj = cnpj;
        Source = source;
        LastNsu = startAfter;
        MaxNsu = startAfter;
    }

    /// <summary>For the persistence layer, which fills the properties itself.</summary>
    private DistributionCursor() => Cnpj = null!;

    public Cnpj Cnpj { get; private set; }

    public DocumentSource Source { get; private set; }

    /// <summary>Last NSU delivered by the authority. The next call asks for documents after it. See also <see cref="Gaps"/>.</summary>
    public Nsu LastNsu { get; private set; }

    /// <summary>Highest NSU the authority has reported.</summary>
    public Nsu MaxNsu { get; private set; }

    /// <summary>The cursor must not ask for new documents before this moment.</summary>
    public DateTimeOffset? PausedUntil { get; private set; }

    /// <summary>
    /// The cursor must not make point queries before this moment. Separate from <see cref="PausedUntil"/> because the
    /// wait after catching up applies only to the sequential query; a block applies to both.
    /// </summary>
    public DateTimeOffset? PointQueriesPausedUntil { get; private set; }

    /// <summary>Last answer that was not a rejection. Used for the "no successful query in 24h" alert.</summary>
    public DateTimeOffset? LastSuccessAt { get; private set; }

    /// <summary>NSUs up to <see cref="LastNsu"/> that were delivered but not stored, still to be fetched one by one.</summary>
    public IReadOnlyList<NsuGap> Gaps => _gaps.AsReadOnly();

    public bool IsDue(DateTimeOffset now) => PausedUntil is null || now >= PausedUntil;

    /// <summary>The next NSU to fetch with a point query, or null if there is none or it is not time yet.</summary>
    /// <remarks>
    /// Newest first: in a large gap the oldest documents are probably past the 90 days the authority keeps them, and
    /// starting there would spend the hourly limit on documents that no longer exist.
    /// </remarks>
    public Nsu? NextMissingNsu(DateTimeOffset now, bool includeLargeGaps)
    {
        if (now < PointQueriesPausedUntil)
        {
            return null;
        }

        return _gaps.Where(gap => includeLargeGaps || !gap.NeedsConfirmation).MaxBy(gap => gap.Last)?.Last;
    }

    /// <summary>Applies the authority's answer to the sequential query: moves the NSU forward and decides whether to pause.</summary>
    public void Apply(DistributionResult result, DateTimeOffset now, CursorPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(policy);

        var previous = LastNsu;

        switch (result.Status)
        {
            case DistributionStatus.DocumentsFound:
                Advance(result, now);
                // Keep going while there is more; once caught up, wait as the authority requires.
                // An answer that does not move the NSU also waits: otherwise the same query would repeat in a loop.
                PausedUntil = LastNsu >= MaxNsu || LastNsu == previous ? now + policy.CaughtUpPause : null;
                break;

            case DistributionStatus.NoDocuments:
                Advance(result, now);
                PausedUntil = now + policy.CaughtUpPause;
                break;

            case DistributionStatus.ConsumptionBlocked:
                ResumeFromAuthority(result);
                Block(now, policy);
                break;

            case DistributionStatus.Rejected:
                PausedUntil = now + policy.RejectedPause;
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(result), result.Status, "Unknown distribution status.");
        }
    }

    /// <summary>
    /// Applies the answer to the point query for <paramref name="nsu"/>, given by <see cref="NextMissingNsu"/>.
    /// The NSU leaves the gap when its document arrived or when the authority says it does not exist.
    /// </summary>
    public void ApplyMissing(Nsu nsu, DistributionResult result, DateTimeOffset now, CursorPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(policy);

        switch (result.Status)
        {
            case DistributionStatus.DocumentsFound:
                if (result.Documents.All(document => document.Nsu != nsu))
                {
                    throw new ArgumentException("The answer does not contain the requested NSU.", nameof(result));
                }

                RemoveFromGap(nsu);
                PointQueriesPausedUntil = now + CursorPolicy.PointQueryInterval;
                break;

            case DistributionStatus.NoDocuments:
                // NT 2014.002, item 3.6: the authority never generated this NSU and it must be disregarded.
                RemoveFromGap(nsu);
                PointQueriesPausedUntil = now + CursorPolicy.PointQueryInterval;
                break;

            case DistributionStatus.ConsumptionBlocked:
                Block(now, policy);
                break;

            case DistributionStatus.Rejected:
                PointQueriesPausedUntil = now + policy.RejectedPause;
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(result), result.Status, "Unknown distribution status.");
        }
    }

    /// <summary>A call got no answer (timeout, network error). The NSU stays where it was and both queries wait.</summary>
    public void RegisterFailure(DateTimeOffset now, CursorPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        PauseEverythingUntil(now + policy.FailurePause);
    }

    /// <summary>A block covers every kind of query, and any query during it restarts the hour (NT 3.11.4.2).</summary>
    private void Block(DateTimeOffset now, CursorPolicy policy) => PauseEverythingUntil(now + policy.ConsumptionBlockedPause);

    /// <summary>Never shortens a pause already in place: one query's failure must not cut the other's mandatory wait.</summary>
    private void PauseEverythingUntil(DateTimeOffset moment)
    {
        PausedUntil = PausedUntil > moment ? PausedUntil : moment;
        PointQueriesPausedUntil = PointQueriesPausedUntil > moment ? PointQueriesPausedUntil : moment;
    }

    private void RemoveFromGap(Nsu nsu)
    {
        var index = _gaps.FindIndex(gap => gap.Last == nsu);
        if (index < 0)
        {
            throw new ArgumentException("Only the last NSU of a gap can be closed.", nameof(nsu));
        }

        var gap = _gaps[index];
        if (gap.First == nsu)
        {
            _gaps.RemoveAt(index);
        }
        else
        {
            _gaps[index] = new NsuGap(gap.First, new Nsu(nsu.Value - 1));
        }
    }

    /// <summary>
    /// Follows the sequence kept by the authority when it is ahead of ours. Insisting on the old NSU would be rejected
    /// again on every attempt. When the answer carries no NSU (or an older one), nothing changes.
    /// </summary>
    private void ResumeFromAuthority(DistributionResult result)
    {
        if (result.LastNsu <= LastNsu)
        {
            return;
        }

        _gaps.Add(new NsuGap(new Nsu(LastNsu.Value + 1), result.LastNsu));
        LastNsu = result.LastNsu;
        MaxNsu = Nsu.Max(MaxNsu, Nsu.Max(LastNsu, result.MaxNsu));
    }

    private void Advance(DistributionResult result, DateTimeOffset now)
    {
        // Never move backwards: an older ultNSU would make us download (and store) documents again.
        LastNsu = Nsu.Max(LastNsu, result.LastNsu);
        MaxNsu = Nsu.Max(LastNsu, result.MaxNsu);
        LastSuccessAt = now;
    }
}

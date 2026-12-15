using Bateia.Core.Distribution;
using Bateia.Core.Documents;

namespace Bateia.Worker;

/// <summary>A CNPJ to capture and whether the user confirmed closing its large gaps.</summary>
public sealed record CaptureTarget(Cnpj Cnpj, bool FetchLargeGaps);

/// <summary>
/// Runs one capture step: at most one query to the authority, with its answer saved before returning.
/// Not thread-safe; the collector processes one cursor at a time.
/// </summary>
public sealed class CursorCollector(
    IServiceScopeFactory scopes,
    CursorPolicy policy,
    TimeProvider time,
    ILogger<CursorCollector> logger)
{
    private readonly Dictionary<(Cnpj, DocumentSource), DateTimeOffset> _heldUntil = [];
    private readonly HashSet<(Cnpj, DocumentSource, Nsu)> _reportedGaps = [];

    /// <returns>True when the next batch of this cursor can be fetched right away.</returns>
    public async Task<bool> RunOnceAsync(IDfeDistributionClient client, CaptureTarget target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(target);

        var key = (target.Cnpj, client.Source);
        var now = time.GetUtcNow();
        if (_heldUntil.TryGetValue(key, out var heldUntil) && now < heldUntil)
        {
            return false;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<ICaptureStore>();
            var cursor = await store.GetOrAddCursorAsync(target.Cnpj, client.Source, cancellationToken);

            if (cursor.IsDue(now))
            {
                await FetchNextAsync(client, store, cursor, cancellationToken);
            }
            else if (cursor.NextMissingNsu(now, target.FetchLargeGaps) is { } missing)
            {
                await FetchMissingAsync(client, store, cursor, missing, cancellationToken);
            }

            ReportLargeGaps(cursor, target);
            return cursor.IsDue(time.GetUtcNow());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // The answer could not be saved, so the pause it asked for is not in the database either. Without this hold
            // the next step would query again at once, possibly during a block, which restarts the authority's hour.
            _heldUntil[key] = time.GetUtcNow() + policy.ConsumptionBlockedPause;
            logger.LogError(exception, "{Source} {Cnpj}: could not read or save the capture state. No queries until {HeldUntil:u}.",
                client.Source.ToCode(), target.Cnpj.Masked, _heldUntil[key]);
            return false;
        }
    }

    private async Task FetchNextAsync(
        IDfeDistributionClient client, ICaptureStore store, DistributionCursor cursor, CancellationToken cancellationToken)
    {
        var result = await TryQueryAsync(
            cursor, store, () => client.FetchAfterAsync(cursor.Cnpj, cursor.LastNsu, cancellationToken));
        if (result is null)
        {
            return;
        }

        var gapsBefore = cursor.Gaps.Count;
        var now = time.GetUtcNow();
        cursor.Apply(result, now, policy);
        await SaveAnswerAsync(store, cursor, result, now);

        if (result.Status is DistributionStatus.DocumentsFound or DistributionStatus.NoDocuments)
        {
            logger.LogInformation("{Source} {Cnpj}: {Count} document(s) received, NSU {LastNsu} of {MaxNsu}.",
                cursor.Source.ToCode(), cursor.Cnpj.Masked, result.Documents.Count, cursor.LastNsu, cursor.MaxNsu);
        }
        else
        {
            LogRefusal(cursor, result, cursor.PausedUntil);
        }

        if (cursor.Gaps.Count > gapsBefore)
        {
            var gap = cursor.Gaps[^1];
            logger.LogWarning("{Source} {Cnpj}: NSUs {First} to {Last} were delivered by the authority but not stored here. Recorded as a gap.",
                cursor.Source.ToCode(), cursor.Cnpj.Masked, gap.First, gap.Last);
        }
    }

    private async Task FetchMissingAsync(
        IDfeDistributionClient client, ICaptureStore store, DistributionCursor cursor, Nsu missing, CancellationToken cancellationToken)
    {
        var result = await TryQueryAsync(cursor, store, () => client.FetchOneAsync(cursor.Cnpj, missing, cancellationToken));
        if (result is null)
        {
            return;
        }

        var now = time.GetUtcNow();
        cursor.ApplyMissing(missing, result, now, policy);
        await SaveAnswerAsync(store, cursor, result, now);

        switch (result.Status)
        {
            case DistributionStatus.DocumentsFound:
                logger.LogInformation("{Source} {Cnpj}: missing NSU {Nsu} recovered, {Remaining} to go.",
                    cursor.Source.ToCode(), cursor.Cnpj.Masked, missing, cursor.Gaps.Sum(gap => gap.Count));
                break;

            case DistributionStatus.NoDocuments:
                logger.LogWarning("{Source} {Cnpj}: the authority has no document for the missing NSU {Nsu}. Skipped, {Remaining} to go.",
                    cursor.Source.ToCode(), cursor.Cnpj.Masked, missing, cursor.Gaps.Sum(gap => gap.Count));
                break;

            default:
                LogRefusal(cursor, result, cursor.PointQueriesPausedUntil);
                break;
        }
    }

    /// <summary>Null when there was no answer; the failure and its pause are already saved.</summary>
    private async Task<DistributionResult?> TryQueryAsync(
        DistributionCursor cursor, ICaptureStore store, Func<Task<DistributionResult>> query)
    {
        try
        {
            return await query();
        }
        catch (DistributionException exception)
        {
            var now = time.GetUtcNow();
            cursor.RegisterFailure(now, policy);
            await store.SaveAsync(cursor, [], now, CancellationToken.None);

            // Only the message: the inner exception may quote the request or the response.
            logger.LogError("{Source} {Cnpj}: {Error} Next attempt after {RetryAt:u}.",
                cursor.Source.ToCode(), cursor.Cnpj.Masked, exception.Message, now + policy.FailurePause);
            return null;
        }
    }

    /// <summary>
    /// Deliberately not cancellable: the authority already counts this answer as delivered, so dropping it because the
    /// application is stopping would open a gap.
    /// </summary>
    private static Task SaveAnswerAsync(ICaptureStore store, DistributionCursor cursor, DistributionResult result, DateTimeOffset now) =>
        store.SaveAsync(cursor, result.Documents, now, CancellationToken.None);

    private void LogRefusal(DistributionCursor cursor, DistributionResult result, DateTimeOffset? pausedUntil) =>
        logger.LogWarning("{Source} {Cnpj}: refused with {StatusCode} ({Message}). Paused until {PausedUntil:u}.",
            cursor.Source.ToCode(), cursor.Cnpj.Masked, result.StatusCode, result.Message, pausedUntil);

    /// <summary>Once per gap and per run of the application, so the warning also shows up after a restart.</summary>
    private void ReportLargeGaps(DistributionCursor cursor, CaptureTarget target)
    {
        if (target.FetchLargeGaps)
        {
            return;
        }

        foreach (var gap in cursor.Gaps.Where(gap => gap.NeedsConfirmation))
        {
            if (_reportedGaps.Add((cursor.Cnpj, cursor.Source, gap.First)))
            {
                logger.LogWarning(
                    "{Source} {Cnpj}: {Count} missing NSUs ({First} to {Last}) will not be fetched without confirmation. " +
                    "Another system probably queries this CNPJ. To fetch them, about {Days:F0} day(s), set FetchLargeGaps to true for the company.",
                    cursor.Source.ToCode(), cursor.Cnpj.Masked, gap.Count, gap.First, gap.Last,
                    Math.Ceiling((gap.Count * CursorPolicy.PointQueryInterval).TotalDays));
            }
        }
    }
}

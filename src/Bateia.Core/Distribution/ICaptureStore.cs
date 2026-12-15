using Bateia.Core.Documents;

namespace Bateia.Core.Distribution;

/// <summary>Persists cursors and the raw documents they captured. Not thread-safe: use one instance per unit of work.</summary>
public interface ICaptureStore
{
    /// <summary>Returns the cursor of this (CNPJ, source) pair, creating it at NSU zero on first use.</summary>
    Task<DistributionCursor> GetOrAddCursorAsync(Cnpj cnpj, DocumentSource source, CancellationToken cancellationToken);

    /// <summary>
    /// Saves the new cursor state and the documents received with it in one transaction: either both are stored or
    /// neither is. Documents whose NSU is already stored are skipped.
    /// </summary>
    /// <param name="cursor">A cursor returned by this same instance.</param>
    /// <exception cref="Exception">
    /// Nothing was stored (including when another process changed the cursor in the meantime). The cursor object no
    /// longer matches the database: discard it and call <see cref="GetOrAddCursorAsync"/> again.
    /// </exception>
    Task SaveAsync(
        DistributionCursor cursor,
        IReadOnlyCollection<DistributedDocument> documents,
        DateTimeOffset receivedAt,
        CancellationToken cancellationToken);
}

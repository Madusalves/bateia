using Bateia.Core.Distribution;
using Bateia.Core.Documents;
using Microsoft.EntityFrameworkCore;

namespace Bateia.Infra.Persistence;

public sealed class CaptureStore(BateiaDbContext db) : ICaptureStore
{
    public async Task<DistributionCursor> GetOrAddCursorAsync(Cnpj cnpj, DocumentSource source, CancellationToken cancellationToken)
    {
        var cursor = await db.Cursors.FindAsync([cnpj, source], cancellationToken);
        if (cursor is not null)
        {
            return cursor;
        }

        cursor = new DistributionCursor(cnpj, source);
        db.Cursors.Add(cursor);
        await DiscardOnFailureAsync(() => db.SaveChangesAsync(cancellationToken));
        return cursor;
    }

    public async Task SaveAsync(
        DistributionCursor cursor,
        IReadOnlyCollection<DistributedDocument> documents,
        DateTimeOffset receivedAt,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cursor);
        ArgumentNullException.ThrowIfNull(documents);

        var entry = db.Entry(cursor);
        if (entry.State == EntityState.Detached)
        {
            throw new InvalidOperationException("The cursor was not loaded by this store, or a previous save failed. Load it again.");
        }

        await DiscardOnFailureAsync(async () =>
        {
            var newDocuments = await ExceptStoredAsync(cursor, documents, cancellationToken);
            db.RawDocuments.AddRange(newDocuments.Select(document => new RawDocument
            {
                Cnpj = cursor.Cnpj,
                Source = cursor.Source,
                Nsu = document.Nsu,
                Schema = document.Schema,
                Xml = document.Xml,
                ReceivedAt = receivedAt,
            }));

            var version = entry.Property<long>(BateiaDbContext.CursorVersion);
            version.CurrentValue++;

            // A single SaveChanges is a single transaction: documents, NSU and gaps are committed together or not at all.
            await db.SaveChangesAsync(cancellationToken);
        });
    }

    private async Task<IEnumerable<DistributedDocument>> ExceptStoredAsync(
        DistributionCursor cursor,
        IReadOnlyCollection<DistributedDocument> documents,
        CancellationToken cancellationToken)
    {
        if (documents.Count == 0)
        {
            return [];
        }

        var nsus = documents.Select(document => document.Nsu).ToList();
        var stored = await db.RawDocuments
            .Where(d => d.Cnpj == cursor.Cnpj && d.Source == cursor.Source && nsus.Contains(d.Nsu))
            .Select(d => d.Nsu)
            .ToListAsync(cancellationToken);

        return documents.DistinctBy(document => document.Nsu).ExceptBy(stored, document => document.Nsu);
    }

    /// <summary>
    /// On any failure, forgets the unsaved state. Otherwise the advanced cursor would stay in this context and the next
    /// save could store the new NSU without its documents.
    /// </summary>
    private async Task DiscardOnFailureAsync(Func<Task> save)
    {
        try
        {
            await save();
        }
        catch
        {
            db.ChangeTracker.Clear();
            throw;
        }
    }
}

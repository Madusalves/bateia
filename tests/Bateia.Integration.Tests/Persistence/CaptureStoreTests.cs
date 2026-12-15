using Bateia.Core.Distribution;
using Bateia.Core.Documents;
using Bateia.Infra.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Bateia.Integration.Tests.Persistence;

public class CaptureStoreTests
{
    private const DocumentSource Source = DocumentSource.NFeNational;

    private static readonly DateTimeOffset Now = new(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(-3));
    private static readonly Cnpj TestCnpj = Cnpj.Parse("11222333000181"); // fictitious
    private static readonly CursorPolicy Policy = CursorPolicy.Default;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_migrations_match_the_model()
    {
        await using var database = await SqliteDatabase.CreateAsync(Token);
        await using var db = database.NewContext();

        db.Database.HasPendingModelChanges().Should().BeFalse("otherwise a migration is missing");
    }

    [Fact]
    public async Task A_new_cursor_is_stored_at_zero_and_found_again()
    {
        await using var database = await SqliteDatabase.CreateAsync(Token);

        await using (var db = database.NewContext())
        {
            await new CaptureStore(db).GetOrAddCursorAsync(TestCnpj, Source, Token);
        }

        await using var other = database.NewContext();
        var cursor = await new CaptureStore(other).GetOrAddCursorAsync(TestCnpj, Source, Token);

        cursor.Cnpj.Should().Be(TestCnpj);
        cursor.Source.Should().Be(Source);
        cursor.LastNsu.Should().Be(Nsu.Zero);
        cursor.PausedUntil.Should().BeNull();
        cursor.LastSuccessAt.Should().BeNull();
        (await other.Cursors.CountAsync(Token)).Should().Be(1);
    }

    [Fact]
    public async Task Saves_the_batch_and_the_cursor()
    {
        await using var database = await SqliteDatabase.CreateAsync(Token);

        await CaptureAsync(database, Found(1, 3, max: 3));

        await using var db = database.NewContext();
        var cursor = await db.Cursors.SingleAsync(Token);
        cursor.LastNsu.Should().Be(new Nsu(3));
        cursor.MaxNsu.Should().Be(new Nsu(3));
        cursor.LastSuccessAt.Should().Be(Now);
        cursor.PausedUntil.Should().Be(Now + Policy.CaughtUpPause);

        var documents = await db.RawDocuments.OrderBy(d => d.Nsu).ToListAsync(Token);
        documents.Select(d => d.Nsu.Value).Should().Equal(1, 2, 3);
        documents[0].Cnpj.Should().Be(TestCnpj);
        documents[0].Source.Should().Be(Source);
        documents[0].Schema.Should().Be("resNFe_v1.01.xsd");
        documents[0].Xml.Should().Be(Document(1).Xml);
        documents[0].ReceivedAt.Should().Be(Now);
    }

    [Fact]
    public async Task Alphanumeric_cnpjs_and_other_sources_have_their_own_cursor_and_nsu_sequence()
    {
        await using var database = await SqliteDatabase.CreateAsync(Token);
        var alphanumeric = Cnpj.FromBase("12ABC34501DE"); // fictitious

        await CaptureAsync(database, Found(1, 2, max: 2));
        await CaptureAsync(database, Found(1, 2, max: 2), alphanumeric);
        await CaptureAsync(database, Found(1, 2, max: 2), source: DocumentSource.CTeNational);

        await using var db = database.NewContext();
        (await db.Cursors.CountAsync(Token)).Should().Be(3);
        (await db.RawDocuments.CountAsync(Token)).Should().Be(6);
        (await db.RawDocuments.CountAsync(d => d.Cnpj == alphanumeric, Token)).Should().Be(2);
    }

    [Fact]
    public async Task Receiving_the_same_documents_again_does_not_duplicate_them()
    {
        await using var database = await SqliteDatabase.CreateAsync(Token);

        await CaptureAsync(database, Found(1, 3, max: 5));
        await CaptureAsync(database, Found(2, 5, max: 5));

        await using var db = database.NewContext();
        var nsus = await db.RawDocuments.OrderBy(d => d.Nsu).Select(d => d.Nsu).ToListAsync(Token);
        nsus.Select(nsu => nsu.Value).Should().Equal(1, 2, 3, 4, 5);
    }

    [Theory]
    [InlineData("BEFORE INSERT ON raw_documents WHEN NEW.nsu = 5")]
    [InlineData("BEFORE UPDATE ON cursors")]
    public async Task If_any_write_fails_neither_the_documents_nor_the_nsu_are_stored(string failingWrite)
    {
        await using var database = await SqliteDatabase.CreateAsync(Token);
        await CaptureAsync(database, Found(1, 3, max: 6));
        await database.ExecuteAsync($"CREATE TRIGGER fail {failingWrite} BEGIN SELECT RAISE(ABORT, 'simulated'); END", Token);

        var act = () => CaptureAsync(database, Found(4, 6, max: 6));

        await act.Should().ThrowAsync<DbUpdateException>();
        await using var db = database.NewContext();
        (await db.Cursors.SingleAsync(Token)).LastNsu.Should().Be(new Nsu(3));
        (await db.RawDocuments.CountAsync(Token)).Should().Be(3);
    }

    [Fact]
    public async Task After_a_failed_save_the_same_store_reloads_the_committed_state()
    {
        await using var database = await SqliteDatabase.CreateAsync(Token);
        await using var db = database.NewContext();
        var store = new CaptureStore(db);
        var cursor = await store.GetOrAddCursorAsync(TestCnpj, Source, Token);
        var result = Found(1, 3, max: 3);
        cursor.Apply(result, Now, Policy);

        // Cancelled before the first query: no write was even attempted, but the cursor in memory is already ahead.
        var save = () => store.SaveAsync(cursor, result.Documents, Now, new CancellationToken(canceled: true));
        await save.Should().ThrowAsync<OperationCanceledException>();

        var retryWithStaleCursor = () => store.SaveAsync(cursor, [], Now, Token);
        await retryWithStaleCursor.Should().ThrowAsync<InvalidOperationException>();
        (await store.GetOrAddCursorAsync(TestCnpj, Source, Token)).LastNsu.Should().Be(Nsu.Zero);
    }

    [Fact]
    public async Task A_gap_is_stored_with_the_cursor()
    {
        await using var database = await SqliteDatabase.CreateAsync(Token);
        await CaptureAsync(database, Found(1, 3, max: 6));

        await CaptureAsync(database, new DistributionResult(
            DistributionStatus.ConsumptionBlocked, 656, "test", new Nsu(6), new Nsu(6), Documents: []));

        await using var db = database.NewContext();
        var cursor = await db.Cursors.SingleAsync(Token);
        cursor.LastNsu.Should().Be(new Nsu(6));
        cursor.Gaps.Should().Equal(new NsuGap(new Nsu(4), new Nsu(6)));
    }

    [Fact]
    public async Task A_second_collector_on_the_same_cursor_cannot_overwrite_the_first()
    {
        await using var database = await SqliteDatabase.CreateAsync(Token);
        await CaptureAsync(database, Found(1, 3, max: 6));
        await using var db = database.NewContext();
        var store = new CaptureStore(db);
        var staleCursor = await store.GetOrAddCursorAsync(TestCnpj, Source, Token);

        // The other collector only changes the pause: the NSU alone would not reveal the conflict.
        await CaptureAsync(database, new DistributionResult(
            DistributionStatus.ConsumptionBlocked, 656, "test", Nsu.Zero, Nsu.Zero, Documents: []));
        var result = Found(4, 5, max: 6);
        staleCursor.Apply(result, Now, Policy);
        var act = () => store.SaveAsync(staleCursor, result.Documents, Now, Token);

        await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
        await using var check = database.NewContext();
        var cursor = await check.Cursors.SingleAsync(Token);
        cursor.LastNsu.Should().Be(new Nsu(3));
        cursor.PausedUntil.Should().Be(Now + Policy.ConsumptionBlockedPause);
        (await check.RawDocuments.CountAsync(Token)).Should().Be(3);
    }

    [Fact]
    public async Task Dates_can_be_compared_in_the_database()
    {
        await using var database = await SqliteDatabase.CreateAsync(Token);
        await CaptureAsync(database, Found(1, 3, max: 3));

        await using var db = database.NewContext();
        // Same instants written in another offset: the comparison must not depend on it.
        var before = (Now - TimeSpan.FromMinutes(1)).ToOffset(TimeSpan.FromHours(9));
        var after = (Now + TimeSpan.FromMinutes(1)).ToOffset(TimeSpan.FromHours(-11));

        (await db.Cursors.CountAsync(c => c.LastSuccessAt < before, Token)).Should().Be(0);
        (await db.Cursors.CountAsync(c => c.LastSuccessAt < after, Token)).Should().Be(1);
    }

    /// <summary>One capture step in its own context, as the collector will do it.</summary>
    private static async Task CaptureAsync(
        SqliteDatabase database,
        DistributionResult result,
        Cnpj? cnpj = null,
        DocumentSource source = Source)
    {
        await using var db = database.NewContext();
        var store = new CaptureStore(db);
        var cursor = await store.GetOrAddCursorAsync(cnpj ?? TestCnpj, source, Token);
        cursor.Apply(result, Now, Policy);
        await store.SaveAsync(cursor, result.Documents, Now, Token);
    }

    private static DistributionResult Found(int first, int last, long max) => new(
        DistributionStatus.DocumentsFound,
        StatusCode: 138,
        Message: "test",
        new Nsu(last),
        new Nsu(max),
        [.. Enumerable.Range(first, last - first + 1).Select(nsu => Document(nsu))]);

    private static DistributedDocument Document(long nsu) =>
        new(new Nsu(nsu), "resNFe_v1.01.xsd", $"<resNFe><xNome>Fornecedor Fictício {nsu}</xNome></resNFe>");
}

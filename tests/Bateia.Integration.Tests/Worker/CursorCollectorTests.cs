using Bateia.Core.Distribution;
using Bateia.Core.Documents;
using Bateia.Infra.Persistence;
using Bateia.Integration.Tests.Persistence;
using Bateia.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Bateia.Integration.Tests.Worker;

public sealed class CursorCollectorTests : IAsyncLifetime
{
    private static readonly Cnpj TestCnpj = Cnpj.Parse("11222333000181"); // fictitious
    private static readonly CaptureTarget Target = new(TestCnpj, FetchLargeGaps: false);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 15, 13, 0, 0, TimeSpan.Zero));
    private readonly ListLogger<CursorCollector> _logger = new();
    private readonly ScriptedClient _client = new();
    private SqliteDatabase _database = null!;
    private ServiceProvider _services = null!;
    private CursorCollector _collector = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await SqliteDatabase.CreateAsync(Token);
        _services = new ServiceCollection()
            .AddScoped(_ => _database.NewContext())
            .AddScoped<ICaptureStore, CaptureStore>()
            .BuildServiceProvider();
        _collector = NewCollector();
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task Follows_the_sequence_until_caught_up_and_then_waits_one_hour()
    {
        _client.Answer(Found(1, 50, max: 70));
        _client.Answer(Found(51, 70, max: 70));

        (await StepAsync()).Should().BeTrue("there is another batch");
        (await StepAsync()).Should().BeFalse("it caught up");
        _time.Advance(TimeSpan.FromMinutes(59));
        (await StepAsync()).Should().BeFalse();

        _client.Queries.Should().Equal("after 0", "after 50");
        (await CountDocumentsAsync()).Should().Be(70);

        _client.Answer(Result(DistributionStatus.NoDocuments, 137, last: 70, max: 70));
        _time.Advance(TimeSpan.FromMinutes(1));
        await StepAsync();
        _client.Queries.Should().HaveCount(3).And.EndWith("after 70");
    }

    [Fact]
    public async Task A_failed_call_pauses_and_then_repeats_the_same_nsu()
    {
        _client.Fail(new DistributionException("No answer.", new InvalidOperationException("secret detail")));

        (await StepAsync()).Should().BeFalse();
        (await StepAsync()).Should().BeFalse();
        _client.Queries.Should().Equal("after 0");

        _client.Answer(Found(1, 3, max: 3));
        _time.Advance(CursorPolicy.Default.FailurePause);
        await StepAsync();
        _client.Queries.Should().Equal("after 0", "after 0");
        _logger.Entries.Should().NotContain(entry => entry.Text.Contains("secret detail"));
    }

    [Fact]
    public async Task The_pause_survives_a_restart()
    {
        _client.Answer(Result(DistributionStatus.ConsumptionBlocked, 656, last: 0, max: 0));
        await StepAsync();

        _collector = NewCollector();
        _time.Advance(TimeSpan.FromMinutes(59));
        await StepAsync();

        _client.Queries.Should().HaveCount(1);
    }

    [Fact]
    public async Task If_the_answer_cannot_be_saved_it_does_not_keep_querying()
    {
        await _database.ExecuteAsync(
            "CREATE TRIGGER fail BEFORE UPDATE ON cursors BEGIN SELECT RAISE(ABORT, 'simulated'); END", Token);
        _client.Answer(Found(1, 3, max: 6));

        (await StepAsync()).Should().BeFalse();
        _time.Advance(TimeSpan.FromMinutes(59));
        (await StepAsync()).Should().BeFalse();

        _client.Queries.Should().HaveCount(1);
        _logger.Entries.Should().ContainSingle(entry => entry.Level == LogLevel.Error);
        (await CountDocumentsAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Stopping_during_a_call_still_saves_its_answer()
    {
        using var stopping = new CancellationTokenSource();
        _client.Answer(Found(1, 3, max: 6), whileQuerying: stopping.Cancel);

        await _collector.RunOnceAsync(_client, Target, stopping.Token);

        (await CountDocumentsAsync()).Should().Be(3);
        (await LoadCursorAsync()).LastNsu.Should().Be(new Nsu(3));
    }

    [Fact]
    public async Task Recovers_a_gap_one_document_at_a_time_after_the_block()
    {
        _client.Answer(Result(DistributionStatus.ConsumptionBlocked, 656, last: 2, max: 2));
        await StepAsync();
        _time.Advance(TimeSpan.FromHours(1));

        _client.Answer(Result(DistributionStatus.NoDocuments, 137, last: 2, max: 2));
        await StepAsync();
        _client.Answer(Found(2, 2, max: 2));
        await StepAsync();
        await StepAsync();
        _client.Queries.Should().Equal("after 0", "after 2", "one 2");

        _client.Answer(Result(DistributionStatus.NoDocuments, 137, last: 1, max: 2));
        _time.Advance(CursorPolicy.PointQueryInterval);
        await StepAsync();

        _client.Queries.Should().EndWith("one 1");
        (await LoadCursorAsync()).Gaps.Should().BeEmpty();
        (await CountDocumentsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task A_large_gap_waits_for_confirmation_and_is_reported_once()
    {
        _client.Answer(Result(DistributionStatus.ConsumptionBlocked, 656, last: 5000, max: 5000));
        await StepAsync();
        _time.Advance(TimeSpan.FromHours(1));
        _client.Answer(Result(DistributionStatus.NoDocuments, 137, last: 5000, max: 5000));
        await StepAsync();
        await StepAsync();

        _client.Queries.Should().NotContain(query => query.StartsWith("one"));
        _logger.Entries.Should().ContainSingle(entry => entry.Text.Contains("FetchLargeGaps"));

        _client.Answer(Found(5000, 5000, max: 5000));
        await _collector.RunOnceAsync(_client, Target with { FetchLargeGaps = true }, Token);
        _client.Queries.Should().EndWith("one 5000");
    }

    [Fact]
    public async Task Logs_have_neither_the_full_cnpj_nor_document_content()
    {
        _client.Answer(Found(1, 3, max: 6));
        _client.Answer(Result(DistributionStatus.Rejected, 593, last: 0, max: 0));
        await StepAsync();
        await StepAsync();

        _logger.Entries.Should().HaveCount(2);
        _logger.Entries.Should().OnlyContain(entry => entry.Text.Contains(TestCnpj.Masked));
        _logger.Entries.Should().NotContain(entry => entry.Text.Contains(TestCnpj.Value) || entry.Text.Contains("Fornecedor"));
    }

    private CursorCollector NewCollector() =>
        new(_services.GetRequiredService<IServiceScopeFactory>(), CursorPolicy.Default, _time, _logger);

    private Task<bool> StepAsync() => _collector.RunOnceAsync(_client, Target, Token);

    private async Task<int> CountDocumentsAsync()
    {
        await using var db = _database.NewContext();
        return await db.RawDocuments.CountAsync(Token);
    }

    private async Task<DistributionCursor> LoadCursorAsync()
    {
        await using var db = _database.NewContext();
        return await db.Cursors.SingleAsync(Token);
    }

    private static DistributionResult Found(int first, int last, long max) =>
        Result(DistributionStatus.DocumentsFound, 138, last, max) with
        {
            Documents =
            [
                .. Enumerable.Range(first, last - first + 1).Select(nsu =>
                    new DistributedDocument(new Nsu(nsu), "resNFe_v1.01.xsd", $"<resNFe><xNome>Fornecedor Fictício {nsu}</xNome></resNFe>")),
            ],
        };

    private static DistributionResult Result(DistributionStatus status, int code, long last, long max) =>
        new(status, code, "test", new Nsu(last), new Nsu(max), Documents: []);

    /// <summary>Gives the prepared answers in order. An unexpected query fails the test instead of being answered.</summary>
    private sealed class ScriptedClient : IDfeDistributionClient
    {
        private readonly Queue<Func<DistributionResult>> _answers = new();

        public List<string> Queries { get; } = [];

        public DocumentSource Source => DocumentSource.NFeNational;

        public void Answer(DistributionResult result, Action? whileQuerying = null) => _answers.Enqueue(() =>
        {
            whileQuerying?.Invoke();
            return result;
        });

        public void Fail(Exception exception) => _answers.Enqueue(() => throw exception);

        public Task<DistributionResult> FetchAfterAsync(Cnpj cnpj, Nsu lastNsu, CancellationToken cancellationToken) =>
            NextAsync($"after {lastNsu.Value}");

        public Task<DistributionResult> FetchOneAsync(Cnpj cnpj, Nsu nsu, CancellationToken cancellationToken) =>
            NextAsync($"one {nsu.Value}");

        private async Task<DistributionResult> NextAsync(string query)
        {
            Queries.Add(query);
            await Task.Yield();
            return _answers.Dequeue()();
        }
    }
}

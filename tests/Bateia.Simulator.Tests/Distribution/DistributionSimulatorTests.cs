using Bateia.Core.Distribution;
using Bateia.Simulator.Distribution;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Bateia.Simulator.Tests.Distribution;

// Rules from NT 2014.002 v1.40: batches of up to 50 (3.5), 1-hour wait after catching up and
// consumo indevido (3.11.4.1), point-query limit (3.11.4.2), validation codes (3.10).
public class DistributionSimulatorTests
{
    private const string TestCnpj = "11222333000181"; // fictitious

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 14, 13, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Distributes_in_ascending_batches_of_up_to_50_without_gaps()
    {
        var simulator = NewSimulator();

        var first = simulator.Handle(DistNsu(0));
        var second = simulator.Handle(DistNsu(50));
        var third = simulator.Handle(DistNsu(100));

        first.StatusCode.Should().Be(CStat.DocumentsFound);
        first.Documents.Should().HaveCount(50);
        second.Documents.Should().HaveCount(50);
        third.Documents.Should().HaveCount(20);

        var nsus = first.Documents.Concat(second.Documents).Concat(third.Documents).Select(d => d.Nsu.Value);
        nsus.Should().Equal(Enumerable.Range(1, 120).Select(i => (long)i));

        first.LastNsu.Should().Be(new Nsu(50));
        first.MaxNsu.Should().Be(new Nsu(120));
        third.LastNsu.Should().Be(third.MaxNsu);
    }

    [Fact]
    public void After_catching_up_a_query_within_one_hour_is_consumo_indevido()
    {
        var simulator = NewSimulator(documents: 10);
        simulator.Handle(DistNsu(0)).LastNsu.Should().Be(new Nsu(10));

        _time.Advance(TimeSpan.FromMinutes(59));
        var early = simulator.Handle(DistNsu(10));

        early.StatusCode.Should().Be(CStat.ConsumptionBlocked);
        early.Reason.Should().Be(CStat.ConsumptionAfterCaughtUp);
    }

    [Fact]
    public void After_waiting_one_hour_the_caught_up_client_gets_137()
    {
        var simulator = NewSimulator(documents: 10);
        simulator.Handle(DistNsu(0));

        _time.Advance(TimeSpan.FromHours(1));
        var response = simulator.Handle(DistNsu(10));

        response.StatusCode.Should().Be(CStat.NoDocuments);
        response.LastNsu.Should().Be(new Nsu(10));
        response.MaxNsu.Should().Be(new Nsu(10));
        response.Documents.Should().BeEmpty();
    }

    [Fact]
    public void A_query_during_the_block_restarts_the_hour()
    {
        var simulator = NewSimulator(documents: 10);
        simulator.Handle(DistNsu(0));
        _time.Advance(TimeSpan.FromMinutes(30));
        simulator.Handle(DistNsu(10)).StatusCode.Should().Be(CStat.ConsumptionBlocked); // blocked until +90min

        _time.Advance(TimeSpan.FromMinutes(59)); // +89min: still blocked, and the block restarts until +149min
        simulator.Handle(DistNsu(10)).StatusCode.Should().Be(CStat.ConsumptionBlocked);

        _time.Advance(TimeSpan.FromMinutes(59)); // +148min
        simulator.Handle(DistNsu(10)).StatusCode.Should().Be(CStat.ConsumptionBlocked);

        _time.Advance(TimeSpan.FromMinutes(60)); // one full hour after the last attempt
        simulator.Handle(DistNsu(10)).StatusCode.Should().Be(CStat.NoDocuments);
    }

    [Fact]
    public void Repeating_an_old_ultNSU_is_out_of_sequence_and_656_carries_the_last_ultNSU()
    {
        var simulator = NewSimulator();
        simulator.Handle(DistNsu(0)).LastNsu.Should().Be(new Nsu(50));

        // e.g. the client crashed before saving the batch and asks again from 0
        var repeated = simulator.Handle(DistNsu(0));

        repeated.StatusCode.Should().Be(CStat.ConsumptionBlocked);
        repeated.Reason.Should().Be(CStat.ConsumptionOutOfSequence);
        repeated.LastNsu.Should().Be(new Nsu(50));
        repeated.Documents.Should().BeEmpty();
    }

    [Fact]
    public void Sequence_enforcement_can_be_turned_off()
    {
        var simulator = NewSimulator(configure: o => o.EnforceSequence = false);
        simulator.Handle(DistNsu(0));

        var repeated = simulator.Handle(DistNsu(0));

        repeated.StatusCode.Should().Be(CStat.DocumentsFound);
        repeated.Documents[0].Nsu.Should().Be(new Nsu(1));
    }

    [Fact]
    public void Nsu_above_max_is_rejected_with_589()
    {
        var response = NewSimulator().Handle(DistNsu(121));

        response.StatusCode.Should().Be(CStat.NsuAboveMax);
    }

    [Theory]
    [InlineData("11222333000182", CStat.InvalidCnpj)]
    [InlineData("00000000000000", CStat.InvalidCnpj)]
    public void Invalid_cnpj_is_rejected(string cnpj, int expected)
    {
        var response = NewSimulator().Handle(new DistributionRequest("1.01", 2, cnpj, null, QueryKind.DistNsu, "0"));

        response.StatusCode.Should().Be(expected);
    }

    [Fact]
    public void Wrong_environment_and_unsupported_version_are_rejected()
    {
        var simulator = NewSimulator();

        simulator.Handle(new DistributionRequest("1.01", 1, TestCnpj, null, QueryKind.DistNsu, "0"))
            .StatusCode.Should().Be(CStat.WrongEnvironment);
        simulator.Handle(new DistributionRequest("9.99", 2, TestCnpj, null, QueryKind.DistNsu, "0"))
            .StatusCode.Should().Be(CStat.UnsupportedVersion);
    }

    [Fact]
    public void ConsNsu_returns_one_document_or_137()
    {
        var simulator = NewSimulator(documents: 10);

        var found = simulator.Handle(Point(QueryKind.ConsNsu, "7"));
        var missing = simulator.Handle(Point(QueryKind.ConsNsu, "0"));

        found.StatusCode.Should().Be(CStat.DocumentsFound);
        found.Documents.Should().ContainSingle().Which.Nsu.Should().Be(new Nsu(7));
        missing.StatusCode.Should().Be(CStat.NoDocuments);
    }

    [Fact]
    public void Point_queries_are_limited_per_hour_and_then_the_cnpj_is_blocked()
    {
        var simulator = NewSimulator(documents: 10);

        for (var i = 0; i < 20; i++)
        {
            simulator.Handle(Point(QueryKind.ConsNsu, "1")).StatusCode.Should().Be(CStat.DocumentsFound);
        }

        var exceeded = simulator.Handle(Point(QueryKind.ConsNsu, "1"));
        exceeded.StatusCode.Should().Be(CStat.ConsumptionBlocked);

        // The block applies to every query of that CNPJ, including distNSU.
        simulator.Handle(DistNsu(0)).StatusCode.Should().Be(CStat.ConsumptionBlocked);
    }

    [Fact]
    public void ConsChNFe_finds_a_note_rejects_unknown_keys_and_bad_check_digits()
    {
        var simulator = NewSimulator(documents: 10);
        var note = simulator.Handle(DistNsu(0)).Documents.First(d => d.IsNote);

        var found = simulator.Handle(Point(QueryKind.ConsChNFe, note.AccessKey.Value));
        var unknown = simulator.Handle(Point(QueryKind.ConsChNFe, "52060433009911002506550120000007800267301615"));
        var badDigit = simulator.Handle(Point(QueryKind.ConsChNFe, "52060433009911002506550120000007800267301614"));

        found.StatusCode.Should().Be(CStat.DocumentsFound);
        found.Documents.Should().ContainSingle().Which.Should().Be(note);
        unknown.StatusCode.Should().Be(CStat.KeyNotFound);
        badDigit.StatusCode.Should().Be(CStat.KeyCheckDigit);
    }

    [Fact]
    public void Each_cnpj_has_its_own_documents_and_state()
    {
        var simulator = NewSimulator(documents: 10);

        var a = simulator.Handle(DistNsu(0));
        var b = simulator.Handle(new DistributionRequest("1.01", 2, "12ABC34501DE35", null, QueryKind.DistNsu, "0"));

        b.StatusCode.Should().Be(CStat.DocumentsFound, "the first CNPJ being caught up must not affect another one");
        b.Documents.Select(d => d.AccessKey).Should().NotIntersectWith(a.Documents.Select(d => d.AccessKey));
    }

    private DistributionSimulator NewSimulator(int documents = 120, Action<SimulatorOptions>? configure = null)
    {
        var options = new SimulatorOptions { DocumentsPerCnpj = documents };
        configure?.Invoke(options);
        return new DistributionSimulator(Options.Create(options), _time);
    }

    private static DistributionRequest DistNsu(long lastNsu) =>
        new("1.35", 2, TestCnpj, null, QueryKind.DistNsu, lastNsu.ToString("D15", System.Globalization.CultureInfo.InvariantCulture));

    private static DistributionRequest Point(QueryKind kind, string value) =>
        new("1.35", 2, TestCnpj, null, kind, value);
}

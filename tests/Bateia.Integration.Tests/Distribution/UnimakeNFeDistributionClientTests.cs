using System.Security.Cryptography.X509Certificates;
using Bateia.Core.Distribution;
using Bateia.Core.Documents;
using Bateia.Infra.Distribution;
using Bateia.Simulator.Tests;
using Microsoft.Extensions.Options;

namespace Bateia.Integration.Tests.Distribution;

/// <summary>The real adapter and library over HTTP, against the simulator.</summary>
public class UnimakeNFeDistributionClientTests
{
    private static readonly Cnpj TestCnpj = Cnpj.Parse("11222333000181"); // fictitious

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reads_a_batch_with_the_raw_xml()
    {
        await using var simulator = await SimulatorHost.StartAsync();

        var result = await ClientFor(simulator.DistributionUrl).FetchAfterAsync(TestCnpj, Nsu.Zero, Token);

        result.Status.Should().Be(DistributionStatus.DocumentsFound);
        result.StatusCode.Should().Be(138);
        result.LastNsu.Should().Be(new Nsu(50));
        result.MaxNsu.Should().Be(new Nsu(120));
        result.Documents.Select(d => d.Nsu.Value).Should().Equal(Enumerable.Range(1, 50).Select(nsu => (long)nsu));
        result.Documents.Should().OnlyContain(d => d.Schema.StartsWith("res") && d.Xml.Contains("http://www.portalfiscal.inf.br/nfe"));
    }

    [Fact]
    public async Task Accepts_an_alphanumeric_cnpj()
    {
        await using var simulator = await SimulatorHost.StartAsync();

        var result = await ClientFor(simulator.DistributionUrl).FetchAfterAsync(Cnpj.FromBase("12ABC34501DE"), Nsu.Zero, Token);

        result.Status.Should().Be(DistributionStatus.DocumentsFound);
    }

    [Fact]
    public async Task Translates_no_documents()
    {
        await using var simulator = await SimulatorHost.StartAsync(o => o.DocumentsPerCnpj = 0);

        var result = await ClientFor(simulator.DistributionUrl).FetchAfterAsync(TestCnpj, Nsu.Zero, Token);

        result.Status.Should().Be(DistributionStatus.NoDocuments);
        result.Documents.Should().BeEmpty();
    }

    [Fact]
    public async Task An_out_of_sequence_query_is_blocked_and_brings_the_last_nsu_delivered()
    {
        await using var simulator = await SimulatorHost.StartAsync();
        var client = ClientFor(simulator.DistributionUrl);
        await client.FetchAfterAsync(TestCnpj, Nsu.Zero, Token);

        var result = await client.FetchAfterAsync(TestCnpj, Nsu.Zero, Token);

        result.Status.Should().Be(DistributionStatus.ConsumptionBlocked);
        result.LastNsu.Should().Be(new Nsu(50));
    }

    [Fact]
    public async Task Reads_one_document_by_nsu()
    {
        await using var simulator = await SimulatorHost.StartAsync();

        var result = await ClientFor(simulator.DistributionUrl).FetchOneAsync(TestCnpj, new Nsu(7), Token);

        result.Status.Should().Be(DistributionStatus.DocumentsFound);
        result.Documents.Should().ContainSingle().Which.Nsu.Should().Be(new Nsu(7));
    }

    [Fact]
    public async Task Other_codes_are_rejections()
    {
        await using var simulator = await SimulatorHost.StartAsync();

        var result = await ClientFor(simulator.DistributionUrl).FetchOneAsync(TestCnpj, new Nsu(999), Token);

        result.Status.Should().Be(DistributionStatus.Rejected);
        result.StatusCode.Should().Be(589);
    }

    [Fact]
    public async Task A_network_failure_becomes_an_exception_that_is_safe_to_log()
    {
        Uri url;
        await using (var simulator = await SimulatorHost.StartAsync())
        {
            url = simulator.DistributionUrl;
        }

        var act = () => ClientFor(url).FetchAfterAsync(TestCnpj, Nsu.Zero, Token);

        var exception = (await act.Should().ThrowAsync<DistributionException>()).Which;
        exception.Message.Should().Contain("ConnectionRefused").And.NotContain(TestCnpj.Value).And.NotContain("<");
    }

    [Fact]
    public async Task Outside_the_simulator_nothing_is_sent_without_a_certificate()
    {
        var client = new UnimakeNFeDistributionClient(Options.Create(new NFeDistributionOptions()), new CompaniesWithoutCertificate());

        var act = () => client.FetchAfterAsync(TestCnpj, Nsu.Zero, Token);

        (await act.Should().ThrowAsync<DistributionException>()).WithMessage(CompaniesWithoutCertificate.Message);
    }

    [Theory]
    [InlineData("SP", true)]
    [InlineData("DF", true)]
    [InlineData("AN", false)]
    [InlineData("XX", false)]
    [InlineData("sp", false)]
    [InlineData("35", false)]
    [InlineData(null, false)]
    public void Recognizes_the_states(string? state, bool expected)
    {
        UnimakeNFeDistributionClient.IsState(state).Should().Be(expected);
    }

    private static UnimakeNFeDistributionClient ClientFor(Uri simulatorUrl) =>
        new(Options.Create(new NFeDistributionOptions { SimulatorUrl = simulatorUrl }), new CompaniesWithoutCertificate());

    /// <summary>Also proves that the simulator path never asks for a certificate.</summary>
    private sealed class CompaniesWithoutCertificate : ICompanyDirectory
    {
        public const string Message = "no certificate in tests";

        public X509Certificate2 GetCertificate(Cnpj cnpj) => throw new DistributionException(Message);

        public string GetState(Cnpj cnpj) => "SP";
    }
}

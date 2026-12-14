using Unimake.Business.DFe.Servicos;
using Unimake.Business.DFe.Servicos.NFe;
using Unimake.Business.DFe.Xml.NFe;

namespace Bateia.Simulator.Tests.Distribution;

/// <summary>
/// The library the collector will use (Unimake.DFe, ADR 0001) must be able to talk to the simulator exactly as it
/// talks to the national environment. If an update of the library breaks this, these tests fail.
/// </summary>
public class UnimakeContractTests
{
    private const string TestCnpj = "11222333000181"; // fictitious

    [Fact]
    public async Task Unimake_reads_every_batch_until_caught_up()
    {
        await using var host = await SimulatorHost.StartAsync();
        var lastNsu = "000000000000000";
        var received = new List<DocZip>();
        var summaries = 0;
        var events = 0;

        for (var call = 0; call < 10; call++)
        {
            var service = await CallAsync(host, lastNsu);
            var result = service.Result;

            result.CStat.Should().Be(138);
            received.AddRange(result.LoteDistDFeInt.DocZip);
            summaries += service.ResNFes.Count;
            events += service.ResEventos.Count;
            lastNsu = result.UltNSU;

            if (long.Parse(result.UltNSU, System.Globalization.CultureInfo.InvariantCulture) >= long.Parse(result.MaxNSU, System.Globalization.CultureInfo.InvariantCulture))
            {
                break;
            }
        }

        received.Select(d => long.Parse(d.NSU, System.Globalization.CultureInfo.InvariantCulture))
            .Should().Equal(Enumerable.Range(1, 120).Select(i => (long)i));

        // Unimake deserializes our summaries into its typed lists: the layout matches what it expects.
        (summaries + events).Should().Be(120);
        summaries.Should().BePositive();
        events.Should().BePositive();
    }

    [Fact]
    public async Task Unimake_receives_the_consumo_indevido_rejection()
    {
        await using var host = await SimulatorHost.StartAsync(o => o.DocumentsPerCnpj = 10);

        (await CallAsync(host, "000000000000000")).Result.CStat.Should().Be(138);
        var tooSoon = (await CallAsync(host, "000000000000010")).Result;

        tooSoon.CStat.Should().Be(656);
        tooSoon.UltNSU.Should().Be("000000000000010");
    }

    // Unimake's API is synchronous (see ADR 0001), so it runs off the test thread.
    private static Task<DistribuicaoDFe> CallAsync(SimulatorHost host, string lastNsu)
    {
        return Task.Run(Call, TestContext.Current.CancellationToken);

        DistribuicaoDFe Call()
        {
            var configuration = new Configuracao { TipoDFe = TipoDFe.NFe };
            var request = new DistDFeInt
            {
                Versao = "1.35",
                TpAmb = TipoAmbiente.Homologacao,
                CNPJ = TestCnpj,
                CUFAutor = UFBrasil.SP,
                DistNSU = new DistNSU { UltNSU = lastNsu },
            };

            var service = new DistribuicaoDFe(request, configuration);

            // Must come after the constructor, which loads the real endpoints (ADR 0001).
            configuration.WebEnderecoHomologacao = host.DistributionUrl.ToString();
            configuration.UsaCertificadoDigital = false;

            service.Executar();
            return service;
        }
    }
}

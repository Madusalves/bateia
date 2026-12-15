using System.Net;
using System.Net.Sockets;
using Bateia.Core.Distribution;
using Bateia.Core.Documents;
using Microsoft.Extensions.Options;
using Unimake.Business.DFe.Servicos;
using Unimake.Business.DFe.Servicos.NFe;
using Unimake.Business.DFe.Xml.NFe;

namespace Bateia.Infra.Distribution;

/// <summary>NFeDistribuicaoDFe through Unimake.DFe. The reasons behind the odd parts are in docs/adr/0001.</summary>
public sealed class UnimakeNFeDistributionClient(
    IOptions<NFeDistributionOptions> options,
    ICompanyDirectory companies) : IDfeDistributionClient
{
    private const string LayoutVersion = "1.35";

    private readonly NFeDistributionOptions _options = options.Value;

    public DocumentSource Source => DocumentSource.NFeNational;

    public Task<DistributionResult> FetchAfterAsync(Cnpj cnpj, Nsu lastNsu, CancellationToken cancellationToken) =>
        QueryAsync(cnpj, request => request.DistNSU = new DistNSU { UltNSU = lastNsu.ToString() }, cancellationToken);

    public Task<DistributionResult> FetchOneAsync(Cnpj cnpj, Nsu nsu, CancellationToken cancellationToken) =>
        QueryAsync(cnpj, request => request.ConsNSU = new ConsNSU { NSU = nsu.ToString() }, cancellationToken);

    /// <summary>True for the two-letter code of one of the 26 states or the Federal District.</summary>
    public static bool IsState(string? state) =>
        state is { Length: 2 } && state.All(char.IsAsciiLetterUpper) &&
        // The library's enum also has virtual authorizers (SVC, AN...), outside the IBGE codes of the states.
        Enum.TryParse<UFBrasil>(state, out var code) && (int)code is >= 11 and <= 53;

    private static UFBrasil ParseState(string state) => IsState(state)
        ? Enum.Parse<UFBrasil>(state)
        : throw new DistributionException("The state (UF) configured for the CNPJ is not valid.");

    private async Task<DistributionResult> QueryAsync(Cnpj cnpj, Action<DistDFeInt> setQuery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cnpj);

        // The library is synchronous: run it off the caller's thread. The token only prevents the start (see the interface).
        return await Task.Run(() => Query(cnpj, setQuery), cancellationToken);
    }

    private DistributionResult Query(Cnpj cnpj, Action<DistDFeInt> setQuery)
    {
        var certificate = _options.UsesSimulator ? null : companies.GetCertificate(cnpj);
        var state = ParseState(companies.GetState(cnpj));

        try
        {
            var request = new DistDFeInt
            {
                Versao = LayoutVersion,
                TpAmb = _options.Environment == NFeEnvironment.Production ? TipoAmbiente.Producao : TipoAmbiente.Homologacao,
                // Optional in the technical note's table, but required by the 1.35 schema.
                CUFAutor = state,
                CNPJ = cnpj.Value,
            };
            setQuery(request);

            var configuration = new Configuracao
            {
                TipoDFe = TipoDFe.NFe,
                CertificadoDigital = certificate,
                TimeOutWebServiceConnect = (int)_options.Timeout.TotalMilliseconds,
            };
            var service = new DistribuicaoDFe(request, configuration);

            if (_options.SimulatorUrl is { } simulatorUrl)
            {
                // Must come after the constructor, which loads the real endpoints.
                configuration.WebEnderecoHomologacao = simulatorUrl.ToString();
                configuration.UsaCertificadoDigital = false;
            }

            service.Executar();
            return Translate(service.Result);
        }
        catch (Exception exception) when (exception is not DistributionException)
        {
            throw new DistributionException($"No answer from the NF-e distribution service: {Describe(exception)}.", exception);
        }
    }

    private static DistributionResult Translate(RetDistDFeInt? answer)
    {
        if (answer is null || answer.CStat == 0)
        {
            throw new DistributionException("The NF-e distribution service answered without a status code.");
        }

        var status = answer.CStat switch
        {
            138 => DistributionStatus.DocumentsFound,
            137 => DistributionStatus.NoDocuments,
            656 => DistributionStatus.ConsumptionBlocked,
            _ => DistributionStatus.Rejected,
        };

        // The raw XML, not the library's typed lists: those silently drop documents they fail to parse.
        var documents = (answer.LoteDistDFeInt?.DocZip ?? [])
            .Select(document => string.IsNullOrWhiteSpace(document.ConteudoXML)
                ? throw new DistributionException($"The document with NSU {document.NSU} came empty.")
                : new DistributedDocument(Nsu.Parse(document.NSU), document.Schema, document.ConteudoXML))
            .ToList();

        if (status == DistributionStatus.DocumentsFound && documents.Count == 0)
        {
            throw new DistributionException("The NF-e distribution service announced documents but sent none.");
        }

        return new DistributionResult(
            status,
            answer.CStat,
            answer.XMotivo ?? string.Empty,
            ParseOptional(answer.UltNSU),
            ParseOptional(answer.MaxNSU),
            documents);
    }

    /// <summary>ultNSU and maxNSU are optional in the answer: most rejections do not carry them.</summary>
    private static Nsu ParseOptional(string? nsu) => string.IsNullOrWhiteSpace(nsu) ? Nsu.Zero : Nsu.Parse(nsu);

    /// <summary>The library's messages may quote the request or the response, so only types and network codes are exposed.</summary>
    private static string Describe(Exception exception)
    {
        var parts = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            parts.Add(current switch
            {
                WebException web => $"{nameof(WebException)} {web.Status}",
                SocketException socket => $"{nameof(SocketException)} {socket.SocketErrorCode}",
                _ => current.GetType().Name,
            });
        }

        return string.Join(" > ", parts);
    }
}

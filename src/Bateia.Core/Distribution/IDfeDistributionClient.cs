using Bateia.Core.Documents;

namespace Bateia.Core.Distribution;

/// <summary>
/// Talks to one distribution service (NFeDistribuicaoDFe, ADN...). Implementations live in Infra and hide the
/// library (Unimake.DFe) and the transport (SOAP/REST + mTLS), so they can be swapped without touching the domain.
/// </summary>
public interface IDfeDistributionClient
{
    DocumentSource Source { get; }

    /// <summary>Asks for the documents after <paramref name="lastNsu"/>. One call, no retries: pacing is the caller's job.</summary>
    /// <exception cref="Exception">Network or timeout failures surface as exceptions; rejections come back as a result.</exception>
    Task<DistributionResult> FetchAfterAsync(Cnpj cnpj, Nsu lastNsu, CancellationToken cancellationToken);
}

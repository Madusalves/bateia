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
    /// <param name="cancellationToken">
    /// Only prevents the call from starting. Once the request is sent the answer must be awaited, because the authority
    /// already counts those documents as delivered.
    /// </param>
    /// <exception cref="DistributionException">There was no usable answer. Rejections come back as a result.</exception>
    Task<DistributionResult> FetchAfterAsync(Cnpj cnpj, Nsu lastNsu, CancellationToken cancellationToken);

    /// <summary>Asks for the single document with this NSU (consNSU), to close a gap. Same rules as <see cref="FetchAfterAsync"/>.</summary>
    /// <exception cref="DistributionException">There was no usable answer. Rejections come back as a result.</exception>
    Task<DistributionResult> FetchOneAsync(Cnpj cnpj, Nsu nsu, CancellationToken cancellationToken);
}

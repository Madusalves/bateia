using Bateia.Core.Distribution;
using Bateia.Core.Documents;

namespace Bateia.Infra.Persistence;

/// <summary>
/// A document exactly as the authority delivered it. Written once by the capture and never changed;
/// parsing and deduplication by access key read from here later.
/// </summary>
public sealed class RawDocument
{
    public long Id { get; init; }

    public required Cnpj Cnpj { get; init; }

    public required DocumentSource Source { get; init; }

    public required Nsu Nsu { get; init; }

    /// <summary>Schema name reported by the authority, e.g. resNFe_v1.01.xsd. Tells the parser what the XML is.</summary>
    public required string Schema { get; init; }

    /// <summary>Contains personal data (LGPD): never log it.</summary>
    public required string Xml { get; init; }

    public required DateTimeOffset ReceivedAt { get; init; }
}

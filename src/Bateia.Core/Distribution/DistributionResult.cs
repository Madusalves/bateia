namespace Bateia.Core.Distribution;

/// <summary>
/// What a distribution call means for the cursor. The client in Infra translates the tax authority's
/// status codes (cStat) into this; the domain never deals with raw codes.
/// </summary>
public enum DistributionStatus
{
    /// <summary>Documents were returned (NF-e: cStat 138).</summary>
    DocumentsFound = 1,

    /// <summary>No documents after the given NSU (NF-e: cStat 137).</summary>
    NoDocuments = 2,

    /// <summary>The authority flagged excessive querying (NF-e: cStat 656, "consumo indevido").</summary>
    ConsumptionBlocked = 3,

    /// <summary>Any other rejection: wrong CNPJ for the certificate, invalid NSU, service unavailable...</summary>
    Rejected = 4,
}

/// <summary>One document as received: its NSU, the schema name the authority reported, and the decompressed XML.</summary>
public sealed record DistributedDocument(Nsu Nsu, string Schema, string Xml);

/// <summary>Result of one distribution call, already decoded (docZip unzipped).</summary>
/// <param name="StatusCode">The original cStat, kept for logs and diagnostics.</param>
/// <param name="LastNsu">ultNSU: the last NSU covered by this response.</param>
/// <param name="MaxNsu">maxNSU: the highest NSU that exists for this CNPJ.</param>
public sealed record DistributionResult(
    DistributionStatus Status,
    int StatusCode,
    string Message,
    Nsu LastNsu,
    Nsu MaxNsu,
    IReadOnlyList<DistributedDocument> Documents);

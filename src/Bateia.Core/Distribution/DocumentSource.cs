namespace Bateia.Core.Distribution;

/// <summary>Where documents are captured from. There is one cursor per (CNPJ, source).</summary>
public enum DocumentSource
{
    /// <summary>NF-e from the Ambiente Nacional (NFeDistribuicaoDFe).</summary>
    NFeNational = 1,

    /// <summary>CT-e from the Ambiente Nacional (CTeDistribuicaoDFe).</summary>
    CTeNational = 2,

    /// <summary>NFS-e from the Ambiente de Dados Nacional (ADN).</summary>
    NFSeNational = 3,
}

public static class DocumentSourceExtensions
{
    /// <summary>Stable code used in storage and configuration.</summary>
    public static string ToCode(this DocumentSource source) => source switch
    {
        DocumentSource.NFeNational => "NFe-AN",
        DocumentSource.CTeNational => "CTe-AN",
        DocumentSource.NFSeNational => "NFSe-ADN",
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, "Unknown document source."),
    };

    /// <summary>Inverse of <see cref="ToCode"/>.</summary>
    public static DocumentSource FromCode(string code) => code switch
    {
        "NFe-AN" => DocumentSource.NFeNational,
        "CTe-AN" => DocumentSource.CTeNational,
        "NFSe-ADN" => DocumentSource.NFSeNational,
        _ => throw new FormatException($"Unknown document source code: '{code}'."),
    };
}

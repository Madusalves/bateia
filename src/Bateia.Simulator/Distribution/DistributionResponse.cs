using System.Xml.Linq;
using Bateia.Core.Distribution;
using Bateia.Simulator.Data;

namespace Bateia.Simulator.Distribution;

/// <summary>Result codes (cStat) and messages from NT 2014.002 v1.40, section 4. Messages without accents, as the note recommends.</summary>
public static class CStat
{
    public const int DocumentsFound = 138;
    public const int NoDocuments = 137;
    public const int MessageTooLarge = 214;
    public const int SchemaFailure = 215;
    public const int KeyNotFound = 217;
    public const int KeyCheckDigit = 236;
    public const int UnsupportedVersion = 239;
    public const int WrongEnvironment = 252;
    public const int InvalidCnpj = 489;
    public const int NsuAboveMax = 589;
    public const int ConsumptionBlocked = 656;
    public const int Uncatalogued = 999;

    public const string ConsumptionAfterCaughtUp =
        "Rejeicao: Consumo Indevido. Deve ser aguardado 1 hora para efetuar nova solicitacao caso nao existam mais documentos a serem pesquisados. Tente apos 1 hora";

    public const string ConsumptionOutOfSequence =
        "Rejeicao: Consumo Indevido. Deve ser utilizado o ultNSU nas solicitacoes subsequentes. Tente apos 1 hora";

    public const string ConsumptionBlockedRetry =
        "Rejeicao: Consumo Indevido. CNPJ bloqueado; a contagem de 1 hora foi reiniciada. Tente apos 1 hora";
}

/// <summary>A retDistDFeInt answer.</summary>
public sealed record DistributionResponse(
    string Version,
    int Environment,
    int StatusCode,
    string Reason,
    DateTimeOffset RespondedAt,
    Nsu? LastNsu,
    Nsu? MaxNsu,
    IReadOnlyList<SimulatedDocument> Documents)
{
    public const string AppVersion = "BATEIA-SIM-1.0";

    private static readonly XNamespace Nfe = DistributionRequest.Nfe;

    /// <summary>Builds retDistDFeInt with the elements in layout order (B01..B13).</summary>
    public XElement ToXml()
    {
        var root = new XElement(Nfe + "retDistDFeInt",
            new XAttribute("versao", Version),
            new XElement(Nfe + "tpAmb", Environment),
            new XElement(Nfe + "verAplic", AppVersion),
            new XElement(Nfe + "cStat", StatusCode),
            new XElement(Nfe + "xMotivo", Reason),
            new XElement(Nfe + "dhResp", FictitiousDataset.FormatDate(RespondedAt)));

        if (LastNsu is { } last)
        {
            root.Add(new XElement(Nfe + "ultNSU", last.ToString()));
        }

        if (MaxNsu is { } max)
        {
            root.Add(new XElement(Nfe + "maxNSU", max.ToString()));
        }

        if (Documents.Count > 0)
        {
            root.Add(new XElement(Nfe + "loteDistDFeInt",
                Documents.Select(d => new XElement(Nfe + "docZip",
                    new XAttribute("NSU", d.Nsu.ToString()),
                    new XAttribute("schema", d.Schema),
                    d.DocZip))));
        }

        return root;
    }
}

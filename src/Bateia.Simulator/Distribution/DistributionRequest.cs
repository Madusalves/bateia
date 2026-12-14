using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Xml.Linq;

namespace Bateia.Simulator.Distribution;

public enum QueryKind
{
    /// <summary>distNSU: documents after the given NSU.</summary>
    DistNsu,

    /// <summary>consNSU: one document by NSU (to close a gap).</summary>
    ConsNsu,

    /// <summary>consChNFe: one NF-e by access key.</summary>
    ConsChNFe,
}

/// <summary>The distDFeInt request, already checked against the layout (the "schema" level, cStat 215).</summary>
/// <param name="Value">ultNSU, NSU or chNFe, depending on <paramref name="Kind"/>.</param>
public sealed record DistributionRequest(string Version, int Environment, string? Cnpj, string? Cpf, QueryKind Kind, string Value)
{
    public static readonly XNamespace Nfe = "http://www.portalfiscal.inf.br/nfe";

    /// <summary>Reads distDFeInt. On failure, <paramref name="error"/> explains which part of the layout is wrong.</summary>
    public static bool TryParse(XElement? distDFeInt, [NotNullWhen(true)] out DistributionRequest? request, [NotNullWhen(false)] out string? error)
    {
        request = null;

        if (distDFeInt is null || distDFeInt.Name != Nfe + "distDFeInt")
        {
            error = "distDFeInt not found";
            return false;
        }

        var version = (string?)distDFeInt.Attribute("versao");
        if (string.IsNullOrWhiteSpace(version))
        {
            error = "versao is required";
            return false;
        }

        if (!int.TryParse(Text(distDFeInt, "tpAmb"), NumberStyles.None, CultureInfo.InvariantCulture, out var environment))
        {
            error = "tpAmb is required";
            return false;
        }

        var cnpj = Text(distDFeInt, "CNPJ");
        var cpf = Text(distDFeInt, "CPF");
        if ((cnpj is null) == (cpf is null))
        {
            error = "exactly one of CNPJ or CPF is required";
            return false;
        }

        if (cnpj is not null && (cnpj.Length != 14 || !cnpj.All(c => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c))))
        {
            error = "CNPJ must have 14 characters [0-9A-Z]";
            return false;
        }

        var query = ReadQuery(distDFeInt);
        if (query is null)
        {
            error = "exactly one of distNSU/ultNSU, consNSU/NSU or consChNFe/chNFe is required";
            return false;
        }

        var (kind, value) = query.Value;
        var valid = kind == QueryKind.ConsChNFe
            ? value.Length == 44
            : value.Length is >= 1 and <= 15 && value.All(char.IsAsciiDigit);

        if (!valid)
        {
            error = kind == QueryKind.ConsChNFe ? "chNFe must have 44 characters" : "NSU must have 1 to 15 digits";
            return false;
        }

        request = new DistributionRequest(version, environment, cnpj, cpf, kind, value);
        error = null;
        return true;
    }

    private static (QueryKind Kind, string Value)? ReadQuery(XElement root)
    {
        var groups = new (string Group, string Field, QueryKind Kind)[]
        {
            ("distNSU", "ultNSU", QueryKind.DistNsu),
            ("consNSU", "NSU", QueryKind.ConsNsu),
            ("consChNFe", "chNFe", QueryKind.ConsChNFe),
        };

        var found = groups
            .Select(g => (g.Kind, Value: root.Element(Nfe + g.Group)?.Element(Nfe + g.Field)?.Value.Trim()))
            .Where(g => g.Value is not null)
            .ToList();

        return found.Count == 1 ? (found[0].Kind, found[0].Value!) : null;
    }

    private static string? Text(XElement root, string name) => root.Element(Nfe + name)?.Value.Trim();
}

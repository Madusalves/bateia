using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Bateia.Core.Documents;

/// <summary>
/// The 44-character access key (chave de acesso) that identifies an NF-e/CT-e. It is the deduplication key.
/// </summary>
/// <remarks>
/// Layout: cUF(2) AAMM(4) issuer CNPJ/CPF(14) mod(2) serie(3) nNF(9) tpEmis(1) cNF(8) cDV(1).
/// The issuer block may contain letters (alphanumeric CNPJ); every other position is numeric.
/// When the issuer is a person, the block holds "000" followed by the 11-digit CPF.
/// </remarks>
public sealed record AccessKey
{
    public const int Length = 44;

    private AccessKey(string value) => Value = value;

    public string Value { get; }

    public int UfCode => ParseInt(0, 2);
    public int Year => 2000 + ParseInt(2, 2);
    public int Month => ParseInt(4, 2);
    public string IssuerDocument => Value[6..20];
    public int Model => ParseInt(20, 2);
    public int Series => ParseInt(22, 3);
    public long Number => long.Parse(Value.AsSpan(25, 9), CultureInfo.InvariantCulture);
    public int EmissionType => ParseInt(34, 1);
    public int NumericCode => ParseInt(35, 8);
    public int CheckDigit => ParseInt(43, 1);

    public override string ToString() => Value;

    public static AccessKey Parse(string input) =>
        TryParse(input, out var key) ? key : throw new FormatException("Invalid access key.");

    public static bool TryParse([NotNullWhen(true)] string? input, [NotNullWhen(true)] out AccessKey? key)
    {
        key = null;

        if (input is null || input.Length != Length)
        {
            return false;
        }

        for (var i = 0; i < Length; i++)
        {
            var isIssuerBlock = i is >= 6 and < 20;
            var valid = isIssuerBlock ? Mod11.IsAlphanumericUpper(input[i]) : char.IsAsciiDigit(input[i]);
            if (!valid)
            {
                return false;
            }
        }

        if (input[^1] - '0' != Mod11.CheckDigit(input.AsSpan(0, Length - 1)))
        {
            return false;
        }

        key = new AccessKey(input);
        return true;
    }

    /// <summary>Builds a key from its parts, computing the check digit.</summary>
    /// <param name="issuerDocument">14 characters: the issuer CNPJ, or "000" + CPF.</param>
    public static AccessKey Create(
        int ufCode,
        int year,
        int month,
        string issuerDocument,
        int model,
        int series,
        long number,
        int emissionType,
        int numericCode)
    {
        ArgumentNullException.ThrowIfNull(issuerDocument);
        ArgumentOutOfRangeException.ThrowIfLessThan(ufCode, 11);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ufCode, 99);
        ArgumentOutOfRangeException.ThrowIfLessThan(year, 2000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(year, 2099);
        ArgumentOutOfRangeException.ThrowIfLessThan(month, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(month, 12);
        ArgumentOutOfRangeException.ThrowIfNegative(model);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(model, 99);
        ArgumentOutOfRangeException.ThrowIfNegative(series);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(series, 999);
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(number, 999_999_999);
        ArgumentOutOfRangeException.ThrowIfNegative(emissionType);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(emissionType, 9);
        ArgumentOutOfRangeException.ThrowIfNegative(numericCode);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(numericCode, 99_999_999);

        if (issuerDocument.Length != 14 || !issuerDocument.All(Mod11.IsAlphanumericUpper))
        {
            throw new FormatException("The issuer document must have 14 characters [0-9A-Z].");
        }

        var withoutDigit = string.Create(
            CultureInfo.InvariantCulture,
            $"{ufCode:D2}{year % 100:D2}{month:D2}{issuerDocument}{model:D2}{series:D3}{number:D9}{emissionType:D1}{numericCode:D8}");

        return Parse(withoutDigit + Mod11.CheckDigit(withoutDigit).ToString(CultureInfo.InvariantCulture));
    }

    private int ParseInt(int start, int length) =>
        int.Parse(Value.AsSpan(start, length), CultureInfo.InvariantCulture);
}

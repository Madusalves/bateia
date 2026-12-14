using System.Diagnostics.CodeAnalysis;

namespace Bateia.Core.Documents;

/// <summary>
/// A validated CNPJ, numeric or alphanumeric (NT Conjunta 2025.001): 12 characters [0-9A-Z] followed by 2 numeric check digits.
/// </summary>
/// <remarks>
/// <see cref="ToString"/> returns the masked form on purpose, so that interpolating a CNPJ into a log message never
/// writes the full number. Use <see cref="Value"/> or <see cref="Formatted"/> when the full number is really needed.
/// </remarks>
public sealed record Cnpj
{
    public const int Length = 14;
    private const int BaseLength = 12;

    private Cnpj(string value) => Value = value;

    /// <summary>The 14 characters without punctuation, letters in upper case.</summary>
    public string Value { get; }

    /// <summary>The first 8 characters. One A1 certificate queries every CNPJ with the same root (head office and branches).</summary>
    public string Root => Value[..8];

    /// <summary>Full number with punctuation, e.g. 11.222.333/0001-81.</summary>
    public string Formatted => $"{Value[..2]}.{Value[2..5]}.{Value[5..8]}/{Value[8..12]}-{Value[12..]}";

    /// <summary>Safe for logs: keeps the first 2 characters and the branch number, e.g. 11.***.***/0001-**.</summary>
    public string Masked => $"{Value[..2]}.***.***/{Value[8..12]}-**";

    public override string ToString() => Masked;

    public static Cnpj Parse(string input) =>
        TryParse(input, out var cnpj) ? cnpj : throw new FormatException("Invalid CNPJ.");

    /// <summary>Accepts the number with or without punctuation; letters may be lower case.</summary>
    public static bool TryParse([NotNullWhen(true)] string? input, [NotNullWhen(true)] out Cnpj? cnpj)
    {
        cnpj = null;

        var normalized = Normalize(input);
        // Normalize already guarantees [0-9A-Z]; the check digits must be numeric.
        if (normalized is null || normalized.Length != Length)
        {
            return false;
        }

        if (!char.IsAsciiDigit(normalized[12]) || !char.IsAsciiDigit(normalized[13]))
        {
            return false;
        }

        // Repeated characters (00000000000000, 11111111111111...) pass the modulo 11 check but are not valid CNPJs.
        if (normalized.AsSpan().IndexOfAnyExcept(normalized[0]) < 0)
        {
            return false;
        }

        if (normalized[BaseLength..] != CheckDigits(normalized.AsSpan(0, BaseLength)))
        {
            return false;
        }

        cnpj = new Cnpj(normalized);
        return true;
    }

    /// <summary>Builds a CNPJ from its first 12 characters, computing the check digits.</summary>
    public static Cnpj FromBase(string base12)
    {
        ArgumentNullException.ThrowIfNull(base12);

        var normalized = Normalize(base12);
        if (normalized is null || normalized.Length != BaseLength)
        {
            throw new FormatException("A CNPJ base must have 12 characters [0-9A-Z].");
        }

        return Parse(normalized + CheckDigits(normalized));
    }

    private static string CheckDigits(ReadOnlySpan<char> base12)
    {
        Span<char> buffer = stackalloc char[BaseLength + 1];
        base12.CopyTo(buffer);

        var first = Mod11.CheckDigit(base12);
        buffer[BaseLength] = (char)('0' + first);
        var second = Mod11.CheckDigit(buffer);

        return string.Concat((char)('0' + first), (char)('0' + second));
    }

    /// <summary>Removes punctuation and spaces and upper-cases letters. Returns null if any other character is found.</summary>
    private static string? Normalize(string? input)
    {
        // A formatted CNPJ has 18 characters; anything much longer is not a CNPJ (and would be too big for stackalloc).
        if (string.IsNullOrWhiteSpace(input) || input.Length > 32)
        {
            return null;
        }

        Span<char> buffer = stackalloc char[input.Length];
        var length = 0;

        foreach (var c in input)
        {
            if (c is '.' or '/' or '-' || char.IsWhiteSpace(c))
            {
                continue;
            }

            var upper = char.ToUpperInvariant(c);
            if (!Mod11.IsAlphanumericUpper(upper))
            {
                return null;
            }

            buffer[length++] = upper;
        }

        return new string(buffer[..length]);
    }
}

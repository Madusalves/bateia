namespace Bateia.Core.Documents;

/// <summary>
/// Modulo 11 check digit shared by the CNPJ and the NF-e access key.
/// </summary>
/// <remarks>
/// Since the alphanumeric CNPJ (NT Conjunta 2025.001), each character is converted to its ASCII code minus 48:
/// '0'..'9' become 0..9 and 'A'..'Z' become 17..42. For numeric input this is the classic algorithm.
/// Weights 2..9 are applied from right to left, restarting after 9.
/// </remarks>
internal static class Mod11
{
    public static int CheckDigit(ReadOnlySpan<char> chars)
    {
        var sum = 0;
        var weight = 2;

        for (var i = chars.Length - 1; i >= 0; i--)
        {
            sum += (chars[i] - '0') * weight;
            weight = weight == 9 ? 2 : weight + 1;
        }

        var remainder = sum % 11;
        return remainder < 2 ? 0 : 11 - remainder;
    }

    public static bool IsAlphanumericUpper(char c) => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c);
}

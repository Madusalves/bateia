using System.Globalization;

namespace Bateia.Core.Distribution;

/// <summary>
/// Sequential number (Número Sequencial Único) the tax authority assigns to each document of interest to a CNPJ.
/// It is the capture cursor. On the wire it always has 15 digits, zero-padded.
/// </summary>
public readonly record struct Nsu : IComparable<Nsu>
{
    public const long MaxValue = 999_999_999_999_999;

    public static Nsu Zero => default;

    public Nsu(long value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxValue);
        Value = value;
    }

    public long Value { get; }

    /// <summary>Accepts 1 to 15 digits, with or without leading zeros.</summary>
    public static Nsu Parse(string input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.Length is 0 or > 15 || !input.All(char.IsAsciiDigit))
        {
            throw new FormatException("An NSU has 1 to 15 digits.");
        }

        return new Nsu(long.Parse(input, CultureInfo.InvariantCulture));
    }

    public static Nsu Max(Nsu a, Nsu b) => a >= b ? a : b;

    public int CompareTo(Nsu other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString("D15", CultureInfo.InvariantCulture);

    public static bool operator <(Nsu left, Nsu right) => left.Value < right.Value;
    public static bool operator >(Nsu left, Nsu right) => left.Value > right.Value;
    public static bool operator <=(Nsu left, Nsu right) => left.Value <= right.Value;
    public static bool operator >=(Nsu left, Nsu right) => left.Value >= right.Value;
}

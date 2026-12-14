using Bateia.Core.Documents;

namespace Bateia.Core.Tests.Fakes;

/// <summary>
/// Generates FICTITIOUS CNPJs with valid check digits, for tests only. They do not identify real companies.
/// Pass a seeded <see cref="Random"/> to get the same numbers on every run.
/// </summary>
public static class FakeCnpj
{
    private const string DigitChars = "0123456789";
    private const string AlphanumericChars = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    /// <summary>A head office (branch 0001) with a numeric CNPJ.</summary>
    public static Cnpj Numeric(Random random) => Create(random, DigitChars, branch: 1);

    /// <summary>A head office (branch 0001) with an alphanumeric root.</summary>
    public static Cnpj Alphanumeric(Random random) => Create(random, AlphanumericChars, branch: 1);

    /// <summary>Another establishment (branch) of the same company: same root, different order number.</summary>
    public static Cnpj BranchOf(Cnpj headOffice, int branch)
    {
        ArgumentNullException.ThrowIfNull(headOffice);
        ArgumentOutOfRangeException.ThrowIfLessThan(branch, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(branch, 9999);

        return Cnpj.FromBase($"{headOffice.Root}{branch:D4}");
    }

    private static Cnpj Create(Random random, string alphabet, int branch)
    {
        ArgumentNullException.ThrowIfNull(random);

        var root = new string(random.GetItems(alphabet.AsSpan(), 8));
        return Cnpj.FromBase($"{root}{branch:D4}");
    }
}

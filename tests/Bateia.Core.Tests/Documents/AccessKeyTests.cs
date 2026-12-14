using Bateia.Core.Documents;

namespace Bateia.Core.Tests.Documents;

public class AccessKeyTests
{
    // Example key from the public NF-e Manual de Orientação do Contribuinte.
    private const string ManualExample = "52060433009911002506550120000007800267301615";

    [Fact]
    public void Parse_reads_every_field_of_the_manual_example()
    {
        var key = AccessKey.Parse(ManualExample);

        key.UfCode.Should().Be(52);
        key.Year.Should().Be(2006);
        key.Month.Should().Be(4);
        key.IssuerDocument.Should().Be("33009911002506");
        key.Model.Should().Be(55);
        key.Series.Should().Be(12);
        key.Number.Should().Be(780);
        key.EmissionType.Should().Be(0);
        key.NumericCode.Should().Be(26730161);
        key.CheckDigit.Should().Be(5);
    }

    [Theory]
    [InlineData("52060433009911002506550120000007800267301614")] // wrong check digit
    [InlineData("5206043300991100250655012000000780026730161")] // 43 characters
    [InlineData("520604330099110025065501200000078002673016150")] // 45 characters
    [InlineData("A2060433009911002506550120000007800267301615")] // letter outside the issuer block
    [InlineData("52060433009911002506550120000007800267301A15")]
    [InlineData("520604330099110025o6550120000007800267301615")] // lower case in the issuer block
    [InlineData("")]
    [InlineData(null)]
    public void TryParse_rejects_invalid_keys(string? input)
    {
        AccessKey.TryParse(input, out var key).Should().BeFalse();
        key.Should().BeNull();
    }

    [Fact]
    public void Create_computes_the_check_digit_and_round_trips()
    {
        var key = AccessKey.Create(
            ufCode: 35, year: 2026, month: 12, issuerDocument: "11222333000181",
            model: 55, series: 1, number: 123, emissionType: 1, numericCode: 12345678);

        key.Value.Should().HaveLength(AccessKey.Length).And.StartWith("352612112223330001815500100000012311234567");
        AccessKey.Parse(key.Value).Should().Be(key);
        key.Number.Should().Be(123);
        key.Year.Should().Be(2026);
    }

    [Fact]
    public void Create_accepts_an_alphanumeric_issuer_and_the_letters_count_for_the_check_digit()
    {
        var key = AccessKey.Create(35, 2026, 12, "12ABC34501DE35", 55, 1, 1, 1, 1);

        key.IssuerDocument.Should().Be("12ABC34501DE35");

        // Swapping one letter must invalidate the key: the letters take part in the modulo 11.
        var tampered = key.Value.Replace("12ABC", "12ABD", StringComparison.Ordinal);
        AccessKey.TryParse(tampered, out _).Should().BeFalse();
    }

    [Fact]
    public void Create_accepts_a_person_as_issuer()
    {
        // A person (e.g. a rural producer) issues with "000" + the CPF. Fictitious CPF.
        var key = AccessKey.Create(31, 2026, 1, "00012345678909", 55, 890, 1, 1, 1);

        key.IssuerDocument.Should().Be("00012345678909");
    }

    [Fact]
    public void Create_rejects_out_of_range_parts()
    {
        var invalidMonth = () => AccessKey.Create(35, 2026, 13, "11222333000181", 55, 1, 1, 1, 1);
        var invalidNumber = () => AccessKey.Create(35, 2026, 1, "11222333000181", 55, 1, 0, 1, 1);
        var invalidIssuer = () => AccessKey.Create(35, 2026, 1, "1122233300018", 55, 1, 1, 1, 1);

        invalidMonth.Should().Throw<ArgumentOutOfRangeException>();
        invalidNumber.Should().Throw<ArgumentOutOfRangeException>();
        invalidIssuer.Should().Throw<FormatException>();
    }
}

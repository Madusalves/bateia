using Bateia.Core.Documents;
using Bateia.Core.Tests.Fakes;

namespace Bateia.Core.Tests.Documents;

// 11.222.333/0001-81 is a well-known fictitious test number.
// 12.ABC.345/01DE-35 is the example published by the Receita Federal for the alphanumeric CNPJ.
public class CnpjTests
{
    [Theory]
    [InlineData("11222333000181")]
    [InlineData("11.222.333/0001-81")]
    [InlineData(" 11.222.333/0001-81 ")]
    public void Parse_accepts_numeric_cnpj_with_or_without_punctuation(string input)
    {
        Cnpj.Parse(input).Value.Should().Be("11222333000181");
    }

    [Theory]
    [InlineData("12ABC34501DE35")]
    [InlineData("12.ABC.345/01DE-35")]
    [InlineData("12.abc.345/01de-35")]
    public void Parse_accepts_alphanumeric_cnpj_and_upper_cases_letters(string input)
    {
        Cnpj.Parse(input).Value.Should().Be("12ABC34501DE35");
    }

    [Theory]
    [InlineData("11222333000182")] // wrong second check digit
    [InlineData("11222333000171")] // wrong first check digit
    [InlineData("12ABC34501DE36")] // wrong check digit, alphanumeric
    [InlineData("12ABC34501DE3A")] // check digits must be numeric
    [InlineData("1122233300018")] // 13 characters
    [InlineData("112223330001811")] // 15 characters
    [InlineData("00000000000000")] // repeated characters pass modulo 11 but are invalid
    [InlineData("11111111111111")]
    [InlineData("11_222_333/0001-81")] // unexpected punctuation
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void TryParse_rejects_invalid_input(string? input)
    {
        Cnpj.TryParse(input, out var cnpj).Should().BeFalse();
        cnpj.Should().BeNull();
    }

    [Fact]
    public void TryParse_rejects_very_long_input()
    {
        Cnpj.TryParse(new string('1', 10_000), out _).Should().BeFalse();
    }

    [Fact]
    public void Parse_error_does_not_echo_the_input()
    {
        var act = () => Cnpj.Parse("11222333000182");

        act.Should().Throw<FormatException>().Which.Message.Should().NotContain("11222333000182");
    }

    [Theory]
    [InlineData("112223330001", "11222333000181")]
    [InlineData("12ABC34501DE", "12ABC34501DE35")]
    [InlineData("12.abc.345/01de", "12ABC34501DE35")]
    public void FromBase_computes_the_check_digits(string base12, string expected)
    {
        Cnpj.FromBase(base12).Value.Should().Be(expected);
    }

    [Theory]
    [InlineData("11222333000")]
    [InlineData("1122233300011")]
    [InlineData("11222333000!")]
    public void FromBase_rejects_a_base_that_is_not_12_alphanumeric_characters(string base12)
    {
        var act = () => Cnpj.FromBase(base12);

        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void Exposes_root_and_formatted_number()
    {
        var cnpj = Cnpj.Parse("11222333000181");

        cnpj.Root.Should().Be("11222333");
        cnpj.Formatted.Should().Be("11.222.333/0001-81");
    }

    [Fact]
    public void ToString_is_masked_so_logs_never_get_the_full_number()
    {
        var cnpj = Cnpj.Parse("11222333000181");

        $"{cnpj}".Should().Be("11.***.***/0001-**");
        cnpj.Masked.Should().Be("11.***.***/0001-**");
    }

    [Fact]
    public void Equality_ignores_the_input_format()
    {
        Cnpj.Parse("11.222.333/0001-81").Should().Be(Cnpj.Parse("11222333000181"));
    }

    [Fact]
    public void Fake_generator_produces_valid_numbers_and_branches_share_the_root()
    {
        var random = new Random(42);

        for (var i = 0; i < 200; i++)
        {
            var numeric = FakeCnpj.Numeric(random);
            var alphanumeric = FakeCnpj.Alphanumeric(random);
            var branch = FakeCnpj.BranchOf(numeric, 2);

            Cnpj.TryParse(numeric.Value, out _).Should().BeTrue();
            Cnpj.TryParse(alphanumeric.Value, out _).Should().BeTrue();
            branch.Root.Should().Be(numeric.Root);
            branch.Value[8..12].Should().Be("0002");
        }
    }
}

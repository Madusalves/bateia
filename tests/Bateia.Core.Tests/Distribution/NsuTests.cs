using Bateia.Core.Distribution;

namespace Bateia.Core.Tests.Distribution;

public class NsuTests
{
    [Fact]
    public void ToString_has_15_digits_as_on_the_wire()
    {
        new Nsu(42).ToString().Should().Be("000000000000042");
    }

    [Theory]
    [InlineData("000000000000042", 42)]
    [InlineData("42", 42)]
    [InlineData("0", 0)]
    [InlineData("999999999999999", Nsu.MaxValue)]
    public void Parse_accepts_padded_and_unpadded_numbers(string input, long expected)
    {
        Nsu.Parse(input).Value.Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("1000000000000000")] // 16 digits
    [InlineData(" 42")]
    public void Parse_rejects_anything_but_1_to_15_digits(string input)
    {
        var act = () => Nsu.Parse(input);

        act.Should().Throw<FormatException>();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(Nsu.MaxValue + 1)]
    public void Constructor_rejects_out_of_range_values(long value)
    {
        var act = () => new Nsu(value);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Default_is_zero_and_values_compare_by_number()
    {
        default(Nsu).Should().Be(Nsu.Zero);
        (new Nsu(1) < new Nsu(2)).Should().BeTrue();
        (new Nsu(2) >= new Nsu(2)).Should().BeTrue();
        Nsu.Max(new Nsu(5), new Nsu(3)).Should().Be(new Nsu(5));
    }
}

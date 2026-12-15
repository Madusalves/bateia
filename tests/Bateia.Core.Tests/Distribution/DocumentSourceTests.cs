using Bateia.Core.Distribution;

namespace Bateia.Core.Tests.Distribution;

public class DocumentSourceTests
{
    // These codes are stored in the database: changing one would orphan existing cursors.
    [Theory]
    [InlineData(DocumentSource.NFeNational, "NFe-AN")]
    [InlineData(DocumentSource.CTeNational, "CTe-AN")]
    [InlineData(DocumentSource.NFSeNational, "NFSe-ADN")]
    public void Codes_are_stable_and_round_trip(DocumentSource source, string code)
    {
        source.ToCode().Should().Be(code);
        DocumentSourceExtensions.FromCode(code).Should().Be(source);
    }

    [Fact]
    public void Every_source_has_a_code()
    {
        foreach (var source in Enum.GetValues<DocumentSource>())
        {
            DocumentSourceExtensions.FromCode(source.ToCode()).Should().Be(source);
        }
    }

    [Fact]
    public void Unknown_code_is_rejected()
    {
        var act = () => DocumentSourceExtensions.FromCode("nfe-an");

        act.Should().Throw<FormatException>();
    }
}

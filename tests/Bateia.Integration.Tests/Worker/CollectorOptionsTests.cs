using Bateia.Infra.Distribution;
using Bateia.Worker;
using Microsoft.Extensions.Options;

namespace Bateia.Integration.Tests.Worker;

public class CollectorOptionsTests
{
    // Fictitious CNPJs: two establishments of one company and one of another.
    private const string HeadOffice = "11222333000181";
    private const string Branch = "11222333000262";
    private const string OtherCompany = "12ABC34501DE35";

    private static readonly Uri SimulatorUrl = new("http://localhost:5044/");

    [Fact]
    public void A_company_with_branches_and_a_certificate_is_valid()
    {
        Validate(WithCertificate(HeadOffice, Branch), WithCertificate(OtherCompany)).Should().BeEmpty();
    }

    [Fact]
    public void At_least_one_company_is_required()
    {
        Validate().Should().ContainSingle().Which.Should().Contain("at least one company");
    }

    [Fact]
    public void An_invalid_cnpj_is_located_but_not_quoted()
    {
        var error = Validate(WithCertificate(HeadOffice, "11222333000199")).Should().ContainSingle().Subject;

        error.Should().Contain("Companies:0:Establishments:1").And.NotContain("11222333000199");
    }

    [Fact]
    public void The_state_is_required()
    {
        var company = WithCertificate(HeadOffice);
        company.Establishments[0].State = null;

        Validate(company).Should().ContainSingle().Which.Should().Contain("Establishments:0:State");
    }

    [Fact]
    public void One_certificate_cannot_serve_two_roots()
    {
        Validate(WithCertificate(HeadOffice, OtherCompany)).Should().ContainSingle().Which.Should().Contain("same root");
    }

    [Fact]
    public void Repeated_cnpjs_are_rejected()
    {
        Validate(WithCertificate(HeadOffice, HeadOffice)).Should().ContainSingle().Which.Should().Contain("repeated");
        Validate(WithCertificate(HeadOffice), WithCertificate(Branch)).Should().ContainSingle().Which.Should().Contain("repeats the root");
    }

    [Fact]
    public void Only_the_simulator_works_without_a_certificate()
    {
        var company = new CompanyOptions { Establishments = [In("SP", HeadOffice)] };

        Validate(new NFeDistributionOptions(), company).Should().ContainSingle().Which.Should().Contain("CertificatePath");
        Validate(new NFeDistributionOptions { SimulatorUrl = SimulatorUrl }, company).Should().BeEmpty();
    }

    [Fact]
    public void The_simulator_cannot_be_combined_with_production()
    {
        new NFeDistributionOptions { SimulatorUrl = SimulatorUrl }.IsValid().Should().BeTrue();
        new NFeDistributionOptions { SimulatorUrl = SimulatorUrl, Environment = NFeEnvironment.Production }.IsValid().Should().BeFalse();
    }

    [Fact]
    public void Each_environment_has_its_own_database()
    {
        string[] names =
        [
            new NFeDistributionOptions { SimulatorUrl = SimulatorUrl }.DataSetName,
            new NFeDistributionOptions { Environment = NFeEnvironment.Homologation }.DataSetName,
            new NFeDistributionOptions { Environment = NFeEnvironment.Production }.DataSetName,
        ];

        names.Should().OnlyHaveUniqueItems();
    }

    private static EstablishmentOptions In(string state, string cnpj) => new() { Cnpj = cnpj, State = state };

    private static CompanyOptions WithCertificate(params string[] cnpjs) =>
        new() { Establishments = [.. cnpjs.Select(cnpj => In("SP", cnpj))], CertificatePath = "company.pfx", CertificatePassword = "test" };

    private static IEnumerable<string> Validate(params CompanyOptions[] companies) =>
        Validate(new NFeDistributionOptions(), companies);

    private static IEnumerable<string> Validate(NFeDistributionOptions distribution, params CompanyOptions[] companies) =>
        new CollectorOptionsValidator(Options.Create(distribution))
            .Validate(null, new CollectorOptions { Companies = companies }).Failures ?? [];
}

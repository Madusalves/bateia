using Bateia.Core.Documents;
using Bateia.Infra.Distribution;
using Microsoft.Extensions.Options;

namespace Bateia.Worker;

/// <summary>What to capture (section "Collector").</summary>
public sealed class CollectorOptions
{
    public const string SectionName = "Collector";

    public IList<CompanyOptions> Companies { get; set; } = [];

    /// <summary>Folder of the SQLite databases. A relative path starts at the application's content root.</summary>
    public string DataDirectory { get; set; } = "data";
}

/// <summary>One company (CNPJ root): its establishments and the A1 certificate that may query all of them.</summary>
public sealed class CompanyOptions
{
    public IList<EstablishmentOptions> Establishments { get; set; } = [];

    public string? CertificatePath { get; set; }

    /// <summary>Only from an environment variable, user-secrets or a secret store; never from appsettings.json.</summary>
    public string? CertificatePassword { get; set; }

    /// <summary>
    /// Confirms closing gaps above the automatic limit. It can take days and uses almost all the point queries the
    /// authority allows per hour for the CNPJ, including those of other systems.
    /// </summary>
    public bool FetchLargeGaps { get; set; }
}

/// <summary>Head office or branch.</summary>
public sealed class EstablishmentOptions
{
    public string? Cnpj { get; set; }

    /// <summary>Two-letter state code (UF), e.g. SP. The authority requires it in every query.</summary>
    public string? State { get; set; }
}

/// <summary>Stops the application at startup on a wrong setting. Messages point to the setting and never quote its value.</summary>
public sealed class CollectorOptionsValidator(IOptions<NFeDistributionOptions> distribution) : IValidateOptions<CollectorOptions>
{
    public ValidateOptionsResult Validate(string? name, CollectorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var errors = new List<string>();
        var roots = new HashSet<string>(StringComparer.Ordinal);

        if (options.Companies.Count == 0)
        {
            errors.Add("Collector:Companies needs at least one company.");
        }

        if (string.IsNullOrWhiteSpace(options.DataDirectory))
        {
            errors.Add("Collector:DataDirectory is required.");
        }

        for (var index = 0; index < options.Companies.Count; index++)
        {
            ValidateCompany(options.Companies[index], $"Collector:Companies:{index}", roots, errors);
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private void ValidateCompany(CompanyOptions company, string path, HashSet<string> roots, List<string> errors)
    {
        var cnpjs = new List<Cnpj>();
        for (var index = 0; index < company.Establishments.Count; index++)
        {
            var establishment = company.Establishments[index];
            if (Cnpj.TryParse(establishment.Cnpj, out var cnpj))
            {
                cnpjs.Add(cnpj);
            }
            else
            {
                errors.Add($"{path}:Establishments:{index}:Cnpj is not a valid CNPJ.");
            }

            if (!UnimakeNFeDistributionClient.IsState(establishment.State))
            {
                errors.Add($"{path}:Establishments:{index}:State must be a two-letter state code, such as SP.");
            }
        }

        if (company.Establishments.Count == 0)
        {
            errors.Add($"{path}:Establishments needs at least one CNPJ.");
        }

        if (cnpjs.Distinct().Count() != cnpjs.Count)
        {
            errors.Add($"{path}:Establishments has a repeated CNPJ.");
        }

        var companyRoots = cnpjs.Select(cnpj => cnpj.Root).Distinct().ToList();
        if (companyRoots.Count > 1)
        {
            errors.Add($"{path}:Establishments must share the same root (first 8 characters): one certificate serves one company.");
        }

        if (companyRoots.Any(root => !roots.Add(root)))
        {
            errors.Add($"{path} repeats the root of another company. List all its CNPJs in a single entry.");
        }

        if (!distribution.Value.UsesSimulator &&
            (string.IsNullOrWhiteSpace(company.CertificatePath) || string.IsNullOrEmpty(company.CertificatePassword)))
        {
            errors.Add($"{path} needs CertificatePath and CertificatePassword (only the simulator works without a certificate).");
        }
    }
}

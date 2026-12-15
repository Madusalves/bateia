using System.Collections.Concurrent;
using System.Security.Cryptography.X509Certificates;
using Bateia.Core.Distribution;
using Bateia.Core.Documents;
using Bateia.Infra.Certificates;
using Bateia.Infra.Distribution;
using Microsoft.Extensions.Options;

namespace Bateia.Worker;

/// <summary>Companies from the settings. Each certificate is loaded once and kept in memory until the process ends.</summary>
public sealed class CompanyDirectory(IOptions<CollectorOptions> options, TimeProvider time) : ICompanyDirectory, IDisposable
{
    private readonly ConcurrentDictionary<string, Lazy<X509Certificate2>> _byRoot = new(StringComparer.Ordinal);

    /// <summary>
    /// Opens every configured certificate, to find a wrong path or password at startup. An expired one is not an error
    /// here: it must not keep the other companies from being captured.
    /// </summary>
    public void LoadCertificates()
    {
        foreach (var company in options.Value.Companies)
        {
            LoadOnce(Cnpj.Parse(company.Establishments[0].Cnpj!));
        }
    }

    public X509Certificate2 GetCertificate(Cnpj cnpj)
    {
        ArgumentNullException.ThrowIfNull(cnpj);

        var certificate = LoadOnce(cnpj);

        // Checked on every call: an A1 certificate lasts one year and the process may outlive it.
        if (certificate.NotAfter.ToUniversalTime() <= time.GetUtcNow().UtcDateTime)
        {
            throw new DistributionException(
                $"The certificate of {cnpj.Masked} expired on {certificate.NotAfter:yyyy-MM-dd}. Install the new one and restart.");
        }

        return certificate;
    }

    public string GetState(Cnpj cnpj) =>
        options.Value.Companies
            .SelectMany(company => company.Establishments)
            .FirstOrDefault(establishment => Cnpj.Parse(establishment.Cnpj!) == cnpj)?.State
        ?? throw new DistributionException($"There is no state configured for {cnpj.Masked}.");

    public void Dispose()
    {
        foreach (var certificate in _byRoot.Values.Where(certificate => certificate.IsValueCreated))
        {
            certificate.Value.Dispose();
        }
    }

    private X509Certificate2 LoadOnce(Cnpj cnpj) =>
        _byRoot.GetOrAdd(cnpj.Root, _ => new Lazy<X509Certificate2>(() => Load(cnpj))).Value;

    private X509Certificate2 Load(Cnpj cnpj)
    {
        var company = options.Value.Companies.FirstOrDefault(company =>
            company.Establishments.Any(establishment => Cnpj.Parse(establishment.Cnpj!).Root == cnpj.Root));
        return company?.CertificatePath is { } path
            ? A1Certificate.Load(path, company.CertificatePassword)
            : throw new DistributionException($"There is no certificate configured for {cnpj.Masked}.");
    }
}

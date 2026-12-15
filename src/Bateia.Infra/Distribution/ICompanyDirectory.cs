using System.Security.Cryptography.X509Certificates;
using Bateia.Core.Distribution;
using Bateia.Core.Documents;

namespace Bateia.Infra.Distribution;

/// <summary>What the distribution services need to know about a CNPJ besides its number.</summary>
public interface ICompanyDirectory
{
    /// <summary>The A1 certificate that may query this CNPJ. The directory owns it: callers do not dispose it.</summary>
    /// <exception cref="DistributionException">There is no usable certificate for this CNPJ.</exception>
    X509Certificate2 GetCertificate(Cnpj cnpj);

    /// <summary>Two-letter code of the state (UF) where the establishment is.</summary>
    /// <exception cref="DistributionException">The CNPJ is not configured.</exception>
    string GetState(Cnpj cnpj);
}

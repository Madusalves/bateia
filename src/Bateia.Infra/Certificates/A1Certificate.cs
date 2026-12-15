using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Bateia.Core.Distribution;

namespace Bateia.Infra.Certificates;

/// <summary>Loads an A1 certificate (PKCS#12 file) into memory.</summary>
public static class A1Certificate
{
    /// <exception cref="DistributionException">The file cannot be read, the password is wrong or there is no private key.</exception>
    public static X509Certificate2 Load(string path, string? password)
    {
        // On Linux the private key stays only in memory. Windows cannot use such a key for client TLS, so there the
        // system keeps it in the user's key store until the certificate is disposed.
        var storage = OperatingSystem.IsLinux() ? X509KeyStorageFlags.EphemeralKeySet : X509KeyStorageFlags.DefaultKeySet;

        X509Certificate2 certificate;
        try
        {
            certificate = X509CertificateLoader.LoadPkcs12FromFile(path, password, storage);
        }
        catch (CryptographicException exception)
        {
            throw new DistributionException($"Could not open the certificate '{path}'. Check the file and its password.", exception);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new DistributionException($"Could not read the certificate file '{path}' ({exception.GetType().Name}).", exception);
        }

        if (!certificate.HasPrivateKey)
        {
            certificate.Dispose();
            throw new DistributionException($"The certificate '{path}' has no private key.");
        }

        return certificate;
    }
}

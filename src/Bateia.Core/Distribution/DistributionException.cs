namespace Bateia.Core.Distribution;

/// <summary>
/// A distribution call produced no usable answer: network failure, timeout, unreadable response, missing certificate...
/// </summary>
/// <remarks>
/// <see cref="Exception.Message"/> must be safe to log: no full CNPJ, XML or password. Details that may contain them
/// stay in <see cref="Exception.InnerException"/>, which is not logged.
/// </remarks>
public sealed class DistributionException : Exception
{
    public DistributionException(string message)
        : base(message)
    {
    }

    public DistributionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

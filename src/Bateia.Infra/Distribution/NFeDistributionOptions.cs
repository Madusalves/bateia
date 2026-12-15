namespace Bateia.Infra.Distribution;

/// <summary>tpAmb of the national environment.</summary>
public enum NFeEnvironment
{
    Production = 1,
    Homologation = 2,
}

/// <summary>Where the NF-e distribution is queried (section "NFeDistribution").</summary>
public sealed class NFeDistributionOptions
{
    public const string SectionName = "NFeDistribution";

    /// <summary>Production has to be asked for: its NSU sequence is shared with every other system of the company.</summary>
    public NFeEnvironment Environment { get; set; } = NFeEnvironment.Homologation;

    /// <summary>When set, calls go to the bateia simulator and no certificate is loaded or sent.</summary>
    public Uri? SimulatorUrl { get; set; }

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);

    public bool UsesSimulator => SimulatorUrl is not null;

    /// <summary>
    /// Name of the data set these settings read from. NSUs of different environments are unrelated, so each one needs
    /// its own database: continuing in production from a homologation NSU would skip documents.
    /// </summary>
    public string DataSetName => UsesSimulator ? "simulator" : Environment == NFeEnvironment.Production ? "production" : "homologation";

    public bool IsValid() =>
        Enum.IsDefined(Environment) &&
        Timeout >= TimeSpan.FromSeconds(5) && Timeout <= TimeSpan.FromMinutes(5) &&
        (SimulatorUrl is null ||
            (SimulatorUrl.IsAbsoluteUri && SimulatorUrl.Scheme is "http" or "https" && Environment == NFeEnvironment.Homologation));
}

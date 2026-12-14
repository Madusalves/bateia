namespace Bateia.Simulator;

/// <summary>
/// Simulator settings (section "Simulator"). Defaults follow NT 2014.002 v1.40.
/// </summary>
public sealed class SimulatorOptions
{
    public const string SectionName = "Simulator";

    /// <summary>Seed for the fictitious data. Same seed + same CNPJ = same documents on every run.</summary>
    public int Seed { get; set; } = 2026;

    /// <summary>How many documents (NSUs) each queried CNPJ has.</summary>
    public int DocumentsPerCnpj { get; set; } = 120;

    /// <summary>tpAmb this simulator answers for: 1 = production, 2 = homologation. Other values are rejected with 252.</summary>
    public int Environment { get; set; } = 2;

    /// <summary>Accepted distDFeInt versions. 1.01 is the note's layout; 1.35 is what Unimake.DFe sends.</summary>
    public IReadOnlyList<string> SupportedVersions { get; set; } = ["1.01", "1.35"];

    /// <summary>Maximum documents per distNSU answer (NT: 50).</summary>
    public int MaxDocumentsPerBatch { get; set; } = 50;

    /// <summary>Minimum wait after cStat 137 or ultNSU == maxNSU before querying again (NT: 1 hour).</summary>
    public TimeSpan CaughtUpWait { get; set; } = TimeSpan.FromHours(1);

    /// <summary>How long a CNPJ stays blocked after a 656. Any query during the block restarts it (NT 3.11.4).</summary>
    public TimeSpan BlockDuration { get; set; } = TimeSpan.FromHours(1);

    /// <summary>consNSU + consChNFe queries allowed per CNPJ per hour (NT: 20).</summary>
    public int PointQueriesPerHour { get; set; } = 20;

    /// <summary>Reject distNSU requests that do not continue from the last ultNSU returned (NT 3.11.4.1, item 2).</summary>
    public bool EnforceSequence { get; set; } = true;

    /// <summary>Larger requests are rejected with 214.</summary>
    public int MaxRequestBytes { get; set; } = 64 * 1024;

    public bool IsValid() =>
        DocumentsPerCnpj is >= 0 and <= 100_000 &&
        Environment is 1 or 2 &&
        SupportedVersions.Count > 0 &&
        MaxDocumentsPerBatch is >= 1 and <= 50 &&
        CaughtUpWait > TimeSpan.Zero &&
        BlockDuration > TimeSpan.Zero &&
        PointQueriesPerHour >= 1 &&
        MaxRequestBytes >= 1024;
}

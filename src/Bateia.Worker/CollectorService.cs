using Bateia.Core.Distribution;
using Bateia.Core.Documents;
using Bateia.Infra.Distribution;
using Bateia.Infra.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bateia.Worker;

/// <summary>
/// Goes round all cursors, one query at a time. Each cursor decides whether it is due, so going round often costs only
/// a local database read.
/// </summary>
public sealed class CollectorService(
    CursorCollector collector,
    IEnumerable<IDfeDistributionClient> clients,
    CompanyDirectory companies,
    IServiceScopeFactory scopes,
    IOptions<CollectorOptions> options,
    IOptions<NFeDistributionOptions> distribution,
    TimeProvider time,
    ILogger<CollectorService> logger) : BackgroundService
{
    /// <summary>Between rounds when every cursor is waiting.</summary>
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(30);

    /// <summary>Between rounds while there are batches to download.</summary>
    private static readonly TimeSpan BusyDelay = TimeSpan.FromSeconds(1);

    private readonly List<CaptureTarget> _targets =
    [
        .. options.Value.Companies.SelectMany(company =>
            company.Establishments.Select(establishment =>
                new CaptureTarget(Cnpj.Parse(establishment.Cnpj!), company.FetchLargeGaps))),
    ];

    /// <summary>Runs before the loop so that a wrong path or password stops the application with a clear error.</summary>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await using (var scope = scopes.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<BateiaDbContext>().Database.MigrateAsync(cancellationToken);
        }

        if (!distribution.Value.UsesSimulator)
        {
            companies.LoadCertificates();
        }

        logger.LogInformation("Collecting {Count} CNPJ(s) from: {DataSet}.", _targets.Count, distribution.Value.DataSetName);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            var moreToFetch = false;

            foreach (var client in clients)
            {
                // One batch per CNPJ per round: a company with a long backlog does not hold back the others.
                foreach (var target in _targets)
                {
                    stoppingToken.ThrowIfCancellationRequested();
                    moreToFetch |= await collector.RunOnceAsync(client, target, stoppingToken);
                }
            }

            await Task.Delay(moreToFetch ? BusyDelay : IdleDelay, time, stoppingToken);
        }
    }
}

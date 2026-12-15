using Bateia.Core.Distribution;
using Bateia.Infra.Distribution;
using Bateia.Infra.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Bateia.Worker;

/// <summary>Builds the collector. Kept apart from Program so tests can change settings and the clock.</summary>
public static class CollectorApp
{
    public static HostApplicationBuilder CreateBuilder(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        var services = builder.Services;

        services.AddOptions<NFeDistributionOptions>()
            .Bind(builder.Configuration.GetSection(NFeDistributionOptions.SectionName))
            .Validate(o => o.IsValid(), "Invalid NFeDistribution settings (the simulator cannot be combined with Production).")
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<CollectorOptions>, CollectorOptionsValidator>();
        services.AddOptions<CollectorOptions>()
            .Bind(builder.Configuration.GetSection(CollectorOptions.SectionName))
            .ValidateOnStart();

        // A query in progress is awaited and saved before stopping; the host must give it time to finish.
        services.AddOptions<HostOptions>().Configure<IOptions<NFeDistributionOptions>>(
            (host, distribution) => host.ShutdownTimeout = distribution.Value.Timeout + TimeSpan.FromSeconds(15));

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(CursorPolicy.Default);

        services.AddDbContext<BateiaDbContext>((provider, db) => db.UseSqlite(ConnectionString(provider)));
        services.AddScoped<ICaptureStore, CaptureStore>();

        services.AddSingleton<CompanyDirectory>();
        services.AddSingleton<ICompanyDirectory>(provider => provider.GetRequiredService<CompanyDirectory>());
        services.AddSingleton<IDfeDistributionClient, UnimakeNFeDistributionClient>();

        services.AddSingleton<CursorCollector>();
        services.AddHostedService<CollectorService>();

        return builder;
    }

    private static string ConnectionString(IServiceProvider provider)
    {
        var contentRoot = provider.GetRequiredService<IHostEnvironment>().ContentRootPath;
        var directory = Path.GetFullPath(provider.GetRequiredService<IOptions<CollectorOptions>>().Value.DataDirectory, contentRoot);
        Directory.CreateDirectory(directory);

        // One database per environment: see NFeDistributionOptions.DataSetName.
        var dataSet = provider.GetRequiredService<IOptions<NFeDistributionOptions>>().Value.DataSetName;
        return new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, $"bateia-{dataSet}.db") }.ToString();
    }
}

using Bateia.Simulator.Distribution;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bateia.Simulator;

/// <summary>
/// Builds the simulator. Kept apart from Program so tests can start it on a real port (Unimake.DFe uses
/// HttpWebRequest, which cannot talk to an in-memory test server) and swap the clock.
/// </summary>
public static class SimulatorApp
{
    public static WebApplicationBuilder CreateBuilder(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services
            .AddOptions<SimulatorOptions>()
            .Bind(builder.Configuration.GetSection(SimulatorOptions.SectionName))
            .Validate(o => o.IsValid(), "Invalid Simulator settings.")
            .ValidateOnStart();

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<DistributionSimulator>();

        return builder;
    }

    public static WebApplication Build(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var app = builder.Build();

        app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "bateia-simulator" }));
        app.MapPost(DistributionEndpoint.Path, DistributionEndpoint.HandleAsync);

        return app;
    }
}

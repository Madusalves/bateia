var builder = Host.CreateApplicationBuilder(args);

// The NSU collector (BackgroundService) is registered here in step 6.

var host = builder.Build();
await host.RunAsync();

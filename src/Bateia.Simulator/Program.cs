var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

// The NFeDistribuicaoDFe endpoint is added in step 4.
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "bateia-simulator" }));

await app.RunAsync();

using System.Diagnostics;
using Bateia.Worker;

// Unimake.DFe writes every request, with the full CNPJ, to System.Diagnostics.Trace (ADR 0001).
Trace.Listeners.Clear();

await CollectorApp.CreateBuilder(args).Build().RunAsync();

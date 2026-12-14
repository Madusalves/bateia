using Bateia.Core.Documents;
using Bateia.Simulator.Soap;
using Microsoft.Extensions.Options;

namespace Bateia.Simulator.Distribution;

/// <summary>HTTP entry point with the same path as the national environment's service.</summary>
public static partial class DistributionEndpoint
{
    public const string Path = "/NFeDistribuicaoDFe/NFeDistribuicaoDFe.asmx";

    public static async Task HandleAsync(
        HttpContext context,
        DistributionSimulator simulator,
        IOptions<SimulatorOptions> options,
        ILogger<DistributionSimulator> logger)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(simulator);
        ArgumentNullException.ThrowIfNull(options);

        var body = await ReadLimitedAsync(context.Request.Body, options.Value.MaxRequestBytes, context.RequestAborted);

        if (body is null)
        {
            var guessed = SoapEnvelope.GuessFromContentType(context.Request.ContentType);
            var tooLarge = simulator.Reject(CStat.MessageTooLarge, "Rejeicao: Tamanho da mensagem excedeu o limite estabelecido");
            await WriteAsync(context, guessed, StatusCodes.Status200OK, SoapEnvelope.WriteResponse(guessed, tooLarge.ToXml()));
            return;
        }

        if (!SoapEnvelope.TryRead(body, DistributionRequest.Nfe + "distDFeInt", out var version, out var payload))
        {
            var fault = SoapEnvelope.GuessFromContentType(context.Request.ContentType);
            await WriteAsync(context, fault, StatusCodes.Status400BadRequest, SoapEnvelope.WriteFault(fault, "The request body is not a SOAP envelope."));
            return;
        }

        DistributionResponse response;
        if (DistributionRequest.TryParse(payload, out var request, out var error))
        {
            response = simulator.Handle(request);
            LogAnswered(logger, Mask(request.Cnpj), request.Kind, response.StatusCode, response.Documents.Count);
        }
        else
        {
            response = simulator.Reject(CStat.SchemaFailure, $"Rejeicao: Falha no schema XML ({error})");
            LogRejectedLayout(logger, error);
        }

        await WriteAsync(context, version, StatusCodes.Status200OK, SoapEnvelope.WriteResponse(version, response.ToXml()));
    }

    /// <summary>Reads the body up to <paramref name="limit"/> bytes. Returns null if it is larger.</summary>
    private static async Task<byte[]?> ReadLimitedAsync(Stream body, int limit, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;

        while ((read = await body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static async Task WriteAsync(HttpContext context, SoapVersion version, int statusCode, byte[] content)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = SoapEnvelope.ContentType(version);
        context.Response.ContentLength = content.Length;
        await context.Response.Body.WriteAsync(content, context.RequestAborted);
    }

    private static string Mask(string? cnpj) =>
        Cnpj.TryParse(cnpj, out var parsed) ? parsed.Masked : "(invalid)";

    [LoggerMessage(Level = LogLevel.Information, Message = "distDFeInt {Cnpj} {Kind}: cStat {StatusCode}, {Documents} document(s)")]
    private static partial void LogAnswered(ILogger logger, string cnpj, QueryKind kind, int statusCode, int documents);

    [LoggerMessage(Level = LogLevel.Information, Message = "distDFeInt rejected by layout: {Error}")]
    private static partial void LogRejectedLayout(ILogger logger, string error);
}

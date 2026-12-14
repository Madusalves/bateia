using System.Collections.Concurrent;
using System.Globalization;
using Bateia.Core.Distribution;
using Bateia.Core.Documents;
using Bateia.Simulator.Data;
using Microsoft.Extensions.Options;

namespace Bateia.Simulator.Distribution;

/// <summary>
/// The NFeDistribuicaoDFe business rules (NT 2014.002 v1.40), applied to fictitious data. Keeps state per CNPJ
/// (14 characters, as the note does) in memory.
/// </summary>
/// <remarks>
/// Not simulated: the mTLS certificate checks (280-286, 473, 593, 472), CPF queries, and the 90-day window
/// (every generated document is younger than 30 days).
/// </remarks>
public sealed class DistributionSimulator(IOptions<SimulatorOptions> options, TimeProvider time)
{
    private const string DefaultVersion = "1.01";

    private readonly SimulatorOptions _options = options.Value;
    private readonly ConcurrentDictionary<string, Lazy<CnpjState>> _states = new(StringComparer.Ordinal);

    public DistributionResponse Handle(DistributionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = time.GetUtcNow();

        if (!_options.SupportedVersions.Contains(request.Version, StringComparer.Ordinal))
        {
            return Reject(CStat.UnsupportedVersion, "Rejeicao: Cabecalho - Versao do arquivo XML nao suportada");
        }

        if (request.Environment != _options.Environment)
        {
            return Reject(CStat.WrongEnvironment, "Rejeicao: Ambiente informado diverge do Ambiente de recebimento", request.Version);
        }

        if (request.Cpf is not null)
        {
            return Reject(CStat.Uncatalogued, "Rejeicao: Erro nao catalogado (o simulador nao atende consultas por CPF)", request.Version);
        }

        if (!Cnpj.TryParse(request.Cnpj, out var cnpj))
        {
            return Reject(CStat.InvalidCnpj, "Rejeicao: CNPJ informado invalido (DV ou zeros)", request.Version);
        }

        var state = _states
            .GetOrAdd(cnpj.Value, _ => new Lazy<CnpjState>(() => new CnpjState(
                FictitiousDataset.Generate(cnpj, _options.Seed, _options.DocumentsPerCnpj, now))))
            .Value;

        lock (state)
        {
            if (state.BlockedUntil is { } blockedUntil && now < blockedUntil)
            {
                // "Se retomar a consulta antes de completar 1 (uma) hora, o tempo e zerado."
                return Block(state, request, now, CStat.ConsumptionBlockedRetry);
            }

            return request.Kind switch
            {
                QueryKind.DistNsu => Distribute(state, request, Nsu.Parse(request.Value), now),
                QueryKind.ConsNsu => ConsultNsu(state, request, Nsu.Parse(request.Value), now),
                QueryKind.ConsChNFe => ConsultKey(state, request, now),
                _ => throw new ArgumentOutOfRangeException(nameof(request), request.Kind, "Unknown query kind."),
            };
        }
    }

    /// <summary>Answer for a request that could not be read at all (layout or size).</summary>
    public DistributionResponse Reject(int statusCode, string reason, string? version = null) =>
        new(version ?? DefaultVersion, _options.Environment, statusCode, reason, time.GetUtcNow(), null, null, []);

    private DistributionResponse Distribute(CnpjState state, DistributionRequest request, Nsu lastNsu, DateTimeOffset now)
    {
        var max = state.Dataset.MaxNsu;

        if (lastNsu > max)
        {
            return Answer(request, CStat.NsuAboveMax,
                "Rejeicao: Numero do NSU informado superior ao maior NSU da base de dados do Ambiente Nacional",
                now, state.LastReturned ?? Nsu.Zero, max);
        }

        if (state.CaughtUpAt is { } caughtUpAt && now < caughtUpAt + _options.CaughtUpWait)
        {
            return Block(state, request, now, CStat.ConsumptionAfterCaughtUp);
        }

        if (_options.EnforceSequence && state.LastReturned is { } expected && lastNsu != expected)
        {
            return Block(state, request, now, CStat.ConsumptionOutOfSequence);
        }

        var documents = state.Dataset.After(lastNsu, _options.MaxDocumentsPerBatch);
        var answeredUpTo = documents.Count > 0 ? documents[^1].Nsu : lastNsu;

        state.LastReturned = answeredUpTo;
        state.CaughtUpAt = answeredUpTo >= max ? now : null;

        return documents.Count > 0
            ? Answer(request, CStat.DocumentsFound, "Documento(s) localizado(s)", now, answeredUpTo, max, documents)
            : Answer(request, CStat.NoDocuments, "Nenhum documento localizado", now, answeredUpTo, max);
    }

    private DistributionResponse ConsultNsu(CnpjState state, DistributionRequest request, Nsu nsu, DateTimeOffset now)
    {
        if (!TryCountPointQuery(state, now))
        {
            return Block(state, request, now, PointQueryLimitReason());
        }

        var max = state.Dataset.MaxNsu;
        if (nsu > max)
        {
            return Answer(request, CStat.NsuAboveMax,
                "Rejeicao: Numero do NSU informado superior ao maior NSU da base de dados do Ambiente Nacional", now, nsu, max);
        }

        var document = state.Dataset.ByNsu(nsu);
        return document is null
            ? Answer(request, CStat.NoDocuments, "Nenhum documento localizado", now, nsu, max)
            : Answer(request, CStat.DocumentsFound, "Documento localizado", now, nsu, max, [document]);
    }

    private DistributionResponse ConsultKey(CnpjState state, DistributionRequest request, DateTimeOffset now)
    {
        if (!TryCountPointQuery(state, now))
        {
            return Block(state, request, now, PointQueryLimitReason());
        }

        if (!AccessKey.TryParse(request.Value, out var key))
        {
            return Answer(request, CStat.KeyCheckDigit, "Rejeicao: Chave de Acesso com digito verificador invalido", now, null, null);
        }

        var note = state.Dataset.FindNote(key);
        return note is null
            ? Answer(request, CStat.KeyNotFound, "Rejeicao: NF-e inexistente para a chave de acesso informada", now, null, null)
            : Answer(request, CStat.DocumentsFound, "Documento localizado", now, null, null, [note]);
    }

    /// <summary>consNSU and consChNFe share a limit per CNPJ per hour (NT 3.11.4.2).</summary>
    private bool TryCountPointQuery(CnpjState state, DateTimeOffset now)
    {
        while (state.PointQueries.TryPeek(out var oldest) && oldest <= now - TimeSpan.FromHours(1))
        {
            state.PointQueries.Dequeue();
        }

        if (state.PointQueries.Count >= _options.PointQueriesPerHour)
        {
            return false;
        }

        state.PointQueries.Enqueue(now);
        return true;
    }

    private DistributionResponse Block(CnpjState state, DistributionRequest request, DateTimeOffset now, string reason)
    {
        state.BlockedUntil = now + _options.BlockDuration;

        // Since v1.14, a 656 on distNSU carries the last ultNSU returned to this CNPJ, so the client can resume.
        var lastNsu = request.Kind == QueryKind.DistNsu ? state.LastReturned ?? Nsu.Zero : (Nsu?)null;
        var max = request.Kind == QueryKind.DistNsu ? state.Dataset.MaxNsu : (Nsu?)null;

        return Answer(request, CStat.ConsumptionBlocked, reason, now, lastNsu, max);
    }

    private string PointQueryLimitReason() =>
        string.Create(CultureInfo.InvariantCulture,
            $"Rejeicao: Consumo Indevido. Ultrapassou o limite de {_options.PointQueriesPerHour} consultas por hora");

    private DistributionResponse Answer(
        DistributionRequest request,
        int statusCode,
        string reason,
        DateTimeOffset now,
        Nsu? lastNsu,
        Nsu? maxNsu,
        IReadOnlyList<SimulatedDocument>? documents = null) =>
        new(request.Version, _options.Environment, statusCode, reason, now, lastNsu, maxNsu, documents ?? []);

    private sealed class CnpjState(FictitiousDataset dataset)
    {
        public FictitiousDataset Dataset { get; } = dataset;

        /// <summary>The ultNSU of the last distNSU answer. The next distNSU must start from it.</summary>
        public Nsu? LastReturned { get; set; }

        /// <summary>When the client last reached maxNSU (or got 137).</summary>
        public DateTimeOffset? CaughtUpAt { get; set; }

        public DateTimeOffset? BlockedUntil { get; set; }

        public Queue<DateTimeOffset> PointQueries { get; } = new();
    }
}

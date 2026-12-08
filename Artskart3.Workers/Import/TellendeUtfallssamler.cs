using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Models;
using Artskart3.Core.Application.Import.Writing;

namespace Artskart3.Workers.Import;

/// <summary>
/// Teller avviste, ulesbare og slettede poster per årsak, og logger fordelingen.
/// Skriver ingenting til databasen.
///
/// ---------------------------------------------------------------------------
/// HVORFOR DEN FINNES
///
/// <see cref="IImportOutcomeSink"/> hadde ingen implementasjon i drift, og
/// importen sendte <c>utfall: null</c>. Avvisningsgrunnene ble derfor kastet —
/// og grensesnittets egen dokumentasjon sier hvorfor det er alvorlig: «en avvist
/// post som ingen kan slå opp er stille datatap».
///
/// MÅLT 9. november 2026, paritetsriggen mot produksjonscachen: 110 av 446 målte
/// noder endte med at A3 skrev NULL observasjoner mens A2 skrev noe. På node 220
/// leste A3 25 241 rader, avviste alle 1 515 levende, og testen PASSERTE — fordi
/// «importerte 0» og «skrev 0 rader» er konsistente med hverandre.
///
/// Uten årsakene kan de 110 ikke forklares, og det var ikke mulig å se om det var
/// én feil eller hundre. Denne klassen er minimumet som gjør dem synlige.
///
/// ---------------------------------------------------------------------------
/// DEN ERSTATTER IKKE FASE 9
///
/// Artskart 2 lagrer avviste poster i <c>RejectedRecord</c>, og riggen leser den
/// tabellen for å attribuere ensidige poster. Den speilingen hører til fase 9 og
/// er ikke gjort. Dette er en teller, ikke en tabell: den gir fordelingen per
/// årsak, ikke hvilke poster det gjaldt.
/// </summary>
public sealed class TellendeUtfallssamler : IImportOutcomeSink
{
    private readonly ILogger _logger;
    private readonly int _nodeId;

    // Avvisningene grupperes på valideringskoden, og det første ErrorContext per
    // kode beholdes som eksempel. Konteksten er opptil 400 tegn per post, så å
    // beholde alle ville kostet minne uten å gi mer innsikt.
    private readonly Dictionary<RecordValidationCode, (int Antall, string Eksempel)> _avvist = [];
    private readonly Dictionary<RecordNotificationCode, int> _varsler = [];

    private int _ulesbare;
    private int _slettede;

    public TellendeUtfallssamler(ILogger logger, int nodeId)
    {
        _logger = logger;
        _nodeId = nodeId;
    }

    public void RecordRejected(CacheReadItem item, ImportRecordOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        // KJEDEN STOPPER VED FØRSTE AVVISNING I EN FASE, men den parallelle fasen
        // lar alle steg kjøre ferdig. Derfor kan lista ha flere elementer, og alle
        // telles — ellers ville en post avvist av tre steg sett ut som ett problem.
        foreach (var feil in outcome.Errors)
        {
            if (_avvist.TryGetValue(feil.ValidationCode, out var eksisterende))
            {
                _avvist[feil.ValidationCode] = (eksisterende.Antall + 1, eksisterende.Eksempel);
            }
            else
            {
                _avvist[feil.ValidationCode] = (1, feil.ErrorContext);
            }
        }

        foreach (var varsel in outcome.Warnings)
        {
            _varsler.TryGetValue(varsel.NotificationCode, out var antall);
            _varsler[varsel.NotificationCode] = antall + 1;
        }

        // En avvist post UTEN en eneste feilkode er et hull i porten: noe satte
        // status til Rejected uten å si hvorfor. Det skal ikke kunne skje stille.
        if (outcome.Errors.Count == 0)
        {
            _avvist.TryGetValue(RecordValidationCode.Error, out var utenKode);
            _avvist[RecordValidationCode.Error] = (utenKode.Antall + 1, "avvist uten feilkode - hull i porten");
        }
    }

    public void RecordMalformed(CacheReadItem item) => _ulesbare++;

    public void RecordDeleted(CacheReadItem item, string proxyId) => _slettede++;

    /// <summary>
    /// Samler bare opp. Loggingen skjer i <see cref="LoggSammendrag"/>, ett kall
    /// per nodekjøring.
    /// </summary>
    public Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Skriver fordelingen. Kalles ÉN GANG per node, etter at kjøringen er ferdig.
    ///
    /// LOGGES PÅ WARNING, OG DET ER NØDVENDIG. Gullsett-testen filtrerer logging
    /// til Warning og over:
    ///
    ///     public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
    ///     x.SetMinimumLevel(LogLevel.Warning);
    ///
    /// Første utgave logget på Information, og linja kom aldri fram — selv etter at
    /// oppsamleren var koblet inn og tømmingen rettet. Målt på node 220 to ganger.
    ///
    /// ETT KALL, IKKE ETT PER RUNDE. Lå loggingen i <see cref="FlushAsync"/>, ville
    /// en node med hundre runder gitt hundre linjer — og en node med NULL runder
    /// ingen, som var den opprinnelige feilen.
    /// </summary>
    public void LoggSammendrag()
    {
        if (_avvist.Count == 0 && _ulesbare == 0 && _varsler.Count == 0) return;

        var sumAvvist = _avvist.Values.Sum(x => x.Antall);

        _logger.LogWarning(
            "Node {NodeId}: {Avvist} avvisninger, {Ulesbare} ulesbare, {Slettede} slettede. " +
            "Fordeling: {Fordeling}",
            _nodeId,
            sumAvvist,
            _ulesbare,
            _slettede,
            string.Join(" | ", _avvist
                .OrderByDescending(x => x.Value.Antall)
                .Select(x => $"{x.Key}={x.Value.Antall} ({Kort(x.Value.Eksempel)})")));

        if (_varsler.Count > 0)
        {
            _logger.LogWarning(
                "Node {NodeId}: varsler {Varsler}",
                _nodeId,
                string.Join(" | ", _varsler.OrderByDescending(x => x.Value)
                    .Select(x => $"{x.Key}={x.Value}")));
        }
    }

    private static string Kort(string? tekst) =>
        string.IsNullOrWhiteSpace(tekst) ? "ingen kontekst"
        : tekst.Length <= 60 ? tekst
        : tekst[..60] + "…";
}

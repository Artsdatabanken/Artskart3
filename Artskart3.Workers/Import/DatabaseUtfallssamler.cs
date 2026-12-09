using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Helpers;
using Artskart3.Core.Application.Import.Models;
using Artskart3.Core.Application.Import.Writing;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Domain.Entities;

namespace Artskart3.Workers.Import;

/// <summary>
/// Skriver avviste, ulesbare og slettede poster til <c>RejectedRecord</c>,
/// <c>ProcessRecordResult</c> og <c>DeletedItem</c>. Fase 9, speiling av Artskart 2.
///
/// HVORFOR DEN FINNES: en avvist post som ingen kan slå opp er stille datatap. Fram til
/// nå telte <see cref="TellendeUtfallssamler"/> avvisningene per årsak og logget et
/// sammendrag per node — nok til å se AT noe forsvant, men ikke HVA. Tre spørsmål har
/// stått ubesvarte utelukkende av den grunn: node 40s manglende post, om
/// <c>HiddenByAnnotation</c> hører til fase 10, og de 31 402 avvisningene på node 1010.
///
/// SAMLER OPP I MINNET OG SKRIVER I <see cref="FlushAsync"/>, slik grensesnittet krever:
/// metodene kalles per post, opptil 1,4 millioner ganger i en full kjøring, og kan ikke
/// gjøre IO hver gang.
///
/// TELLER OGSÅ. Sammendragsloggen fra <see cref="TellendeUtfallssamler"/> er fortsatt
/// verdt å ha — den leses i en terminal mens noden kjører, uten en spørring — så denne
/// gjør begge ting framfor at kjeden må bære to samlere.
/// </summary>
public sealed class DatabaseUtfallssamler : IImportOutcomeSink
{
    /// <summary>
    /// Kodene som gjør identiteten utroverdig. Er én av dem blant avvisningsgrunnene,
    /// prefikses <c>TentativId</c> med <c>novalid:</c> — Artskart 2s
    /// <c>RecordValidationCodesToIgnoreForTentativId</c>, uendret.
    /// </summary>
    private static readonly HashSet<RecordValidationCode> UtroverdigIdentitet =
    [
        RecordValidationCode.CollectionCodeMissing,
        RecordValidationCode.InstitutionCodeMissing,
        RecordValidationCode.InstitutionCodeNotKnown,
        RecordValidationCode.CatalogNumberIsMissing,
        RecordValidationCode.DuplicateId
    ];

    private readonly IArtsKartDbContext _context;
    private readonly TellendeUtfallssamler _teller;
    private readonly int _nodeId;
    private readonly TimeProvider _klokke;
    private readonly ILogger _logger;

    private readonly List<RejectedRecord> _avviste = [];
    private readonly List<DeletedItem> _slettede = [];

    private int _skrevneAvviste;
    private int _skrevneSlettede;

    public DatabaseUtfallssamler(
        IArtsKartDbContext context,
        int nodeId,
        TimeProvider klokke,
        ILogger logger)
    {
        _context = context;
        _nodeId = nodeId;
        _klokke = klokke;
        _logger = logger;
        _teller = new TellendeUtfallssamler(logger, nodeId);
    }

    public void RecordRejected(CacheReadItem item, ImportRecordOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(outcome);

        _teller.RecordRejected(item, outcome);

        var observasjon = outcome.Observation;
        var record = item.Record;

        // IDENTITETEN KAN VÆRE DEN SOM FEILET. Mangler katalognummeret, eller kolliderer
        // identiteten med en annen post, er ProxyId ikke til å stole på — og da skal den
        // ikke se ut som en gyldig nøkkel i loggen.
        var utroverdig = outcome.Errors.Any(x => UtroverdigIdentitet.Contains(x.ValidationCode));

        var tentativ = utroverdig
            ? "novalid:" + (observasjon.ProxyId ?? item.ProxyId)
            : observasjon.ProxyId ?? item.ProxyId;

        var institusjon = Foerste(observasjon.InstitutionCode, record?.InstitutionCode);
        var samling = Foerste(observasjon.CollectionCode, record?.CollectionCode);

        var avvist = new RejectedRecord
        {
            // Gid lages av de fire identitetsfeltene, som i Artskart 2s GenerateId().
            Gid = Kutt(DarwinCoreHelper.CleanDarwinCoreId(
                record?.InstitutionCode, record?.CollectionCode,
                record?.CatalogNumber, record?.OccurrenceID), 400),
            RecordId = Kutt(item.ProxyId, 400),
            TentativId = Kutt(tentativ, 400),
            SourceDataId = _nodeId,
            InstitutionCode = Kutt(institusjon, 100),
            CollectionCode = Kutt(samling, 200),

            // Artskart 2 bruker observasjonens DateTimeRecordImported. Er den ikke satt —
            // posten kan ha blitt avvist før det steget — faller vi tilbake på nå.
            DatetimeRecordProsessed = observasjon.DateTimeRecordImported == default
                ? _klokke.GetUtcNow().UtcDateTime
                : observasjon.DateTimeRecordImported
        };

        // ÉN RAD PER AVVISNINGSGRUNN. Kjeden stopper ved første avvisning i en fase, så
        // det er oftest én — unntaket er den parallelle fasen, der alle steg kjører
        // ferdig før posten avvises.
        foreach (var feil in outcome.Errors)
        {
            avvist.ProcessRecordResults.Add(new ProcessRecordResult
            {
                ValidationCode = (int)feil.ValidationCode,
                NotificationCode = (int)feil.NotificationCode,
                ErrorContext = Kutt(feil.ErrorContext, 400)
            });
        }

        // EN AVVISNING UTEN GRUNN ER ET HULL I PORTEN, og den skal lagres som nettopp
        // det framfor å bli en rad uten forklaring. Telleren logger den også.
        if (avvist.ProcessRecordResults.Count == 0)
        {
            avvist.ProcessRecordResults.Add(new ProcessRecordResult
            {
                ValidationCode = (int)RecordValidationCode.Error,
                NotificationCode = (int)RecordNotificationCode.Ok,
                ErrorContext = "avvist uten feilkode - hull i porten"
            });
        }

        _avviste.Add(avvist);
    }

    /// <summary>
    /// Cache-raden kunne ikke pakkes ut. Da finnes ingen observasjon og ingen
    /// valideringskode, men posten skal likevel være gjenfinnbar — det er den mest
    /// stille formen for tap.
    /// </summary>
    public void RecordMalformed(CacheReadItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        _teller.RecordMalformed(item);

        var avvist = new RejectedRecord
        {
            Gid = Kutt(item.ProxyId, 400),
            RecordId = Kutt(item.ProxyId, 400),
            TentativId = "novalid:" + Kutt(item.ProxyId, 392),
            SourceDataId = _nodeId,
            InstitutionCode = string.Empty,
            CollectionCode = string.Empty,
            DatetimeRecordProsessed = _klokke.GetUtcNow().UtcDateTime
        };

        avvist.ProcessRecordResults.Add(new ProcessRecordResult
        {
            ValidationCode = (int)RecordValidationCode.Error,
            NotificationCode = (int)RecordNotificationCode.Ok,
            ErrorContext = string.IsNullOrWhiteSpace(item.Error)
                ? "cache-raden kunne ikke pakkes ut"
                : Kutt(item.Error, 400)
        });

        _avviste.Add(avvist);
    }

    /// <summary>
    /// Posten er slettet i cachen. <c>ReplicationId</c> bærer nodenummeret, som i
    /// Artskart 2.
    /// </summary>
    public void RecordDeleted(CacheReadItem item, string proxyId)
    {
        ArgumentNullException.ThrowIfNull(item);

        _teller.RecordDeleted(item, proxyId);

        _slettede.Add(new DeletedItem
        {
            RecordId = Kutt(proxyId, 255),
            TimeStamp = _klokke.GetUtcNow().UtcDateTime,
            ReplicationId = _nodeId
        });
    }

    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        if (_avviste.Count == 0 && _slettede.Count == 0) return;

        // EGEN SAVE, UTENFOR IMPORTENS TRANSAKSJON. Avvisningsloggen er observasjon og
        // ikke data: feiler den, skal ikke runden rulles tilbake — og lykkes runden,
        // skal loggen stå selv om noe annet senere går galt.
        _context.Set<RejectedRecord>().AddRange(_avviste);
        _context.Set<DeletedItem>().AddRange(_slettede);

        await _context.SaveChangesAsync(cancellationToken);

        _skrevneAvviste += _avviste.Count;
        _skrevneSlettede += _slettede.Count;

        _avviste.Clear();
        _slettede.Clear();
    }

    /// <summary>
    /// Sammendraget per node, pluss hva som ble skrevet. Kalles én gang, etter at noden
    /// er ferdig.
    /// </summary>
    public void LoggSammendrag()
    {
        _teller.LoggSammendrag();

        if (_skrevneAvviste == 0 && _skrevneSlettede == 0) return;

        _logger.LogInformation(
            "Node {Node}: {Avviste} avvisninger og {Slettede} slettinger er lagret. "
            + "Slaa dem opp med: SELECT * FROM dbo.RejectedRecord r "
            + "JOIN dbo.ProcessRecordResult p ON p.RejectedRecord_Id = r.Id "
            + "WHERE r.SourceDataId = {Node2}",
            _nodeId, _skrevneAvviste, _skrevneSlettede, _nodeId);
    }

    private static string? Foerste(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) ? a : b;

    /// <summary>
    /// Kolonnene er <c>NOT NULL</c> med fast lengde, og en avvisning skal ikke kunne
    /// felle sin egen logging. Derfor kuttes verdiene her framfor at
    /// <c>SaveChanges</c> feiler på en post vi nettopp konstaterte var ødelagt.
    ///
    /// GRENSENE ER TEGN, IKKE BYTE, og det er en felle: <c>sys.columns.max_length</c>
    /// oppgir BYTE for <c>nvarchar</c>, så 800 der betyr 400 tegn. Grensene her sto
    /// først med byteverdiene, altså dobbelt så romslige som kolonnene — og
    /// in-memory-provideren i enhetstestene håndhever ikke lengder, så det ville
    /// først slått til ved første ekte import.
    ///
    ///     RejectedRecord.Gid, RecordId, TentativId      400 tegn
    ///     RejectedRecord.InstitutionCode                100
    ///     RejectedRecord.CollectionCode                 200
    ///     ProcessRecordResult.ErrorContext              400
    ///     DeletedItem.RecordId                          255
    ///
    /// <c>ErrorContext</c> er dessuten alt kuttet til 400 av
    /// <see cref="ImportRecordResult"/>; kuttet her er et bakstopp, ikke den primære
    /// grensen.
    /// </summary>
    private static string Kutt(string? verdi, int maks) =>
        string.IsNullOrEmpty(verdi) ? string.Empty
        : verdi.Length <= maks ? verdi : verdi[..maks];
}

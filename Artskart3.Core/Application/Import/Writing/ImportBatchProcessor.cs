using System.Diagnostics;
using Artskart3.Core.Application.Import.Models;
using Microsoft.Extensions.Logging;

namespace Artskart3.Core.Application.Import.Writing;

/// <summary>
/// Kjører én node fra ende til ende: leser cachen, tolker hver post, samler dem opp, og
/// skriver en runde når bunten er full.
///
/// DET ER HER DE TRE DELENE MØTES. <c>CacheRecordReader</c> leverer poster,
/// <see cref="ImportRecordProcessor"/> tolker dem, og <see cref="IObservationWriter"/>
/// skriver dem. Denne klassen eier rekkefølgen og buntingen, og ingenting annet.
///
/// LIGGER I CORE, IKKE I WORKERS — samme begrunnelse som for stegkjeden: alt den
/// trenger er abstraksjoner Core eier, og da kan den enhetstestes med falske lesere og
/// skrivere i stedet for en database. Workers eier jobbregistrering og
/// <c>ImportState</c>.
///
/// STEGKJEDEN BYGGES PER NODE, og det er grunnen til fabrikken i konstruktøren:
/// <c>ImportCheckUniqueIdStep</c> og <c>ImportRecordIdStep</c> har tilstand som hører
/// til én nodekjøring. En gjenbrukt kjede ville avvist poster som dubletter på tvers av
/// noder.
///
/// LOKALITETSBUFFERET DELES PÅ TVERS AV NODER. Nøkkelen bærer nodenummeret for alle
/// noder unntatt 1010, så treffene kommer stort sett innenfor én node — men bufferet
/// koster ingenting å beholde, og for 1010 er gjenbruken reell. Det er ikke trådtrygt,
/// og importkøen har én arbeider, som i Artskart 2.
///
/// GJENOPPTAKELSE GÅR GJENNOM <see cref="IImportProgressSink"/>, som kalles etter hver
/// publiserte runde. Sammen med <c>CacheReadOptions.StartAfterCacheRowId</c> gjør det en
/// avbrutt node til en node som fortsetter. <see cref="IImportOutcomeSink"/> tar imot de
/// avviste og slettede postene. <c>ImportState</c> og feilhåndteringen hører fortsatt
/// til fase 9.
/// </summary>
public class ImportBatchProcessor
{
    private readonly ICacheRecordReader _leser;
    private readonly IObservationWriter _skriver;
    private readonly Func<ImportRecordProcessor> _kjedefabrikk;
    private readonly ILogger<ImportBatchProcessor> _logger;
    private readonly IImportOutcomeSink? _utfall;
    private readonly IImportProgressSink? _framdrift;
    private readonly LocationIdCache _lokalitetsbuffer;

    /// <summary>
    /// Spørres mellom to runder, aldri inne i en. En node på 38,8 millioner poster
    /// kjører i over et døgn, og et hardt drap koster da den runden som var underveis —
    /// her stopper kjøringen i stedet på et punkt der alt er publisert og vannmerket
    /// står riktig.
    /// </summary>
    private readonly Func<bool>? _stoppForespurt;

    public ImportBatchProcessor(
        ICacheRecordReader leser,
        IObservationWriter skriver,
        Func<ImportRecordProcessor> kjedefabrikk,
        ILogger<ImportBatchProcessor> logger,
        IImportOutcomeSink? utfall = null,
        IImportProgressSink? framdrift = null,
        LocationIdCache? lokalitetsbuffer = null,
        Func<bool>? stoppForespurt = null)
    {
        _leser = leser;
        _skriver = skriver;
        _kjedefabrikk = kjedefabrikk;
        _logger = logger;
        _utfall = utfall;
        _framdrift = framdrift;
        _lokalitetsbuffer = lokalitetsbuffer ?? new LocationIdCache();
        _stoppForespurt = stoppForespurt;
    }

    public async Task<ImportNodeResult> RunAsync(
        ImportNodeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.BatchSize < 1) throw new ArgumentOutOfRangeException(nameof(request));

        var nodeId = request.Settings.NodeId;
        var klokke = Stopwatch.StartNew();
        var kjede = _kjedefabrikk();
        var bunt = new ImportBatch();
        var stoppet = false;
        var telling = new Telling();

        _logger.LogInformation(
            "Starter node {Node}{Inkrementelt}, bunter på {Bunt} poster",
            nodeId,
            request.Read.ChangedAfter is null ? " (full)" : $" (endret etter {request.Read.ChangedAfter:O})",
            request.BatchSize);

        await foreach (var post in _leser.ReadNodeAsync(nodeId, request.Read, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();

            telling.Lest++;

            if (post.IsMalformed)
            {
                telling.Ødelagte++;
                _utfall?.RecordMalformed(post);

                continue;
            }

            var record = post.Record!;

            // Overstyringene settes her, før kjeden — samme sted som i Artskart 2.
            request.Overrides.ApplyTo(record);

            var utfall = kjede.Process(record, request.Settings);

            switch (utfall.Status)
            {
                case ImportRecordStatus.Imported:
                    telling.Importerte++;
                    bunt.Add(utfall.Observation, _lokalitetsbuffer);
                    telling.Merk(post, record);
                    break;

                case ImportRecordStatus.Rejected:
                    telling.Avviste++;
                    _utfall?.RecordRejected(post, utfall);
                    break;

                case ImportRecordStatus.Deleted:
                    telling.Slettede++;
                    _utfall?.RecordDeleted(post, utfall.Observation.ProxyId!);

                    // IDENTITETEN BLIR MED I BUNTEN, slik at raden faktisk fjernes fra
                    // index i rundens transaksjon. For dette ble den bare talt opp, og
                    // en post som var fjernet i kilden ble staaende i index for alltid.
                    bunt.AddDeleted(utfall.Observation.ProxyId!);
                    break;

                case ImportRecordStatus.DeletedWithoutIdentity:
                    telling.SlettedeUtenIdentitet++;
                    break;

                default:
                    throw new InvalidOperationException($"Ukjent utfall {utfall.Status}.");
            }

            if (bunt.TotalCount >= request.BatchSize)
            {
                await Publiser(nodeId, bunt, telling, cancellationToken);

                // STOPPUNKTET LIGGER HER OG INGEN ANDRE STEDER: runden er publisert,
                // bunten er tom og vannmerket er skrevet. Stopper vi her, er det
                // ingenting halvgjort å rydde opp i.
                if (_stoppForespurt?.Invoke() == true)
                {
                    stoppet = true;

                    _logger.LogInformation(
                        "Node {Node}: stopp bedt om — stanser etter runde {Runde}, "
                        + "{Lest} poster lest så langt.",
                        nodeId, telling.Runder, telling.Lest);

                    break;
                }
            }
        }

        // Halen. En node med færre poster enn bunten har bare denne.
        await Publiser(nodeId, bunt, telling, cancellationToken);

        // AVSLUTTENDE TØMMING, UAVHENGIG AV RUNDER.
        //
        // `Publiser` returnerer tidlig på en tom bunt, og `FlushAsync` ligger inne i
        // den. Avvises ALT, publiseres ingen runde — og da ble utfallene aldri
        // tømt. Målt på node 220, 9. november 2026: 1 515 poster avvist, `Runder 0`,
        // og avvisningsgrunnene forsvant selv med en oppsamler koblet inn.
        //
        // Det er nettopp noden der alt avvises som trenger årsakene mest, så
        // tømmingen kan ikke henge på at noe ble skrevet.
        if (_utfall is not null) await _utfall.FlushAsync(cancellationToken);

        klokke.Stop();

        var resultat = new ImportNodeResult(
            nodeId,
            telling.Lest,
            telling.Importerte,
            telling.Avviste,
            telling.Slettede,
            telling.SlettedeUtenIdentitet,
            telling.Ødelagte,
            telling.Runder,
            telling.Lokaliteter,
            klokke.Elapsed,
            stoppet,
            telling.SisteTrackInfoDateImported,
            telling.SisteKatalognummer,
            telling.SisteDateLastModified);

        _logger.LogInformation(
            "Node {Node} ferdig: {Lest} lest, {Importerte} importert, {Avviste} avvist, "
            + "{Slettede} slettet, {Ødelagte} ødelagte, {Runder} runder på {Sekunder} s "
            + "(lokalitetsbuffer: {Treff} treff, {Bom} bom)",
            nodeId,
            telling.Lest,
            telling.Importerte,
            telling.Avviste,
            telling.Slettede,
            telling.Ødelagte,
            telling.Runder,
            Math.Round(klokke.Elapsed.TotalSeconds, 1),
            _lokalitetsbuffer.Hits,
            _lokalitetsbuffer.Misses);

        return resultat;
    }

    /// <summary>
    /// Skriver bunten og tømmer den. En tom bunt gjør ingenting — det er billigere enn
    /// å la kalleren huske å sjekke.
    /// </summary>
    private async Task Publiser(
        int nodeId,
        ImportBatch bunt,
        Telling telling,
        CancellationToken cancellationToken)
    {
        // TotalCount, ikke Count: en runde med bare slettinger er ikke tom.
        if (bunt.TotalCount == 0) return;

        PublishResult resultat;

        try
        {
            resultat = await _skriver.PublishAsync(bunt, _lokalitetsbuffer, cancellationToken);
        }
        catch (DuplicateIdentityException feil)
        {
            // EN KOLLISJON SKAL IKKE FELLE NODEN.
            //
            // MÅLT PÅ NODE 106, 10. november 2026: to poster med katalognumrene
            // `AM-334ae-2012` og `AM-334æ-2012` — to FORSKJELLIGE observasjoner — får
            // samme identitet fordi `æ` er en ekspansjon av `ae` i gullbasens
            // kollasjon. Vakten kastet, publiseringen rullet tilbake, og alle 367
            // postene i noden gikk tapt på grunn av de to. Artskart 2 skrev 352 uten å
            // nevne noe.
            //
            // Nå tas den tapende posten ut og runden publiseres på nytt, så de øvrige
            // går inn. Ingenting er skrevet når vi kommer hit — sjekken ligger før
            // transaksjonen i skriveren.
            //
            // FORSKJELLEN SKAL IKKE FORSVINNE. Begge byteformene står i meldingen, og
            // den logges på Warning fordi det er nivået gullsett-testen fanger. Det var
            // nettopp slik paret ble funnet. En post som slippes her er et tap, og et
            // tap skal være sporbart.
            //
            // I PRODUKSJON OPPSTÅR DETTE IKKE. Der er kollasjonen
            // `Danish_Norwegian_CI_AS`, og da er `æ` en egen bokstav. Se
            // ForskjellerAK2OgAK3.md kapittel 7d og 7h.
            var fjernet = bunt.Fjern(feil.Losers);

            _logger.LogWarning(
                "Node {Node}: {Fjernet} post(er) sluppet fordi databasen ikke kan skille "
                + "identitetene fra hverandre. {Detaljer}",
                nodeId,
                fjernet,
                feil.Description);

            // Traff ingen, er bunten og databasen uenige om hva som ligger der, og da
            // er det ikke vår kollisjon å rette opp.
            if (fjernet == 0) throw;

            telling.Importerte -= fjernet;
            telling.Avviste += fjernet;

            // Her er Count riktig: kollisjonsryddingen fjerner OBSERVASJONER, og er
            // det ingen igjen, er det ingenting aa skrive paa nytt. Eventuelle
            // slettinger ble publisert av forsoket som feilet, eller rulles tilbake
            // med det.
            if (bunt.Count == 0)
            {
                bunt.Clear();

                return;
            }

            resultat = await _skriver.PublishAsync(bunt, _lokalitetsbuffer, cancellationToken);
        }

        telling.Runder++;
        telling.Lokaliteter += resultat.Locations;

        // Avviste og slettede poster skrives sammen med runden de hører til, slik at en
        // avbrutt kjøring etterlater et sammenhengende bilde.
        if (_utfall is not null) await _utfall.FlushAsync(cancellationToken);

        if (_framdrift is not null)
        {
            await _framdrift.RoundPublishedAsync(
                new ImportRoundSummary(
                    telling.Runder,
                    resultat.Observations,
                    resultat.Locations,
                    resultat.Elapsed,
                    telling.SisteCacheRowId,
                    telling.SisteTrackInfoDateImported,
                    telling.SisteKatalognummer,
                    telling.SisteDateLastModified),
                cancellationToken);
        }

        bunt.Clear();
    }

    /// <summary>
    /// Tellingene og vannmerkene for én nodekjøring.
    /// </summary>
    private sealed class Telling
    {
        public int Lest { get; set; }

        public int Importerte { get; set; }

        public int Avviste { get; set; }

        public int Slettede { get; set; }

        public int SlettedeUtenIdentitet { get; set; }

        public int Ødelagte { get; set; }

        public int Runder { get; set; }

        public int Lokaliteter { get; set; }

        public int SisteCacheRowId { get; private set; }

        public DateTime? SisteTrackInfoDateImported { get; private set; }

        public string? SisteKatalognummer { get; private set; }

        public DateTime? SisteDateLastModified { get; private set; }

        /// <summary>
        /// Flytter vannmerket. BARE IMPORTERTE POSTER TELLER: står vannmerket forbi en
        /// post som ble avvist, og avvisningen skyldtes noe forbigående, ville posten
        /// aldri blitt forsøkt igjen.
        /// </summary>
        public void Merk(CacheReadItem post, CacheRecord record)
        {
            SisteCacheRowId = post.CacheRowId;
            SisteTrackInfoDateImported = record.TrackInfoDateImported;
            SisteKatalognummer = record.CatalogNumber;
            SisteDateLastModified = record.DateLastModified;
        }
    }
}

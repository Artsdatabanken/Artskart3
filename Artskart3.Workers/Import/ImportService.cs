using System.Diagnostics;
using Artskart3.Core.Application.Import.Annotations;
using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Models;
using Artskart3.Core.Application.Import.Writing;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Artskart3.Workers.Import;

/// <summary>
/// Orkestrering: leser cache → prosesserer → skriver til index.
///
/// ÉN NODE OM GANGEN. <c>ImportNodeAsync</c> kjører én node fra ende til ende,
/// og <see cref="ImportActiveNodesAsync"/> går gjennom dem etter tur. Importkøen har
/// én arbeider, som i Artskart 2, så ingenting her er trådtrygt og ingenting skal
/// kjøre parallelt.
///
/// LESESTIEN FRA FASE 1 LIGGER FORTSATT HER. <see cref="ReadNodeAsync"/> leser og
/// teller uten å skrive, og den er fremdeles den billigste måten å se om cachen svarer
/// som forventet.
///
/// TILSTANDEN STYRER MODUSEN. <see cref="ImportActiveNodesAsync"/> leser
/// <c>ImportState</c> per node og lar <see cref="ImportModeSelector"/> avgjøre om noden
/// skal leses helt eller fra vannmerket, og om slettemerkede poster skal hoppes over.
/// Utfallet skrives tilbake etter hver fullført node.
///
/// AVVISTE OG SLETTEDE POSTER LAGRES. <see cref="DatabaseUtfallssamler"/> skriver dem
/// til <c>RejectedRecord</c>, <c>ProcessRecordResult</c> og <c>DeletedItem</c> — samme
/// tabeller Artskart 2 bruker — og teller dem i tillegg. En post som forsvinner er
/// dermed gjenfinnbar, og det var hele grunnen til at tabellene finnes.
/// </summary>
public class ImportService
{
    private readonly ICacheRecordReader _cacheRecordReader;
    private readonly IDataSourceRegistry _dataSources;
    private readonly ImportStepChainFactory _kjedefabrikk;
    private readonly IObservationWriter _skriver;
    private readonly IOrganizationCreator _organisasjonsoppretter;
    private readonly IReferenceVariantWriter _variantskriver;
    private readonly IArtsKartDbContext _context;
    private readonly IImportStateStore _tilstand;
    private readonly IImportLogStore _kjøringslogg;
    private readonly IProcessedRecordIndex _uendretIndeks;
    private readonly ImportOptions _innstillinger;
    private readonly TimeProvider _klokke;
    private readonly ILogger<ImportService> _logger;
    private readonly ILogger<ImportBatchProcessor> _prosessorlogger;

    /// <summary>
    /// Annotasjonene, eller null. VALGFRI MED VILJE: fase 10 er ikke i drift, og en
    /// import uten annotasjoner er en gyldig kjoring. Registreres kilden, slaas de paa.
    /// </summary>
    private readonly IAnnotationSource? _annotasjonskilde;

    /// <summary>
    /// Deles på tvers av nodene i én kjøring. Nøkkelen bærer nodenummeret for alle
    /// noder unntatt 1010, så treffene kommer stort sett innenfor én node — men
    /// bufferet koster ingenting å beholde.
    /// </summary>
    private readonly LocationIdCache _lokalitetsbuffer = new();

    public ImportService(
        ICacheRecordReader cacheRecordReader,
        IDataSourceRegistry dataSources,
        ImportStepChainFactory kjedefabrikk,
        IObservationWriter skriver,
        IOrganizationCreator organisasjonsoppretter,
        IReferenceVariantWriter variantskriver,
        IArtsKartDbContext context,
        IImportStateStore tilstand,
        IImportLogStore kjøringslogg,
        IProcessedRecordIndex uendretIndeks,
        ImportOptions innstillinger,
        TimeProvider klokke,
        ILogger<ImportService> logger,
        ILogger<ImportBatchProcessor> prosessorlogger,
        IAnnotationSource? annotasjonskilde = null)
    {
        _tilstand = tilstand;
        _kjøringslogg = kjøringslogg;
        _uendretIndeks = uendretIndeks;
        _cacheRecordReader = cacheRecordReader;
        _dataSources = dataSources;
        _kjedefabrikk = kjedefabrikk;
        _skriver = skriver;
        _organisasjonsoppretter = organisasjonsoppretter;
        _variantskriver = variantskriver;
        _context = context;
        _innstillinger = innstillinger;
        _klokke = klokke;
        _logger = logger;
        _prosessorlogger = prosessorlogger;
        _annotasjonskilde = annotasjonskilde;
    }

    /// <summary>
    /// Utgivertypen, slik <c>EfOrganizationRegistry</c> definerer den.
    /// </summary>
    private const int UtgiverType = 1;

    /// <summary>
    /// Nekter å importere når utgiverregisteret er tomt.
    ///
    /// HVORFOR DENNE VAKTEN FINNES. <c>ImportRecordIdStep</c> slår opp utgiveren på
    /// institusjonskoden og avviser posten med <c>InstitutionCodeNotKnown</c> om den ikke
    /// finnes. Importen kan ikke opprette en utgiver — <c>IOrganizationCreator</c> lager
    /// bare datasett under en som alt eksisterer. Er registeret tomt, avvises derfor
    /// HVER post, kjøringen bruker full tid, og Hangfire melder «Succeeded».
    ///
    /// Målt: node 387 ga 0 importerte og 2 921 avviste, alle med kontekst «TROM» — fordi
    /// <c>OrganizationMirror:RefreshBeforeImport</c> ikke var satt. Det tok tre kjøringer
    /// å finne, nettopp fordi ingenting feilet. En tom tabell er en oppsettsfeil, og den
    /// skal stoppe før 38 millioner poster leses, ikke etterpå.
    ///
    /// ALIASENE ADVARES OM, MEN STOPPER IKKE. Et tomt aliasregister gjør bare postene med
    /// en HISTORISK kode borte, ikke alle — kjøringen er delvis nyttig, i motsetning til
    /// en uten utgivere. Det fatale tilfellet er alt dekket: <c>ImportJob.SpeilAliasene</c>
    /// kaster hvis speilingen feiler mot en tom tabell.
    /// </summary>
    private async Task KrevUtgiverregisterAsync(CancellationToken cancellationToken)
    {
        var utgivere = await _context.Set<Organization>()
            .CountAsync(
                x => x.OrganizationTypeId == UtgiverType && x.Code != null && x.Code != "",
                cancellationToken);

        KrevUtgivere(utgivere);

        var aliaser = await _context.Set<OrganizationAlias>().CountAsync(cancellationToken);

        AdvarOmTommeAliaser(utgivere, aliaser, _logger);
    }

    /// <summary>
    /// Advarselen om tomt aliasregister. Skilt ut for å kunne testes uten å tråde hele
    /// <see cref="ImportService"/> sine avhengigheter.
    /// </summary>
    /// <param name="utgivere">Antall utgivere med kode i basen.</param>
    /// <param name="aliaser">Antall aliaser i basen.</param>
    /// <param name="logger">Loggeren advarselen skrives til.</param>
    public static void AdvarOmTommeAliaser(int utgivere, int aliaser, ILogger logger)
    {
        if (aliaser > 0) return;

        logger.LogWarning(
            "Aliasregisteret er tomt ({Utgivere} utgivere finnes). Poster med en "
            + "historisk institusjonskode vil avvises med InstitutionCodeNotKnown og "
            + "forsvinne. Kjør aliasspeilingen hvis det ikke er tilsiktet.",
            utgivere);
    }

    /// <summary>
    /// Advarer når <see cref="ImportOptions.Nodes"/> holder aktive noder utenfor
    /// kjøringen. De står ellers stille uten at noe sier fra: node 459 sto i en uke
    /// fordi en glemt miljøvariabel begrenset kjøringen til node 1010.
    /// </summary>
    /// <param name="valgte">Nodene i overstyringen.</param>
    /// <param name="aktive">Nodene som ikke er merket slettet i <c>DataSource</c>.</param>
    /// <param name="logger">Loggeren advarselen skrives til.</param>
    public static void AdvarOmNodeoverstyring(
        IReadOnlyCollection<int> valgte, IReadOnlyCollection<int> aktive, ILogger logger)
    {
        var utenfor = aktive.Except(valgte).Count();

        if (utenfor == 0) return;

        logger.LogWarning(
            "Import:Nodes begrenser kjøringen til {Valgte} noder. {Utenfor} av {Aktive} aktive "
            + "noder hoppes over og får ikke nye data. Fjern overstyringen hvis det ikke er tilsiktet.",
            valgte.Count,
            utenfor,
            aktive.Count);
    }

    /// <summary>
    /// Regelen for tomt utgiverregister. Skilt ut av samme grunn som
    /// <see cref="AdvarOmTommeAliaser"/>: vakten er billig å teste, og den kostet tre
    /// kjøringer å oppdage da den ikke fantes.
    /// </summary>
    /// <param name="utgivere">Antall utgivere med kode i basen.</param>
    /// <exception cref="InvalidOperationException">Når registeret er tomt.</exception>
    public static void KrevUtgivere(int utgivere)
    {
        if (utgivere > 0) return;

        throw new InvalidOperationException(
            "Utgiverregisteret er tomt: ingen rader i dbo.Organization har "
            + $"OrganizationTypeId = {UtgiverType} og en kode. Importen ville avvist "
            + "hver post med InstitutionCodeNotKnown. Kjør organisasjonsspeilingen "
            + "først — sett OrganizationMirror:RefreshBeforeImport og "
            + "ConnectionStrings:AreaSourceIndex.");
    }

    /// <summary>
    /// Kjører nodene i <see cref="ImportOptions.Nodes"/>, eller alle som ikke er merket
    /// slettet i <c>DataSource</c>.
    ///
    /// EN NODE SOM FEILER STOPPER IKKE DE ANDRE. Feilhåndteringen per node — og
    /// <c>FailCount</c>, som deaktiverer en kilde etter hver femte feil — hører til
    /// fase 9; her logges feilen og neste node tas.
    ///
    /// KREVER ET UTGIVERREGISTER, men først når det finnes noder å importere — se
    /// <see cref="KrevUtgivere"/>.
    /// </summary>
    public async Task<IReadOnlyList<ImportNodeResult>> ImportActiveNodesAsync(
        CancellationToken cancellationToken)
    {
        var start = _klokke.GetUtcNow().UtcDateTime;

        // Navnene brukes bare i kjøringsloggen, der Artskart 2 skriver DataSourceName på
        // en node som feilet. Er nodene overstyrt, er de ikke hentet, og da står navnet
        // tomt framfor at vi gjør et ekstra oppslag for en loggkolonne.
        var navn = new Dictionary<int, string?>();

        int[] noder;

        if (_innstillinger.Nodes.Length > 0)
        {
            noder = _innstillinger.Nodes;

            var aktive = await _dataSources.ActiveNodesAsync(cancellationToken);

            AdvarOmNodeoverstyring(noder, [.. aktive.Select(x => x.NodeId)], _logger);
        }
        else
        {
            var aktive = await _dataSources.ActiveNodesAsync(cancellationToken);

            noder = [.. aktive.Select(x => x.NodeId)];

            foreach (var node in aktive)
            {
                navn[node.NodeId] = node.Name;
            }
        }

        if (noder.Length == 0)
        {
            _logger.LogWarning(
                "Ingen noder å importere. DataSource-tabellen er tom, og den fylles av speilingen "
                + "fra Artskart 2 (plan 4.9.2) — ikke av importen.");

            return [];
        }

        // ETTER NODELISTEN, IKKE FOER. En kjoering uten noder aa importere trenger
        // ingen utgivere, og vakten skal ikke gjoere en lovlig tomgangskjoering til en
        // feil.
        await KrevUtgiverregisterAsync(cancellationToken);

        _logger.LogInformation("Importerer {Antall} noder: {Noder}", noder.Length, string.Join(", ", noder));

        var resultater = new List<ImportNodeResult>();
        var feilede = new List<ImportNodeFailure>();

        foreach (var nodeId in noder)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                // MODUSEN VELGES HER, IKKE AV KALLEREN. Tidligere sto `changedAfter: null`
                // rett her, så hver kjøring — også den nattlige — var en full reimport av
                // alle aktive noder. Nå kommer vannmerket fra ImportState, og den første
                // kjøringen av en node er den eneste som leser alt.
                var tilstand = await _tilstand.HentAsync(nodeId, cancellationToken);
                var valg = ImportModeSelector.Velg(tilstand, _innstillinger.SkipDeletedRecords);

                if (!valg.Kjør)
                {
                    _logger.LogWarning("Node {Node}: {Begrunnelse}", nodeId, valg.Begrunnelse);
                    continue;
                }

                resultater.Add(await ImportNodeWithModeAsync(nodeId, valg, cancellationToken));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception feil)
            {
                // FEILEN LAGRES FØR VI GÅR VIDERE, og den egne try-en rundt er med fordi
                // en database som nettopp feilet godt kan feile på skrivingen også. Da
                // skal den opprinnelige feilen fortsatt være den som logges.
                try
                {
                    await _tilstand.LagreFeilAsync(nodeId, feil.Message, cancellationToken);
                }
                catch (Exception lagringsfeil)
                {
                    _logger.LogError(lagringsfeil,
                        "Node {Node}: klarte ikke lagre feiltilstanden.", nodeId);
                }

                _logger.LogError(feil, "Node {Node} feilet. Fortsetter med neste.", nodeId);

                feilede.Add(new ImportNodeFailure(
                    nodeId,
                    navn.GetValueOrDefault(nodeId),
                    feil.Message,
                    _klokke.GetUtcNow().UtcDateTime));
            }
        }

        _logger.LogInformation(
            "Kjøringen er ferdig: {Noder} av {Totalt} noder gikk gjennom, {Importerte} poster importert, "
            + "{Avviste} avvist",
            resultater.Count,
            noder.Length,
            resultater.Sum(x => x.Imported),
            resultater.Sum(x => x.Rejected));

        // ETTER TELLINGEN, FØR RETUR. Loggen hører til kjøringen og ikke til etterarbeidet
        // — Artskart 2s Runtime måler importen, ikke vedlikeholdet som følger etter.
        await _kjøringslogg.LagreAsync(
            new ImportRunLog(start, _klokke.GetUtcNow().UtcDateTime, noder, resultater, feilede),
            cancellationToken);

        return resultater;
    }

    /// <summary>
    /// Kjører én node fra cache til index.
    /// </summary>
    /// <param name="nodeId">Noden.</param>
    /// <param name="changedAfter">
    /// Vannmerke for inkrementell lesing: bare poster endret etter dette tas med.
    /// <c>null</c> leser hele noden. Fra fase 9 kommer verdien fra
    /// <c>ImportState.TrackDateOfLastRecordProcessed</c>.
    /// </param>
    /// <param name="cancellationToken">Avbrytes mellom poster, ikke midt i en runde.</param>
    public Task<ImportNodeResult> ImportNodeAsync(
        int nodeId,
        DateTime? changedAfter,
        CancellationToken cancellationToken) =>
        ImportNodeWithModeAsync(
            nodeId,
            // EN HÅNDKJØRT NODE FØLGER KALLERENS VANNMERKE, ikke ImportState. Den finnes
            // for Hangfire-dashbordet og for feilsøking: «les denne noden fra denne
            // datoen» skal betyre nettopp det. Sletteflagget utledes likevel, for det er
            // aldri riktig å hoppe over slettemerkede poster på en inkrementell lesing.
            new ImportModeDecision(
                Kjør: true,
                ChangedAfter: changedAfter,
                HoppOverSlettede: changedAfter is null && _innstillinger.SkipDeletedRecords,
                Begrunnelse: changedAfter is null
                    ? "manuell kjoring: full lesing"
                    : $"manuell kjoring: endret etter {changedAfter:O}",
                Gjenopptakbar: false),
            cancellationToken);

    /// <summary>
    /// Kjører én node med en ferdig valgt modus, og skriver <c>ImportState</c> etterpå.
    /// </summary>
    public async Task<ImportNodeResult> ImportNodeWithModeAsync(
        int nodeId,
        ImportModeDecision valg,
        CancellationToken cancellationToken)
    {
        var changedAfter = valg.ChangedAfter;
        var konfig = await _dataSources.ByNodeIdAsync(nodeId, cancellationToken)
                     ?? throw new InvalidOperationException(
                         $"Node {nodeId} finnes ikke i DataSource. Registeret fylles av speilingen "
                         + "fra Artskart 2 (plan 4.9.2).");

        var motorId = await HentProsessmotorId(cancellationToken);
        var nå = _klokke.GetUtcNow().UtcDateTime;

        _logger.LogInformation(
            "Node {Node} ({Navn}): motor {Motor}, {Modus}, {Overstyringer} feltoverstyringer, "
            + "oppretter organisasjoner: {Oppretter}",
            nodeId,
            konfig.Name ?? "uten navn",
            motorId,
            valg.Begrunnelse,
            konfig.PropertyOverrides.Count,
            _innstillinger.CreateMissingOrganizations);

        // ANNOTASJONENE HENTES PER NODE, og matcheren bygges én gang for hele
        // nodekjøringen — ikke per runde. Den indekserer datasettets annotasjoner på
        // ProxyId ved oppbygging, og det globale settet er 5 405 annotasjoner; å bygge
        // det om for hver bunt på 250 000 poster er bortkastet.
        //
        // Er kilden ikke registrert, kjører importen uten annotasjoner. Det er riktig
        // standard: fase 10 er ikke i drift, og gullsettriggen slår den på med vilje.
        var annotasjoner = await ByggAnnotasjonsmatcherAsync(nodeId, konfig.GbifDataSetId, cancellationToken);

        // UTFALLSSAMLEREN LAGRER AVVISNINGENE, og teller dem.
        //
        // Her sto `utfall: null` en gang, og da ble avvisningsgrunnene kastet. Maalt
        // 9. november 2026: 110 av 446 noder i paritetsriggen endte med at A3 skrev
        // null observasjoner mens A2 skrev noe — og paa node 220 avviste A3 alle
        // 1 515 levende poster uten at noen aarsak sto noe sted.
        //
        // Deretter sto den paa TellendeUtfallssamler, som logget et sammendrag per
        // aarsak: nok til aa se AT noe forsvant, ikke HVA. Na skriver
        // DatabaseUtfallssamler til RejectedRecord, ProcessRecordResult og DeletedItem,
        // og teller i tillegg — sammendraget er fortsatt verdt aa ha, fordi det leses i
        // en terminal mens noden kjorer, uten en sporring.
        var utfallssamler = new DatabaseUtfallssamler(_context, nodeId, _klokke, _prosessorlogger);

        // GJENOPPTAKELSE GJELDER BEGGE STIENE. Den fulle lesingen gjenopptas etter en
        // rad-id, den inkrementelle etter paret (tidsstempel, rad-id), som er rekkefølgen
        // den leser i. Node 40 hadde 390 000 rader å lese inkrementelt og mistet alt to
        // ganger på et nettverksbrudd i andre runde.
        var inkrementelt = changedAfter is not null;

        var gjenopptak = valg.Gjenopptakbar
            ? await HentVannmerkeAsync(nodeId, inkrementelt, cancellationToken)
            : null;

        if (!valg.Gjenopptakbar)
        {
            _logger.LogInformation(
                "Node {Node}: manuell kjoring, gjenopptaksmerket brukes og skrives ikke.", nodeId);
        }

        // HOPP OVER UENDREDE POSTER, men ikke i alle modi.
        //
        // Oppslaget sendes bare inn når modusen tåler det — ReIndex og RetryTaxons finnes
        // nettopp for å tolke postene om, og der er hashen uendret selv om resultatet
        // skal bli nytt. Det tilsvarer Artskart 2s ReprocessNoHash.
        //
        // «Aldri fullført» slår det også av: uten DateLastProcessedFinished kan ikke
        // annotasjonenes alder måles, og da er det tredje leddet i sjekken blindt.
        var tilstand = await _tilstand.HentAsync(nodeId, cancellationToken);
        var sistFullført = tilstand?.DateLastProcessedFinished;

        var hoppOverUendrede = valg.StolPåHash && sistFullført is not null;

        if (!hoppOverUendrede)
        {
            _logger.LogInformation(
                "Node {Node}: uendrede poster tolkes om ({Grunn}).",
                nodeId,
                valg.StolPåHash ? "noden er aldri fullført" : "modusen ber om full omtolkning");
        }

        var prosessor = new ImportBatchProcessor(
            _cacheRecordReader,
            _skriver,
            () => Byggkjede(annotasjoner),
            _prosessorlogger,
            utfall: utfallssamler,
            framdrift: valg.Gjenopptakbar
                ? new DatabaseImportProgressSink(_context, nodeId, _klokke, _logger, inkrementelt)
                : null,
            _lokalitetsbuffer,
            // Stoppen er trygg fordi merket står: uten det ville en stopp bare kastet bort
            // arbeidet som var gjort.
            stoppForespurt: LagStoppsjekk(),
            uendretIndeks: hoppOverUendrede ? _uendretIndeks : null);

        var forespørsel = new ImportNodeRequest
        {
            Settings = new ImportRunSettings
            {
                NodeId = nodeId,
                ProcessEngineId = motorId,
                ProcessedAt = nå,
                ImportedAt = nå,
                IsDatasetSensitive = konfig.IsSensitive,
                LastFinished = sistFullført
            },
            Read = new CacheReadOptions
            {
                ChangedAfter = changedAfter,
                StartAfterCacheRowId = gjenopptak?.LastCacheRowId ?? 0,
                StartAfterTrackInfoDateImported = inkrementelt ? gjenopptak?.LastTrackInfoDateImported : null,
                EntityStatus = valg.HoppOverSlettede
                    ? CacheEntityStatus.NotDeleted
                    : CacheEntityStatus.All
            },
            Overrides = konfig.PropertyOverrides,
            BatchSize = _innstillinger.BatchSize
        };

        var resultat = await prosessor.RunAsync(forespørsel, cancellationToken);

        // NODEN ER FERDIG, SÅ VANNMERKET SKAL BORT. Står raden igjen, vil neste kjøring
        // av samme node gjenoppta fra siste rad-id og importere null poster — en node som
        // ser vellykket ut uten å ha rørt noe. Raden betyr «avbrutt her», og en node som
        // kom til ende er ikke avbrutt.
        //
        // `Stopped` ER DET AVGJØRENDE SKILLET. En villet stopp returnerer normalt, akkurat
        // som en ferdig node — og uten dette vilkåret ville vi slettet nettopp det merket
        // stoppen fantes for å bevare, og neste kjøring begynt på noden på nytt.
        //
        // Kastet kjøringen, eller ble prosessen drept, kommer vi aldri hit. Raden blir
        // stående, som er det vi vil.
        if (!resultat.Stopped && valg.Gjenopptakbar)
        {
            await SlettVannmerkeAsync(nodeId, cancellationToken);
        }

        // ETTER kjøringen, ikke underveis: ett sammendrag per node, uavhengig av
        // hvor mange runder som ble publisert. En node der ALT avvises publiserer
        // ingen runde, og det er nettopp den som trenger årsakene.
        utfallssamler.LoggSammendrag();

        // TILSTANDEN SKRIVES BARE NÅR NODEN KOM TIL ENDE. En villet stopp returnerer
        // normalt, men den har ikke lest noden ut — skrev vi vannmerket da, ville neste
        // nattlige kjøring begynt etter det siste stoppen rakk og hoppet over resten av
        // noden for alltid. `ImportProgress`-raden står igjen og tar vare på stedet.
        if (resultat.Stopped)
        {
            _logger.LogInformation(
                "Node {Node}: stoppet underveis, ImportState rores ikke. "
                + "Gjenopptakelsesmerket star.", nodeId);

            return resultat;
        }

        await _tilstand.LagreSuksessAsync(
            new ImportNodeOutcome(
                nodeId,
                resultat.Imported,
                resultat.Rejected,
                // En gjenopptatt kjøring som ikke fant mer å lese, har ikke noe eget merke.
                // Da gjelder merket den fortsatte fra, ellers leses alt på nytt neste natt.
                resultat.LastTrackInfoDateImported
                    ?? (inkrementelt ? gjenopptak?.LastTrackInfoDateImported : null),
                resultat.LastRecordDateLastModified,
                resultat.LastCatalogNumber,
                EndretNoe: resultat.Imported > 0 || resultat.Deleted > 0),
            cancellationToken);

        return resultat;
    }

    /// <summary>Hvor mange poster fra køen som leses og publiseres om gangen.</summary>
    private const int Købunt = 50_000;

    /// <summary>
    /// Tolker postene i <c>ReprocessQueue</c> på nytt fra cachen, node for node og i
    /// bunter, gjennom den samme kjeden og publiseringen som en ordinær import.
    ///
    /// RØRER IKKE <c>ImportState</c> ELLER VANNMERKET. Bare utvalgte poster er lest, så
    /// ingenting er sagt om resten av noden.
    ///
    /// INGEN HASHSJEKK. Posten står i køen fordi den skal tolkes om, selv om kilden er
    /// uendret.
    ///
    /// RADENE SLETTES ETTER AT BUNTEN ER PUBLISERT. Stoppes eller feiler kjøringen, står
    /// bunten igjen og tolkes om neste gang. Det er trygt, fordi publiseringen oppdaterer
    /// på <c>ProxyId</c>. En post som er slettet i cachen, slettes også i A3, som ved en
    /// vanlig import. En post som ikke finnes i cachen lenger, blir bare fjernet fra køen.
    /// </summary>
    public async Task<IReadOnlyList<ImportNodeResult>> TolkKøenAsync(CancellationToken cancellationToken)
    {
        var kø = _context.Set<ReprocessQueueItem>();

        var noder = await kø.AsNoTracking()
            .Select(x => x.NodeId)
            .Distinct()
            .OrderBy(x => x)
            .ToListAsync(cancellationToken);

        if (noder.Count == 0) return [];

        _logger.LogInformation(
            "Omtolkningskøen har poster for {Antall} noder: {Noder}", noder.Count, string.Join(", ", noder));

        var resultater = new List<ImportNodeResult>();
        var stoppForespurt = LagStoppsjekk();

        foreach (var nodeId in noder)
        {
            try
            {
                var konfig = await _dataSources.ByNodeIdAsync(nodeId, cancellationToken)
                             ?? throw new InvalidOperationException($"Node {nodeId} finnes ikke i DataSource.");

                var annotasjoner = await ByggAnnotasjonsmatcherAsync(nodeId, konfig.GbifDataSetId, cancellationToken);

                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (stoppForespurt?.Invoke() == true)
                    {
                        _logger.LogInformation("Omtolkningen stoppet før node {Node}. Køen står igjen.", nodeId);
                        return resultater;
                    }

                    var proxyIder = await kø.AsNoTracking()
                        .Where(x => x.NodeId == nodeId)
                        .OrderBy(x => x.ProxyId)
                        .Select(x => x.ProxyId)
                        .Take(Købunt)
                        .ToListAsync(cancellationToken);

                    if (proxyIder.Count == 0) break;

                    var resultat = await TolkOmAsync(nodeId, konfig, annotasjoner, proxyIder, stoppForespurt, cancellationToken);
                    resultater.Add(resultat);

                    if (resultat.Stopped)
                    {
                        _logger.LogInformation("Omtolkningen stoppet i node {Node}. Bunten står igjen i køen.", nodeId);
                        return resultater;
                    }

                    kø.RemoveRange(proxyIder.Select(x => new ReprocessQueueItem { NodeId = nodeId, ProxyId = x }));
                    await _context.SaveChangesAsync(cancellationToken);

                    _logger.LogInformation(
                        "Node {Node}: {Bedt} poster fra køen, {Lest} lest fra cachen, {Importert} importert, "
                        + "{Avvist} avvist, {Slettet} slettet",
                        nodeId, proxyIder.Count, resultat.Read, resultat.Imported, resultat.Rejected, resultat.Deleted);
                }
            }
            catch (Exception feil) when (feil is not OperationCanceledException)
            {
                // Som for de ordinære nodene: én node som feiler, skal ikke stoppe resten.
                _logger.LogError(feil, "Omtolkningen av node {Node} feilet. Postene står igjen i køen.", nodeId);
            }
        }

        return resultater;
    }

    private async Task<ImportNodeResult> TolkOmAsync(
        int nodeId,
        DataSourceConfig konfig,
        AnnotationMatcher? annotasjoner,
        IReadOnlyCollection<string> proxyIder,
        Func<bool>? stoppForespurt,
        CancellationToken cancellationToken)
    {
        var motorId = await HentProsessmotorId(cancellationToken);
        var nå = _klokke.GetUtcNow().UtcDateTime;
        var tilstand = await _tilstand.HentAsync(nodeId, cancellationToken);
        var utfallssamler = new DatabaseUtfallssamler(_context, nodeId, _klokke, _prosessorlogger);

        var prosessor = new ImportBatchProcessor(
            _cacheRecordReader,
            _skriver,
            () => Byggkjede(annotasjoner),
            _prosessorlogger,
            utfall: utfallssamler,
            framdrift: null,
            _lokalitetsbuffer,
            stoppForespurt: stoppForespurt,
            uendretIndeks: null);

        var resultat = await prosessor.RunAsync(
            new ImportNodeRequest
            {
                Settings = new ImportRunSettings
                {
                    NodeId = nodeId,
                    ProcessEngineId = motorId,
                    ProcessedAt = nå,
                    ImportedAt = nå,
                    IsDatasetSensitive = konfig.IsSensitive,
                    LastFinished = tilstand?.DateLastProcessedFinished
                },
                Read = new CacheReadOptions
                {
                    ProxyIds = proxyIder,
                    EntityStatus = CacheEntityStatus.All
                },
                Overrides = konfig.PropertyOverrides,
                BatchSize = _innstillinger.BatchSize
            },
            cancellationToken);

        utfallssamler.LoggSammendrag();

        return resultat;
    }

    /// <summary>
    /// Predikatet importen spør mellom to runder, eller <c>null</c> når ingen stoppfil er
    /// konfigurert. Filas innhold betyr ingenting — det er at den finnes som teller.
    /// </summary>
    private Func<bool>? LagStoppsjekk()
    {
        var sti = _innstillinger.StopFilePath;

        if (string.IsNullOrWhiteSpace(sti)) return null;

        _logger.LogInformation(
            "Importen stopper pent mellom to runder hvis {Sti} dukker opp.", sti);

        return () => File.Exists(sti);
    }

    /// <summary>
    /// Vannmerket for en node som ble avbrutt, eller 0 om noden skal leses fra start.
    ///
    /// RADENS EKSISTENS ER HELE SIGNALET. Den skrives etter hver publiserte runde og
    /// slettes når noden kommer til ende, så en rad som ligger igjen betyr at kjøringen
    /// ble avbrutt. Nullstilling av en node må slette raden sammen med observasjonene —
    /// gjør den ikke det, hopper neste kjøring stille over alt fram til det gamle merket.
    /// </summary>
    /// <remarks>
    /// MERKET MÅ VÆRE FRA SAMME SLAGS LESING. Et merke fra en full lesing har ikke
    /// tidsstempel og kan ikke plassere en inkrementell grense, og omvendt betyr et
    /// tidsstempel ingenting i id-rekkefølge. Passer det ikke, leses noden fra start, og
    /// raden overskrives av første runde.
    /// </remarks>
    private async Task<ImportProgress?> HentVannmerkeAsync(
        int nodeId, bool inkrementelt, CancellationToken cancellationToken)
    {
        var rad = await _context.Set<ImportProgress>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.NodeId == nodeId, cancellationToken);

        if (rad is null) return null;

        if (inkrementelt != rad.LastTrackInfoDateImported.HasValue)
        {
            _logger.LogWarning(
                "Node {Node}: gjenopptakelsesmerket er fra en {Merke} lesing, men denne er {Denne}. "
                + "Leser fra start.",
                nodeId,
                rad.LastTrackInfoDateImported.HasValue ? "inkrementell" : "full",
                inkrementelt ? "inkrementell" : "full");

            return null;
        }

        _logger.LogInformation(
            "Node {Node} gjenopptas: {Antall} poster er alt publisert i {Runder} runder, "
            + "leser videre etter cache-rad {Rad}{Tid}.",
            nodeId, rad.Observations, rad.Round, rad.LastCacheRowId,
            rad.LastTrackInfoDateImported is { } t ? $" ({t:O})" : string.Empty);

        return rad;
    }

    private async Task SlettVannmerkeAsync(int nodeId, CancellationToken cancellationToken)
    {
        var rad = await _context.Set<ImportProgress>()
            .FirstOrDefaultAsync(x => x.NodeId == nodeId, cancellationToken);

        if (rad is null) return;

        _context.Set<ImportProgress>().Remove(rad);
        await _context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Stegkjeden for én nodekjøring. Oppretteren og variantskriveren utelates når
    /// konfigurasjonen sier det — se <see cref="ImportOptions"/>.
    /// </summary>
    private ImportRecordProcessor Byggkjede(AnnotationMatcher? annotasjoner) =>
        _kjedefabrikk.Create(
            _innstillinger.CreateMissingOrganizations ? _organisasjonsoppretter : null,
            _innstillinger.RecordUnrecognisedVariants ? _variantskriver : null,
            annotasjoner);

    /// <summary>
    /// Annotasjonsmatcheren for én node, eller <c>null</c> om ingen kilde er registrert.
    ///
    /// LASTEFEIL SKAL STOPPE NODEN, ikke gi en stille kjøring uten annotasjoner. En
    /// manglende eller ødelagt fikstur betyr at målingen blir feil på en måte som ser ut
    /// som et porteringsavvik, og det er verre enn å feile.
    /// </summary>
    private async Task<AnnotationMatcher?> ByggAnnotasjonsmatcherAsync(
        int nodeId, Guid gbifDataSetId, CancellationToken cancellationToken)
    {
        if (_annotasjonskilde is null)
        {
            _logger.LogInformation(
                "Ingen annotasjonskilde er registrert. Node {Node} importeres uten "
                + "annotasjoner (fase 10).", nodeId);

            return null;
        }

        var globale = await _annotasjonskilde.LoadGlobalAsync(cancellationToken);
        var forNoden = await _annotasjonskilde.LoadForNodeAsync(nodeId, gbifDataSetId, cancellationToken);

        _logger.LogInformation(
            "Node {Node}: {Globale} globale og {Node_} nodespesifikke annotasjoner.",
            nodeId, globale.Count, forNoden.Count);

        return new AnnotationMatcher(forNoden, globale);
    }

    /// <summary>
    /// <c>CurrentProcessEngineId</c> er <c>MAX(Id)</c> fra <c>ProsessEngineHistory</c>,
    /// og den avgjør om en eksisterende post regnes som behandlet av denne versjonen
    /// (plan 4.7.3). Bumpes den, blir neste kjøring i praksis en full reimport — så
    /// importen leser den, og rører den aldri.
    /// </summary>
    private async Task<int> HentProsessmotorId(CancellationToken cancellationToken)
    {
        var id = await _context.Set<ProsessEngineHistory>()
            .AsNoTracking()
            .OrderByDescending(x => x.Id)
            .Select(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (id == 0)
        {
            throw new InvalidOperationException(
                "ProsessEngineHistory er tom. Uten en prosessmotor-Id kan ingen post merkes med "
                + "hvilken versjon av tolkningen som skrev den (plan 4.7.3).");
        }

        return id;
    }

    /// <summary>
    /// Leser gjennom én node og logger hva cachen inneholder. Skriver ingenting.
    /// </summary>
    public async Task<CacheReadSummary> ReadNodeAsync(
        int nodeId,
        int? maxRecords,
        CancellationToken cancellationToken)
    {
        var statistikk = await _cacheRecordReader.GetNodeStatisticsAsync(
            nodeId, CacheEntityStatus.All, cancellationToken);

        _logger.LogInformation(
            "Node {NodeId} ({NodeName}): {RecordCount} rader i cachen, siste harvest-tidsstempel {MaxTrackDate}. " +
            "HarvestState funnet: {HasHarvestState}, sensitiv kilde: {IsSensitive}, harvests eget tall: {NumberOfRecordsInCache}",
            statistikk.NodeId,
            statistikk.NodeName ?? "ukjent navn",
            statistikk.RecordCount,
            statistikk.MaxTrackInfoDateImported,
            statistikk.HasHarvestState,
            statistikk.IsSensitive,
            statistikk.NumberOfRecordsInCache);

        var options = new CacheReadOptions
        {
            EntityStatus = CacheEntityStatus.All,
            MaxRecords = maxRecords
        };

        var klokke = Stopwatch.StartNew();
        var rader = 0;
        var poster = 0;
        var ødelagte = 0;
        var slettede = 0;
        DateTime? minTrackDate = null;
        DateTime? maxTrackDate = null;
        var harLoggetFørstePost = false;

        await foreach (var item in _cacheRecordReader.ReadNodeAsync(nodeId, options, cancellationToken))
        {
            rader++;

            if (item.Record is null)
            {
                ødelagte++;

                // Hver ødelagte rad logges. Er de mange, er det ikke dataene som er
                // gale — det er lesestien, og da er antallet det første sporet.
                _logger.LogError(
                    "Node {NodeId}: kunne ikke lese cache-rad {CacheRowId} ({ProxyId}): {Error}",
                    nodeId, item.CacheRowId, item.ProxyId, item.Error);
                continue;
            }

            poster++;
            var record = item.Record;

            if (record.IsDeleted) slettede++;

            if (minTrackDate is null || record.TrackInfoDateImported < minTrackDate)
                minTrackDate = record.TrackInfoDateImported;
            if (maxTrackDate is null || record.TrackInfoDateImported > maxTrackDate)
                maxTrackDate = record.TrackInfoDateImported;

            if (!harLoggetFørstePost)
            {
                harLoggetFørstePost = true;

                // Artsnavnet er med fordi det viser at blobben faktisk ble pakket ut
                // riktig, æøå inkludert. Koordinater og lokalitet logges ikke — de kan
                // tilhøre en sensitiv art, og en loggfil er ingen maskering.
                _logger.LogInformation(
                    "Node {NodeId}: første post {ProxyId} | art: {ScientificName} | institusjon: {InstitutionCode} | " +
                    "har koordinat: {HarKoordinat} | har geometri: {HarGeometri} | ukjente felt: {UkjenteFelt}",
                    nodeId,
                    item.ProxyId,
                    record.ScientificName ?? "(tom)",
                    record.InstitutionCode ?? "(tom)",
                    record.Latitude != 0 || record.Longitude != 0,
                    !string.IsNullOrWhiteSpace(record.FootprintWkt),
                    record.UnknownFields?.Count ?? 0);
            }
        }

        klokke.Stop();

        var oppsummering = new CacheReadSummary
        {
            NodeId = nodeId,
            RowsRead = rader,
            RecordsRead = poster,
            MalformedCount = ødelagte,
            DeletedCount = slettede,
            MinTrackInfoDateImported = minTrackDate,
            MaxTrackInfoDateImported = maxTrackDate,
            Elapsed = klokke.Elapsed
        };

        _logger.LogInformation(
            "Node {NodeId} lest: {RowsRead} rader, {RecordsRead} poster, {DeletedCount} slettet, " +
            "{MalformedCount} ulesbare, tidsrom {MinTrackDate} til {MaxTrackDate}, {ElapsedMs} ms. Ingenting er skrevet.",
            oppsummering.NodeId,
            oppsummering.RowsRead,
            oppsummering.RecordsRead,
            oppsummering.DeletedCount,
            oppsummering.MalformedCount,
            oppsummering.MinTrackInfoDateImported,
            oppsummering.MaxTrackInfoDateImported,
            (long)oppsummering.Elapsed.TotalMilliseconds);

        return oppsummering;
    }
}

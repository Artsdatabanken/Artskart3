using Artskart3.Core.Application.Import.Writing;
using Artskart3.Core.Application.Maintenance;
using Artskart3.Infrastructure.Import;
using Artskart3.Core.Application.Import;
using Artskart3.Workers.Maintenance;
using Artskart3.Workers.Areas;
using Artskart3.Workers.Organizations;
using Artskart3.Workers.DataSources;
using Artskart3.Workers.Taxonomy;
using Hangfire;

namespace Artskart3.Workers.Import;

/// <summary>
/// Hangfire-inngangen til importen. Tynn med vilje: alt arbeidet ligger i
/// <see cref="ImportService"/>, og denne klassen finnes for at Hangfire skal ha noe å
/// kalle.
///
/// REGISTRERT NATTLIG, som <c>import-nightly</c> i <c>Program.cs</c>. Sperren var at
/// maskeringen av sensitive arter manglet; fase 8 er på plass, så den er borte.
///
/// ÉN JOBB FOR BEGGE MODI. <see cref="ImportService.ImportActiveNodesAsync"/> spør
/// <c>ImportState</c> per node, så den første kjøringen leser noden helt og de neste
/// bare det som har endret seg. Førstegangsimporten er altså ikke en egen jobb — den
/// er den første natten.
///
/// ETTERARBEIDET ER KJEDET HER, ikke lagt på egen cron — se
/// <c>KjørEtterarbeid</c>. Planen (4.6) vil ha harvest → import → vedlikehold som én
/// kjede; harvest-leddet mangler fortsatt.
///
/// ÉN OM GANGEN, som <c>import_service_process</c> i Artskart 2. To samtidige
/// kjøringer ville skrevet til samme staging-navn og delt lokalitetsbuffer uten lås.
/// Håndheves av <c>DisableConcurrentExecution</c> på <c>ExecuteAsync</c>, ikke av
/// køoppsettet: <c>AddHangfireServer()</c> kjører med standard antall arbeidere.
///
/// VIKTIG — ObservationEntityIndex har en columnstore-indeks (IX_OEI_Columnstore).
/// Det legger noen føringer på hvordan daglige batcher må skrives:
///
/// - Bruk bulk-insert med minst 102 400 rader per setning. Da går radene rett inn i
///   en komprimert rowgroup. Mindre batcher havner i delta store (en vanlig b-tre)
///   og venter til ~1M rader har samlet seg før de komprimeres.
/// - Foretrekk append fremfor UPDATE. En UPDATE mot columnstore markerer den gamle
///   raden i delete-bitmappen og setter inn en ny versjon i delta store — den gamle
///   raden opptar fortsatt plass til neste rebuild. Skal eksisterende observasjoner
///   revideres, er bulk delete + insert billigere enn UPDATE-in-place.
/// - Kjør DatabaseMaintenanceJob (REORGANIZE) etter importen, se den klassen.
///
/// ObservationTaxonHierarchy VEDLIKEHOLDES AV PUBLISERINGEN. Fase 7 er på plass:
/// <c>DerivedTableSql.Steps</c> kjedes inn i <c>ObservationWriter</c> og skriver både
/// hierarkiet, <c>ObservationEntityIndex</c> og de tre utledede kolonnene på
/// <c>Observation</c> per runde. Migrasjon 20260702113806 var førstegangsbygget.
///
/// HistoricalAreaLocation hører derimot ikke der — den bygges av
/// Scripts/BuildHistoricalAreaLocations.sql, og kjøres fra <c>KjørEtterarbeid</c>
/// nedenfor. Nye lokasjoner må kobles til de historiske områdene de ligger i, ellers
/// mangler de i filteret på historiske områder.
///
/// DE DENORMALISERTE KOLONNENE MÅ OGSÅ TØMMES, IKKE BARE FYLLES
/// ObservationEntityIndex bærer kopier av verdier fra Observation — LocationId,
/// MonthCollected, RegistrationStatusId, HasMediaFiles, de fem bool-flaggene,
/// rangnivå-kolonnene. Importen eier å holde dem i takt, og den retningen som er
/// lett å glemme er den fra en verdi til NULL.
///
/// Det samme gjelder flaggene rapporteksporten leser direkte fra Observation:
/// Validated, QualityIssue og GbifId (fylt av 20261111130702).
///
/// Nulles en observasjons lokalitet, må idx.LocationId nulles med den. Blir den
/// stående, teller lokasjonssøket observasjonen på en lokalitet den ikke hører til
/// lenger. Samme for MonthCollected: raden blir stående i sin gamle periodebøtte.
///
/// På nye og endrede indeksrader må AlienSpeciesCategoryId settes fra gjeldende
/// vurdering for taksonet og regionen, med Norge som reserve for Svalbard. Bruk
/// 0 når ingen vurdering gjelder, ikke NULL eller Observation.CategoryId.
///
/// OG DET ER IKKE NOE SIKKERHETSNETT FOR DETTE
/// Både spørringen og bufferen leser idx-kolonnen, så de er ENIGE om det gale
/// svaret. Sammenligningen «buffer skal gi nøyaktig det tellingen gir», som fanger
/// nesten alt annet, er blind her. SourceRows-vakten er det også: radantallet
/// endrer seg ikke av en UPDATE.
///
/// Backfill-migrasjonen hjelper heller ikke. 20260920125459 fyller bare der
/// indeksen er NULL, og BÅDE kontrollen og etterpassen er avgrenset med
/// «o.LocationId IS NOT NULL» — altså ser ingen av dem den motsatte retningen. Det
/// er riktig for et førstegangsbygg, der indeksraden starter som NULL og en foreldet
/// verdi ikke kan finnes, men det betyr at ingenting oppdager drift etterpå.
///
/// Sammenligningen må derfor være NULL-sikker begge veier. I T-SQL er INTERSECT den
/// korteste formen som behandler NULL som en verdi:
///
///     WHERE NOT EXISTS (
///         SELECT idx.LocationId, idx.MonthCollected
///         INTERSECT
///         SELECT o.LocationId, CAST(o.MonthCollected AS TINYINT))
///
/// MERK samtidig at en UPDATE mot columnstore er dyr, se punktet over om append
/// fremfor UPDATE: det er en grunn til å skrive hele raden på nytt ved revisjon
/// heller enn å oppdatere kolonne for kolonne.
///
/// TELLEBUFFERNE MÅ UGYLDIGGJØRES FØR FØRSTE RAD SKRIVES, IKKE BARE BYGGES ETTERPÅ
/// Bufferne bygges av importen (CountCacheMaintenance), ikke av migrasjonene. Det er
/// importen som eier dem, og rekkefølgen er det som avgjør om de er
/// trege eller FEIL:
///
///   1. Sett Status bort fra 'Ready' i AreaCountCacheState, LocationCountCacheState og
///      FacetCountCacheState
///   2. Importer
///   3. Bygg bufferne på nytt (se Scripts/BuildAreaCountCache.sql, deretter
///      BuildLocationCountCache.sql og BuildFacetCountCache.sql — områdebufferen må
///      bygges først)
///
/// Uten steg 1 svarer bufferne fra gamle tall i hele import- og byggevinduet.
/// Kontrakten er at bufferen skal gi NØYAKTIG det tellingen gir (se
/// ILocationCountCacheService): avviker den, er den feil, og feilen vises som gale
/// tall på kartet uten en eneste feilmelding.
///
/// OG NEI, SourceRows-VAKTEN ERSTATTER IKKE STEG 1
/// Oppslaget sammenligner SourceRows med radantallet i ObservationEntityIndex og
/// nekter å bruke en buffer der de spriker (se AreaCountCacheService.IsReadyAsync).
/// Den fanger en import som ENDRER RADANTALLET, og gjør da bufferen inert —
/// tregere, aldri galt. Den fanger ikke:
///
///   - en UPDATE som bare bytter verdier: RegistrationStatusId, HasMediaFiles,
///     MonthCollected, CoordinatePrecisionInMeters, DatasetOrgId — nøyaktig de
///     denormaliserte kolonnene importen vedlikeholder
///   - en sletting og innsetting som går opp i null
///   - en koordinatretting: LocationCountCacheLevel1 nøkles på East/North fra
///     Location, så innholdet endres uten at en indeksrad kommer eller går
///
/// Vakten er altså et sikkerhetsnett for det ene tilfellet, ikke en erstatning for
/// rekkefølgen over. Steg 1 står.
///
/// En ikke-klar buffer er derimot ufarlig: oppslaget faller tilbake til aggregering
/// og svarer riktig, bare tregere.
///
/// Skal bufferne bygges uten nedetid, trengs blue/green — byggeskriptene tømmer og
/// bygger på nytt, så bufferen er borte i minuttene det tar.
/// </summary>
public class ImportJob
{
    private readonly ImportService _importService;
    private readonly IObservationCountService _tellinger;
    private readonly ICountCacheMaintenance _buffere;

    /// <summary>
    /// JOBBEN OG IKKE EN TJENESTE, fordi det ikke finnes noen tjeneste å injisere:
    /// <see cref="DatabaseMaintenanceJob"/> eier SQL-en selv. Å trekke ut et
    /// grensesnitt for én kaller er mer omflytting enn det er verdt.
    /// </summary>
    private readonly DatabaseMaintenanceJob _vedlikehold;
    private readonly AreaRefreshService? _omradespeiling;
    private readonly AreaMirrorOptions _omrader;
    private readonly OrganizationRefreshService? _organisasjonsspeiling;
    private readonly OrganizationAliasRefreshService? _aliasspeiling;
    private readonly OrganizationMirrorOptions _organisasjoner;
    private readonly DataSourceRefreshService _datakildespeiling;
    private readonly DataSourceMirrorOptions _datakilder;
    private readonly TaxonomyRefreshService _taksonomispeiling;
    private readonly TaxonomyOptions _taksonomi;
    private readonly TaxonomyObservationUpdater _taksonomioppdatering;
    private readonly ITaxonNameResolver _navneoppslag;

    // Satt før rettingen starter, ikke etter: feiler den halvveis, kan noen bunter
    // alt være skrevet, og da må tellingene kjøres.
    private bool _taksonomienKanHaEndretPoster;

    private readonly ILogger<ImportJob> _logger;

    public ImportJob(
        ImportService importService,
        IObservationCountService tellinger,
        ICountCacheMaintenance buffere,
        DatabaseMaintenanceJob vedlikehold,
        AreaMirrorOptions omrader,
        OrganizationMirrorOptions organisasjoner,
        DataSourceRefreshService datakildespeiling,
        DataSourceMirrorOptions datakilder,
        TaxonomyRefreshService taksonomispeiling,
        TaxonomyOptions taksonomi,
        TaxonomyObservationUpdater taksonomioppdatering,
        ITaxonNameResolver navneoppslag,
        ILogger<ImportJob> logger,
        AreaRefreshService? omradespeiling = null,
        OrganizationRefreshService? organisasjonsspeiling = null,
        OrganizationAliasRefreshService? aliasspeiling = null)
    {
        _importService = importService;
        _tellinger = tellinger;
        _buffere = buffere;
        _vedlikehold = vedlikehold;
        _omrader = omrader;
        _omradespeiling = omradespeiling;
        _organisasjoner = organisasjoner;
        _organisasjonsspeiling = organisasjonsspeiling;
        _aliasspeiling = aliasspeiling;
        _datakildespeiling = datakildespeiling;
        _datakilder = datakilder;
        _taksonomispeiling = taksonomispeiling;
        _taksonomi = taksonomi;
        _taksonomioppdatering = taksonomioppdatering;
        _navneoppslag = navneoppslag;
        _logger = logger;
    }

    /// <summary>
    /// Den ordinære importen: alle nodene konfigurasjonen peker på, hver i den modusen
    /// <c>ImportState</c> tilsier. Etterarbeidet henger på slutten.
    ///
    /// ÉN OM GANGEN. <c>AddHangfireServer()</c> kjører med standard antall arbeidere, og
    /// Hangfire hopper ikke over en cron-kjøring fordi forrige ennå går. Uten låsen ville
    /// to importer kunnet overlappe, og de deler staging-navn og lokalitetsbuffer uten
    /// noen lås av sitt eget. Kort tidsavbrudd med vilje: en andre kjøring skal FEILE
    /// raskt framfor å stå i kø bak en som kan ta timer. Neste natt prøver igjen.
    ///
    /// INGEN AUTOMATISKE NYE FORSØK. Hangfires standard er ti, med økende ventetid, og
    /// det ville gitt en full import midt på dagen for en feil som sjelden er borte ved
    /// neste forsøk. Jobben blir stående som feilet i dashbordet.
    /// </summary>
    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    [AutomaticRetry(Attempts = 0)]
    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        // FØR FØRSTE RAD SKRIVES, ikke etterpå. Står bufferne som 'Ready' gjennom
        // importen, svarer de fra gamle tall i hele import- og byggevinduet — og
        // kontrakten er at en buffer skal gi nøyaktig det tellingen gir.
        //
        // SourceRows-vakten dekker ikke dette: den fanger bare en import som endrer
        // radantallet i ObservationEntityIndex, og slipper forbi en UPDATE som bytter
        // verdier, en sletting og innsetting som går opp i null, og en koordinatretting.
        var klareBuffere = await _buffere.UgyldiggjørAsync(cancellationToken);

        await SpeilDatakildene(cancellationToken);

        await SpeilOmradene(cancellationToken);

        await SpeilOrganisasjonene(cancellationToken);

        await SpeilTaksonomien(cancellationToken);

        var resultater = await _importService.ImportActiveNodesAsync(cancellationToken);

        foreach (var resultat in resultater)
        {
            _logger.LogInformation(
                "Node {Node}: {Lest} lest, {Importerte} importert, {Avviste} avvist, {Slettede} slettet, "
                + "{Ødelagte} ulesbare, {Runder} runder, {Sekunder} s",
                resultat.NodeId,
                resultat.Read,
                resultat.Imported,
                resultat.Rejected,
                resultat.Deleted,
                resultat.Malformed,
                resultat.Rounds,
                Math.Round(resultat.Elapsed.TotalSeconds, 1));
        }

        // Etter de ordinære nodene, så postene tolkes med nattens cache. Tom kø koster
        // én spørring.
        var omtolket = await _importService.TolkKøenAsync(cancellationToken);

        await KjørEtterarbeid([.. resultater, .. omtolket], klareBuffere, cancellationToken);
    }

    /// <summary>
    /// Områderegisteret speiles fra en eksisterende Artskart 3-indeks.
    ///
    /// ETTER DATAKILDENE, FØR TAKSONOMIEN — men rekkefølgen mot de to andre er egentlig
    /// fri; den er her fordi områdene hører til samme forberedelse. Det som MÅ holde er
    /// at den ligger før importen: <c>LocationAreas</c> skrives av publiseringen, så en
    /// lokalitet importert før områdene finnes får ingen koblinger.
    ///
    /// KILDEN ER EN A3-INDEKS, ikke Raven og ikke Artskart 2 — se <see cref="AreaMirrorOptions"/>.
    /// Ravens kopi avviker fra det som står i indeksen i dag, og å speile derfra ville
    /// endret områdetilknytningen vi har målt gullsettet mot.
    ///
    /// UREGISTRERT KILDE ER EN GYLDIG KJØRING. Er <c>ConnectionStrings:AreaSourceIndex</c>
    /// ikke satt, registreres tjenesten ikke, og importen bruker områdene som står i
    /// basen — slik den har gjort fram til nå.
    ///
    /// KASTER IKKE VIDERE, av samme grunn som de to andre speilingene.
    /// </summary>
    private async Task SpeilOmradene(CancellationToken cancellationToken)
    {
        if (_omradespeiling is null)
        {
            _logger.LogInformation(
                "Ingen områdekilde er registrert (ConnectionStrings:AreaSourceIndex). Importen "
                + "bruker områdene som står i basen.");

            return;
        }

        if (!_omrader.RefreshBeforeImport)
        {
            _logger.LogInformation(
                "Områdespeilingen er av (AreaMirror:RefreshBeforeImport). Importen bruker "
                + "områdene som står i basen.");

            return;
        }

        try
        {
            var resultat = await _omradespeiling.RefreshAsync(cancellationToken);

            if (resultat.GeometryChanged > 0)
            {
                // GJENTATT HER OG IKKE BARE I TJENESTEN. En endret områdegeometri gjør
                // LocationAreas foreldet for lokaliteter som alt er importert, og det
                // rettes først når nodene leses om. Tallet hører i importloggen, ikke
                // bare i speilingens egen.
                _logger.LogWarning(
                    "{Antall} områder endret geometri eller IsCurrent. LocationAreas for "
                    + "eksisterende lokaliteter er foreldet til nodene importeres om — "
                    + "vurder UpdateMode = ReIndex på de berørte.",
                    resultat.GeometryChanged);
            }
        }
        catch (Exception feil)
        {
            _logger.LogError(feil,
                "Områdespeilingen feilet. Importen kjører videre på områdene som står i "
                + "basen.");
        }
    }

    /// <summary>
    /// Organisasjonsregisteret speiles fra den samme Artskart 3-indeksen som områdene.
    ///
    /// MÅ LIGGE FØR IMPORTEN. <c>ImportRecordIdStep</c> slår opp utgiveren på
    /// institusjonskoden, og finner den ingen, avvises posten med
    /// <c>InstitutionCodeNotKnown</c>. Importen kan IKKE opprette en utgiver —
    /// <c>IOrganizationCreator</c> lager bare datasett under en som alt finnes.
    ///
    /// KASTER VIDERE NÅR MÅLBASEN ER TOM, og det er et bevisst avvik fra de tre andre
    /// speilingene. Målt på en tom base: node 387 ga 0 importerte og 2 921 avviste, alle
    /// med <c>InstitutionCodeNotKnown</c> og kontekst «TROM» — og jobben sto som
    /// vellykket i Hangfire. En import uten utgivere er ikke en degradert kjøring, den er
    /// en verdiløs kjøring som ser riktig ut. Står det derimot utgivere i basen fra før,
    /// er en feilet speiling kurant og importen går videre på dem.
    /// </summary>
    private async Task SpeilOrganisasjonene(CancellationToken cancellationToken)
    {
        if (_organisasjonsspeiling is null)
        {
            _logger.LogInformation(
                "Ingen organisasjonskilde er registrert (ConnectionStrings:AreaSourceIndex). "
                + "Importen bruker utgiverne som står i basen.");

            return;
        }

        if (!_organisasjoner.RefreshBeforeImport)
        {
            _logger.LogInformation(
                "Organisasjonsspeilingen er av (OrganizationMirror:RefreshBeforeImport). "
                + "Importen bruker utgiverne som står i basen.");

            return;
        }

        try
        {
            await _organisasjonsspeiling.RefreshAsync(cancellationToken);
        }
        catch (Exception feil)
        {
            var iBasen = 0;

            try
            {
                iBasen = await _organisasjonsspeiling.CountInTargetAsync(cancellationToken);
            }
            catch (Exception telleFeil)
            {
                _logger.LogError(telleFeil,
                    "Organisasjonsspeilingen feilet, og antallet utgivere i basen kunne "
                    + "ikke slås opp. Importen stoppes.");

                throw;
            }

            if (iBasen == 0)
            {
                _logger.LogError(feil,
                    "Organisasjonsspeilingen feilet og basen har ingen utgivere. Importen "
                    + "stoppes — uten utgivere ville hver post blitt avvist med "
                    + "InstitutionCodeNotKnown.");

                throw;
            }

            _logger.LogError(feil,
                "Organisasjonsspeilingen feilet. Basen har {Antall} utgivere fra før, så "
                + "importen kjører videre på dem.", iBasen);
        }

        await SpeilAliasene(cancellationToken);
    }

    /// <summary>
    /// Institusjonsaliasene speiles fra Artskart 2s RavenDB, ETTER organisasjonene —
    /// aliasene henger på utgiverne og kan ikke skrives før de finnes.
    ///
    /// KASTER VIDERE NÅR ALIASTABELLEN ER TOM, samme regel som for organisasjonene. Et
    /// manglende alias gir ikke feilplasserte poster, det gir BORTE poster:
    /// <c>PublisherByAlias</c> treffer ikke, <c>PublisherByCode</c> treffer ikke, og
    /// posten avvises med <c>InstitutionCodeNotKnown</c>. Er tabellen tom, kan vi ikke
    /// skille «ingen aliaser trengs» fra «aliasene mangler», og da skal importen stoppe
    /// framfor å tape data stille.
    /// </summary>
    private async Task SpeilAliasene(CancellationToken cancellationToken)
    {
        if (_aliasspeiling is null) return;

        try
        {
            await _aliasspeiling.RefreshAsync(cancellationToken);
        }
        catch (Exception feil)
        {
            var iBasen = await _aliasspeiling.CountInTargetAsync(cancellationToken);

            if (iBasen == 0)
            {
                _logger.LogError(feil,
                    "Aliasspeilingen feilet og basen har ingen aliaser. Importen stoppes "
                    + "— poster med en historisk institusjonskode ville blitt avvist med "
                    + "InstitutionCodeNotKnown og forsvunnet stille.");

                throw;
            }

            _logger.LogError(feil,
                "Aliasspeilingen feilet. Basen har {Antall} aliaser fra før, så importen "
                + "kjører videre på dem.", iBasen);
        }
    }

    /// <summary>
    /// Datakilderegisteret speiles fra Artskart 2s RavenDB.
    ///
    /// FØRST I KJEDEN, FØR TAKSONOMIEN. Den avgjør hvilke noder som i det hele tatt
    /// finnes: er <c>DataSource</c> tom, logger importen «Ingen noder å importere» og
    /// gjør ingenting. Registeret finnes BARE i Raven — Artskart 2s indeksdatabase har
    /// ingen <c>DataSource</c>-tabell.
    ///
    /// SPEILES HVER KJØRING fordi registeret redigeres i Artskart 2 gjennom overgangen.
    /// En node som settes sensitiv eller får nye overstyringer mellom to netter skal
    /// behandles riktig ved neste kjøring.
    ///
    /// KASTER IKKE VIDERE. En retry fra Hangfire ville reimportert alt fordi Raven ikke
    /// svarte. Importen kjører videre på registeret som står i basen — og er det tomt,
    /// sier den fra selv.
    /// </summary>
    private async Task SpeilDatakildene(CancellationToken cancellationToken)
    {
        if (!_datakilder.RefreshBeforeImport)
        {
            _logger.LogInformation(
                "Datakildespeilingen er av (DataSourceMirror:RefreshBeforeImport). Importen "
                + "bruker registeret som står i basen.");

            return;
        }

        try
        {
            await _datakildespeiling.RefreshAsync(cancellationToken);
        }
        catch (Exception feil)
        {
            _logger.LogError(feil,
                "Datakildespeilingen feilet. Importen kjører videre på registeret som "
                + "står i basen.");
        }
    }

    /// <summary>
    /// Taksonomien speiles fra Artskart 2s RavenDB, og postene på de endrede taksonene
    /// rettes.
    ///
    /// FØRST I KJEDEN, FØR IMPORTEN. Redigeringen av taksonomien lever i Artskart 2
    /// inntil videre, så endringer kommer underveis — og de må være på plass FØR
    /// postene tolkes, ellers matcher natten mot gårsdagens taksonomi.
    ///
    /// RETTINGEN ER DET SOM GJØR SPEILINGEN NYTTIG. En taksonomiendring rører verken
    /// cachens hash eller prosessmotor-id-en, så importen ville ikke sett postene som
    /// nettopp fikk foreldet taksonkobling. <see cref="TaxonomyObservationUpdater"/>
    /// retter bare de postene, som Artskart 2s
    /// <c>TaxonomyMaintenanceService.UpdateObservations</c>. Ingen node leses om.
    ///
    /// KASTER IKKE VIDERE. Hangfire kjører en feilet jobb på nytt, og en retry her ville
    /// reimportert alt fordi RavenDB ikke svarte. Importen kjører videre på den
    /// taksonomien som alt står i basen — gårsdagens, i verste fall.
    /// </summary>
    private async Task SpeilTaksonomien(CancellationToken cancellationToken)
    {
        if (!_taksonomi.RefreshBeforeImport)
        {
            _logger.LogInformation(
                "Taksonomispeilingen er av (Taxonomy:RefreshBeforeImport). Importen bruker "
                + "taksonomien som står i basen.");

            return;
        }

        try
        {
            var resultat = await _taksonomispeiling.RefreshAsync(cancellationToken);

            // Navneoppslaget er en singleton som ellers beholder taksonomien fra da
            // prosessen startet. Speilingen kan også ha merket taksoner slettet, som ikke
            // står i ChangedTaxonIds, så det lastes på nytt uansett.
            _navneoppslag.Reload();

            if (resultat.ChangedTaxonIds.Count == 0)
            {
                _logger.LogInformation(
                    "Taksonomien er speilet fra {Kilde} og ingenting var endret.", resultat.Source);

                return;
            }

            _taksonomienKanHaEndretPoster = true;

            var rettet = await _taksonomioppdatering.OppdaterAsync(
                resultat.ChangedTaxonIds, cancellationToken);

            _logger.LogInformation(
                "Taksonomien er speilet fra {Kilde}: {Taksoner} taksoner endret, {Poster} poster rettet.",
                resultat.Source,
                resultat.ChangedTaxonIds.Count,
                rettet);

            // Køen tømmes etter de ordinære nodene i samme kjøring. Egen feilhåndtering,
            // så en feil her ikke logges som en feilet speiling.
            try
            {
                // Uten rang og forfatter: et navn som treffer bare med dem, blir ikke med.
                // En post som tas med uten å treffe, avvises bare igjen.
                var (navn, treff, iKø) = await _taksonomioppdatering.LeggAvvisteNavnIKøAsync(
                    x => _navneoppslag.Resolve(x.ToLowerInvariant(), null, string.Empty) is not null,
                    cancellationToken);

                _logger.LogInformation(
                    "Avviste navn prøvd mot den nye taksonomien: {Navn} navn, {Treff} treffer nå, "
                    + "{Poster} poster lagt i omtolkningskøen.",
                    navn, treff, iKø);
            }
            catch (Exception feil) when (feil is not OperationCanceledException)
            {
                _logger.LogError(feil,
                    "Klarte ikke legge postene avvist med NoTaxonomicMatch i omtolkningskøen.");
            }
        }
        catch (Exception feil)
        {
            _logger.LogError(feil,
                "Taksonomispeilingen feilet. Importen kjører videre på taksonomien som "
                + "står i basen.");
        }
    }

    /// <summary>
    /// Vedlikehold og tellinger, i den rekkefølgen.
    ///
    /// KJEDET HER OG IKKE SOM EGNE CRON-JOBBER. En egen cron senere på natten ville
    /// vært et veddemål på hvor lenge importen tar, og førstegangsimporten tar timer —
    /// en telling som starter midt i skanner en halvskrevet tabell og legger ut gale
    /// tall som står til neste natt.
    ///
    /// INGEN AV DEM KASTER VIDERE. Hangfire kjører en feilet jobb på nytt, og en retry
    /// her ville reimportert alt fordi en telling feilet. Begge er idempotente og
    /// kjører igjen neste natt uansett.
    ///
    /// VEDLIKEHOLDET ALLTID, TELLINGENE BARE NÅR NOE ENDRET SEG. REORGANIZE er billig
    /// og påvirker søkehastigheten direkte. Tellingene skanner hele <c>Observation</c>,
    /// og fasettall som er et døgn gamle er usynlige — så de kjøres ikke for ingenting.
    /// </summary>
    private async Task KjørEtterarbeid(
        IReadOnlyList<ImportNodeResult> resultater,
        CountCacheReadiness klareBuffere,
        CancellationToken cancellationToken)
    {
        try
        {
            await _vedlikehold.ExecuteAsync(cancellationToken);
        }
        catch (Exception feil)
        {
            _logger.LogError(feil, "Columnstore-vedlikeholdet feilet. Importen er uberørt.");
        }

        var endret = _taksonomienKanHaEndretPoster || resultater.Any(x => x.Imported > 0 || x.Deleted > 0);

        if (!endret)
        {
            // De klare bufferne settes tilbake til 'Ready', og de som ikke var klare
            // bygges. Ellers ville en ny skjemaversjon eller et avbrutt bygg stått ubrukt
            // til neste import som skriver noe.
            _logger.LogInformation(
                "Ingen poster ble importert eller slettet. Tellingene hoppes over, og "
                + "bare tellebuffere som ikke var klare bygges.");

            try
            {
                await _buffere.GjenopprettAsync(klareBuffere, cancellationToken);
            }
            catch (Exception feil)
            {
                _logger.LogError(feil,
                    "Tellebufferne ble ikke gjort klare. De svarer riktig, men tregt, "
                    + "til neste ombygging.");
            }

            return;
        }

        try
        {
            var tellinger = await _tellinger.UpdateAllAsync(cancellationToken);

            _logger.LogInformation(
                "Tellingene er oppdatert: {Ok} av {Totalt} tabeller.",
                tellinger.Count(x => x.Succeeded), tellinger.Count);
        }
        catch (Exception feil)
        {
            _logger.LogError(feil, "Tellingene ble ikke oppdatert. Importen er uberørt.");
        }

        // Uavhengig av bufferne — ingen av byggeskriptene deres leser tabellen — så
        // rekkefølgen mot dem er fri.
        try
        {
            await _buffere.ByggHistoriskeOmrådekoblingerAsync(cancellationToken);
        }
        catch (Exception feil)
        {
            _logger.LogError(feil,
                "HistoricalAreaLocation ble ikke bygget. Filteret pa historiske omrader "
                + "mangler da de nye lokalitetene.");
        }

        // SIST, OG DET TAR TID: målt 827 s + 632 s over 134,7 mill. indeksrader.
        // Bufferne står som 'Building' til dette er ferdig, så kallene aggregerer live
        // i mellomtiden — riktige svar, bare tregere.
        try
        {
            await _buffere.ByggOmAsync(cancellationToken);
        }
        catch (Exception feil)
        {
            _logger.LogError(feil,
                "Tellebufferne ble ikke bygget om. De staar som Building, saa oppslaget "
                + "aggregerer live: riktig, men tregt til neste kjoring.");
        }
    }

    /// <summary>
    /// Én node. Egen inngang fordi det er den vanligste operasjonelle situasjonen —
    /// å reimportere én datakilde uten å røre resten — og fordi det er slik en node
    /// verifiseres mot Artskart 2.
    /// </summary>
    /// <param name="nodeId">Noden.</param>
    /// <param name="changedAfter">
    /// Vannmerke for inkrementell lesing. <c>null</c> leser hele noden.
    /// </param>
    /// <param name="cancellationToken">Avbrytes mellom poster, ikke midt i en runde.</param>
    public async Task<ImportNodeResult> ImportNodeAsync(
        int nodeId,
        DateTime? changedAfter,
        CancellationToken cancellationToken) =>
        await _importService.ImportNodeAsync(nodeId, changedAfter, cancellationToken);

    /// <summary>
    /// Leser én node fra cachen og logger hva som finnes der. Skriver ingenting.
    ///
    /// Egen inngang fordi den hører til verifiseringen av lesestien: den kjøres manuelt
    /// mot en node, og er fortsatt den billigste måten å se om cachen svarer som
    /// forventet.
    /// </summary>
    public async Task ReadNodeAsync(int nodeId, int? maxRecords, CancellationToken cancellationToken)
    {
        await _importService.ReadNodeAsync(nodeId, maxRecords, cancellationToken);
    }
}

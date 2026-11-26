using Artskart3.Core.Application.Import.Writing;
using Artskart3.Core.Application.Maintenance;
using Artskart3.Workers.Maintenance;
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
/// Planen (4.6) vil ha harvest → import → vedlikehold som en kjede. Inntil kjeden
/// finnes ligger importen på egen cron, og <c>ObservationCountJob</c> og
/// <c>DatabaseMaintenanceJob</c> må startes for hånd etterpå.
///
/// KØEN SKAL HA ÉN ARBEIDER, som <c>import_service_process</c> i Artskart 2. To
/// samtidige kjøringer ville skrevet til samme staging-navn og delt lokalitetsbuffer
/// uten lås.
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
/// MERK: ObservationTaxonHierarchy har i dag ingen oppdateringssti — den populeres
/// kun én gang i migrasjon 20260702113806. Den må også vedlikeholdes herfra, og det
/// er fase 7 (<c>DerivedTableMaintainer</c>); ellers blir taksonfiltrering stående på
/// et frosset øyeblikksbilde.
/// </summary>
public class ImportJob
{
    private readonly ImportService _importService;
    private readonly IObservationCountService _tellinger;

    /// <summary>
    /// JOBBEN OG IKKE EN TJENESTE, fordi det ikke finnes noen tjeneste å injisere:
    /// <see cref="DatabaseMaintenanceJob"/> eier SQL-en selv. Å trekke ut et
    /// grensesnitt for én kaller er mer omflytting enn det er verdt.
    /// </summary>
    private readonly DatabaseMaintenanceJob _vedlikehold;

    private readonly ILogger<ImportJob> _logger;

    public ImportJob(
        ImportService importService,
        IObservationCountService tellinger,
        DatabaseMaintenanceJob vedlikehold,
        ILogger<ImportJob> logger)
    {
        _importService = importService;
        _tellinger = tellinger;
        _vedlikehold = vedlikehold;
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
    /// </summary>
    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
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

        await KjørEtterarbeid(resultater, cancellationToken);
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

        var endret = resultater.Any(x => x.Imported > 0 || x.Deleted > 0);

        if (!endret)
        {
            _logger.LogInformation(
                "Ingen poster ble importert eller slettet, så tellingene hoppes over. "
                + "De står som de var, og det er riktig.");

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

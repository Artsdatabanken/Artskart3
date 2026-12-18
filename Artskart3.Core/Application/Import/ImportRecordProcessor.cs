using Artskart3.Core.Application.Import.Annotations;
using Artskart3.Core.Application.Import.Helpers;
using Artskart3.Core.Application.Import.Models;

namespace Artskart3.Core.Application.Import;

/// <summary>
/// Kjører steg-kjeden over én post: <see cref="CacheRecord"/> inn,
/// <see cref="ImportedObservation"/> ut. Skriver ingenting noe sted.
///
/// Port av løkkene i Artskart 2s <c>RecordsProcessor.ProcessRecord</c>, med de samme
/// tre fasene og den samme stoppregelen:
///
/// <list type="number">
/// <item><see cref="ImportStepType.Pre"/> sekvensielt — første avvisning stopper posten</item>
/// <item><see cref="ImportStepType.Parallel"/> samtidig — alle kjører ferdig, så stopper posten hvis noen avviste</item>
/// <item><see cref="ImportStepType.Post"/> sekvensielt — første avvisning stopper posten</item>
/// </list>
///
/// REKKEFØLGEN INNENFOR EN FASE ER DEN STEGENE BLE GITT I. Den er en del av
/// tolkningen (se <see cref="ImportStepType"/>), så kjeden sorterer ikke om.
///
/// LIGGER I CORE, IKKE I WORKERS. Planen plasserer kjøringen i
/// <c>ImportBatchProcessor</c> i Workers, men det som står her er ren tolkning uten
/// infrastruktur — og enhetstestprosjektet ser ikke Workers. Workers eier batching,
/// flush og tilstand; denne klassen eier én post.
///
/// ANNOTASJONENE ANVENDES FØR STEGENE, slik Artskart 2 gjør det, og rekkefølgen er
/// lastbærende — se kommentaren i <see cref="Process"/>. Matcheren er valgfri: er den
/// <c>null</c>, kjører importen uten annotasjoner.
///
/// HASH-SJEKKEN LIGGER I <see cref="Process"/>, på samme sted Artskart 2 har den: etter
/// annotasjonene, før stegkjeden. Se <c>ErUendret</c> for de tre leddene.
/// </summary>
public class ImportRecordProcessor
{
    private readonly IImportStep[] _preSteps;
    private readonly IImportStep[] _parallelSteps;
    private readonly IImportStep[] _postSteps;
    private readonly IImportIdentityStep? _identityStep;
    private readonly AnnotationMatcher? _annotations;

    /// <param name="steps">Stegkjeden for denne nodekjøringen.</param>
    /// <param name="annotations">
    /// Annotasjonene for noden, eller <c>null</c> for å kjøre uten dem.
    ///
    /// MATCHEREN ER BYGGET PER NODE, fordi den indekserer datasettets annotasjoner på
    /// <c>ProxyId</c> ved oppbygging. Det globale settet er det samme for alle noder, men
    /// indeksen er billig nok å bygge om — 5 405 annotasjoner — og alternativet er en
    /// delt tilstand mellom noder som ellers ikke deler noe.
    /// </param>
    public ImportRecordProcessor(
        IEnumerable<IImportStep> steps,
        AnnotationMatcher? annotations = null)
    {
        ArgumentNullException.ThrowIfNull(steps);

        _annotations = annotations;

        var alle = steps.ToArray();

        Steps = alle;

        _preSteps = alle.Where(x => x.StepType == ImportStepType.Pre).ToArray();
        _parallelSteps = alle.Where(x => x.StepType == ImportStepType.Parallel).ToArray();
        _postSteps = alle.Where(x => x.StepType == ImportStepType.Post).ToArray();
        _identityStep = alle.OfType<IImportIdentityStep>().FirstOrDefault();
    }

    /// <summary>
    /// Stegene i kjeden, i den rekkefølgen de ble gitt. Rekkefølgen er en del av
    /// tolkningen, så den er verdt å kunne lese ut — til logg og til test.
    /// </summary>
    public IReadOnlyList<IImportStep> Steps { get; }

    /// <param name="record">Posten fra cachen.</param>
    /// <param name="settings">Innstillingene for nodekjøringen.</param>
    /// <param name="uendret">
    /// Hva index alt har for postene i denne bunten, eller <c>null</c> for å tolke alt om.
    /// <c>null</c> ER BRYTEREN: er oppslaget ikke med, gjøres ingen hopp-over-sjekk. Det
    /// er slik ReIndex og RetryTaxons får tolket alt på nytt, og det tilsvarer Artskart 2s
    /// <c>ReprocessNoHash</c>, som sender et tomt oppslag inn i samme sjekk.
    /// </param>
    public ImportRecordOutcome Process(
        CacheRecord record,
        ImportRunSettings settings,
        IProcessedRecordLookup? uendret = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(settings);

        // Før stegene, fordi de kutter teksten til kolonnelengden.
        MisdecodedUtf8.RepairFreeText(record);

        var observation = new ImportedObservation
        {
            NodeId = settings.NodeId,
            ProcessEngineId = settings.ProcessEngineId,
            DateTimeRecordProcessed = settings.ProcessedAt,
            DateTimeRecordImported = settings.ImportedAt,
            DateLastModified = record.DateLastModified,
            HashCode = record.HashCode,
            HasErrors = false
        };

        var context = new ImportContext { IsDatasetSensitive = settings.IsDatasetSensitive };

        if (record.IsDeleted)
        {
            return ProcessDeleted(record, observation, context);
        }

        // ANNOTASJONENE ANVENDES FØR STEGENE, slik Artskart 2 gjør det
        // (RecordsProcessor.cs:176, før oppgavekjeden starter). Rekkefølgen er
        // lastbærende: en annotasjon kan sette ScientificName, Latitude, Longitude og
        // CoordinateUncertaintyInMeters, og da må taksonomi- og geometristeget se den
        // nye verdien. Kjørte vi dem etter, ville posten blitt tolket på kildens verdi
        // og annotasjonen bare overskrevet resultatet halvveis.
        //
        // HASHEN RØRES IKKE. Artskart 2 regner den om her; se merknaden i
        // AnnotationApplier for hvorfor det ikke er portert.
        IReadOnlyList<AnnotationDto> treff = [];

        if (_annotations is not null)
        {
            treff = _annotations.Match(record);

            if (treff.Count > 0)
            {
                observation.AnnotationOutcomes =
                    AnnotationApplier.Anvend(treff, record, observation, context);

                SkrivGeodeticDatum(record, context);
            }
        }

        // HOPP OVER UENDREDE POSTER. Artskart 2 gjør dette på samme sted
        // (RecordsProcessor.cs:180), altså ETTER at annotasjonene er anvendt og FØR
        // stegkjeden — og plasseringen er ikke tilfeldig: betingelsen trenger
        // annotasjonstreffene, og gevinsten er at hele kjeden slipper å kjøre.
        if (ErUendret(record, settings, uendret, treff))
        {
            return Build(ImportRecordStatus.Unchanged, observation, [], []);
        }

        var warnings = new List<ImportRecordResult>();
        var errors = RunChain(record, observation, context, warnings);

        if (errors.Count > 0)
        {
            return Build(ImportRecordStatus.Rejected, observation, errors, warnings);
        }

        // Først her er alle steg ferdige, og de dynamiske egenskapene kan skrives.
        // Sortering og tegnrømming er Artskart 2s — se DynamicPropertyJson for hvorfor
        // begge måtte matches.
        if (context.DynamicProperties.Count > 0)
        {
            observation.DynamicProperties = DynamicPropertyJson.Serialiser(context.DynamicProperties);
        }

        return Build(ImportRecordStatus.Imported, observation, errors, warnings);
    }

    /// <summary>
    /// Den rene <c>GeodeticDatum</c>-nøkkelen i <c>DynamicProperties</c>, slik Artskart 2
    /// skriver den (<c>RecordsProcessor.cs:310</c>).
    ///
    /// DEN ER IKKE KILDENS DATUM. Artskart 2 skriver den bare i gjenkjøringen av
    /// geometri etter en geometri-annotasjon, og setter FØRST
    /// <c>record.GeodeticDatum = "Wgs84"</c> selv, med begrunnelsen «newObservation.Latitude
    /// is wgs84 now». Verdien er altså Artskart 2s eget arbeidsminne, ikke noe kilden sa.
    /// Målt i gullsettet: 5 734 poster har nøkkelen, og verdien er «Wgs84».
    ///
    /// KILDENS DATUM LIGGER I <c>_original_GeodeticDatum</c>, som geometristeget skriver
    /// når det faktisk transformerer fra ED50 eller EUREF89 — 611 630 poster i BEGGE
    /// basene, altså alt identisk.
    ///
    /// ARTSKART 3 GJENKJØRER IKKE GEOMETRI. Annotasjonene anvendes før stegene, så
    /// geometristeget ser den annoterte verdien i ett pass. Nøkkelen skrives derfor her,
    /// ut fra de samme <c>_original_</c>-sporene gjenkjøringen i Artskart 2 så på — og
    /// <c>record.GeodeticDatum</c> røres IKKE, i motsetning til Artskart 2. Å endre den
    /// ville endret hva geometristeget transformerer fra, altså koordinatene, og det er en
    /// annen sak enn denne kolonnen.
    /// </summary>
    private static void SkrivGeodeticDatum(CacheRecord record, ImportContext context)
    {
        var latEllerLon = context.HasOriginalValue(nameof(record.Latitude))
                          || context.HasOriginalValue(nameof(record.Longitude));

        if (!latEllerLon && !context.HasOriginalValue("CoordinateUncertaintyInMeters")) return;

        // Bare lat/lon utløser den syntetiske verdien. Er det BARE usikkerheten som er
        // annotert, lar Artskart 2 datumet stå, og da skrives kildens verdi — eller
        // ingenting, om kilden ikke oppgav noe.
        var datum = latEllerLon ? "Wgs84" : record.GeodeticDatum;

        if (datum is not null) context.AppendDynamicProperty("GeodeticDatum", datum.Trim());
    }

    /// <summary>
    /// Om posten kan hoppes over. Tre ledd, alle fra Artskart 2
    /// (<c>RecordsProcessor.cs:183-187</c>), og alle må holde.
    ///
    /// <list type="number">
    /// <item>CACHEN ER UENDRET — samme hash som da raden ble skrevet.</item>
    /// <item>TOLKNINGEN ER UENDRET — raden ble skrevet av denne motorversjonen. Bumpes
    /// <c>ProsessEngineHistory</c>, faller alle poster gjennom her, og det er nettopp
    /// slik en ny tolkning rulles ut.</item>
    /// <item>INGEN ANNOTASJON ER NY. Dette leddet er lett å glemme og er det som gjør
    /// resten trygt: annotasjonstjenesten er levende, så en annotasjon lagt til eller
    /// ENDRET etter forrige fullførte kjøring endrer posten uten at hashen rører seg.
    /// Begge tidspunktene sjekkes — en redigert annotasjon har gammel
    /// <c>DatetimeCreated</c>.</item>
    /// </list>
    ///
    /// Uten <paramref name="uendret"/>, uten <c>LastFinished</c> eller uten treff i index
    /// hoppes ingenting over.
    /// </summary>
    private static bool ErUendret(
        CacheRecord record,
        ImportRunSettings settings,
        IProcessedRecordLookup? uendret,
        IReadOnlyList<AnnotationDto> treff)
    {
        if (uendret is null || settings.LastFinished is not { } sist) return false;

        if (uendret.Finn(record.OccurrenceID) is not { } info) return false;

        return record.HashCode == info.HashCode
               && info.ProcessEngineId == settings.ProcessEngineId
               && !treff.Any(x => x.DatetimeCreated > sist || x.DatetimeChanged > sist);
    }

    /// <summary>
    /// En slettet post skal bare identifiseres, ikke tolkes. Uten identitet finnes det
    /// ingenting å slette, og Artskart 2 hopper da stille over posten.
    /// </summary>
    private ImportRecordOutcome ProcessDeleted(
        CacheRecord record,
        ImportedObservation observation,
        ImportContext context)
    {
        _identityStep?.ValidateAndImport(record, observation, context);

        var status = string.IsNullOrWhiteSpace(observation.ProxyId)
            ? ImportRecordStatus.DeletedWithoutIdentity
            : ImportRecordStatus.Deleted;

        return Build(status, observation, [], []);
    }

    /// <summary>
    /// Kjører de tre fasene og gir avvisningene tilbake. Tom liste betyr at posten gikk
    /// gjennom; advarslene samles i <paramref name="warnings"/> underveis.
    /// </summary>
    private List<ImportRecordResult> RunChain(
        CacheRecord record,
        ImportedObservation observation,
        ImportContext context,
        List<ImportRecordResult> warnings)
    {
        var avvisninger = RunSequential(_preSteps, record, observation, context, warnings);
        if (avvisninger.Count > 0) return avvisninger;

        avvisninger = RunParallel(record, observation, context, warnings);
        if (avvisninger.Count > 0) return avvisninger;

        return RunSequential(_postSteps, record, observation, context, warnings);
    }

    private static List<ImportRecordResult> RunSequential(
        IImportStep[] steps,
        CacheRecord record,
        ImportedObservation observation,
        ImportContext context,
        List<ImportRecordResult> warnings)
    {
        foreach (var step in steps)
        {
            var resultat = step.ValidateAndImport(record, observation, context);

            if (resultat.IsWarning) warnings.Add(resultat);
            if (resultat.IsAccepted) continue;

            return [resultat];
        }

        return [];
    }

    /// <summary>
    /// Alle steg i den parallelle fasen kjører ferdig før posten eventuelt avvises.
    /// Det er forskjellen fra de sekvensielle fasene: de deler observasjonen, og et
    /// steg som stoppes halvveis etterlater en halvskrevet post.
    ///
    /// KJØRES SEKVENSIELT, IKKE SAMTIDIG — og det er en bevisst retting.
    /// Artskart 2 har to tasks av denne typen, <c>ImportGeometry</c> og
    /// <c>ImportMedia</c>, og starter dem med <c>Task.Run</c> + <c>WaitAll</c> på samme
    /// <c>Observation</c>. Begge legger til i <c>ObservationTags</c> (geometri
    /// <c>QualityIssue</c>, media <c>HasImage</c>), begge skriver til
    /// <c>AssociatedReferences</c>, og begge kan skrive til <c>Notes</c>. To tråder som
    /// legger til i samme liste er ikke trygt: en tagg kan forsvinne, og i verste fall
    /// kaster listen. Gevinsten er null — geometristeget er det tunge, og to oppgaver
    /// gir ingen parallellitet verdt navnet.
    ///
    /// Rekkefølgen er stegenes listerekkefølge, altså den samme som i Artskart 2s
    /// <c>CreateImportServiceTasks</c>: geometri før media.
    /// </summary>
    private List<ImportRecordResult> RunParallel(
        CacheRecord record,
        ImportedObservation observation,
        ImportContext context,
        List<ImportRecordResult> warnings)
    {
        if (_parallelSteps.Length == 0) return [];

        var resultater = new List<ImportRecordResult>(_parallelSteps.Length);

        foreach (var step in _parallelSteps)
        {
            resultater.Add(step.ValidateAndImport(record, observation, context));
        }

        warnings.AddRange(resultater.Where(x => x.IsWarning));

        return resultater.Where(x => !x.IsAccepted).ToList();
    }

    private static ImportRecordOutcome Build(
        ImportRecordStatus status,
        ImportedObservation observation,
        List<ImportRecordResult> errors,
        List<ImportRecordResult> warnings)
    {
        var utfall = new ImportRecordOutcome
        {
            Status = status,
            Observation = observation
        };

        utfall.Errors.AddRange(errors);
        utfall.Warnings.AddRange(warnings);

        return utfall;
    }
}

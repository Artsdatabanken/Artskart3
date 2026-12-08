using Artskart3.Core.Application.Import.Models;

namespace Artskart3.Core.Application.Import.Annotations;

/// <summary>
/// Finner annotasjonene som gjelder for én post. Port av Artskart 2s
/// <c>AnnotationsIndexer</c> og <c>AnnotationsHelper.FilterAnnotations</c>. Fase 10,
/// plan 4.11.
///
/// TO SETT INN, ETT UT. Artskart 2 henter annotasjoner på to nivåer — de globale med
/// <c>GetForDataset(null)</c> og datasettets med <c>GetForDataset(id)</c> — og slår dem
/// sammen per post. Begge går til samme endepunkt.
///
/// INDEKSERT PÅ ProxyId FØRST. 6 333 av 6 353 annotasjoner i fiksturen peker på konkrete
/// observasjoner, så oppslaget er en ordbok. Bare de 20 resterende må prøves mot
/// filtrene, og det er dem hull A5 handler om: de når ikke fram i Artskart 2 i dag med
/// mindre posten endret seg av andre grunner.
///
/// SLETTEDE FJERNES VED OPPBYGGING, som i Artskart 2 (<c>IsDeleted == false</c>). Det er
/// nettopp derfor sletting ikke tilbakestiller noe: annotasjonen forsvinner bare, og
/// ingenting ber postene den traff om å kjøres på nytt. Hull A6, og det løses av
/// arbeidskøen i plan 4.11.4 lag 3 — ikke her.
///
/// TRE AVVIK FRA ARTSKART 2, ALLE BEVISSTE OG ALLE MERKET I KODEN:
/// polygonfilteret, marine/terrestrial, og presedenssorteringen. Se merknadene.
/// </summary>
public sealed class AnnotationMatcher
{
    private readonly Dictionary<string, AnnotationDto[]> _globalePerProxyId;
    private readonly AnnotationDto[] _globaleFilterbaserte;
    private readonly AnnotationDto[] _heleDatasettet;
    private readonly Dictionary<string, AnnotationDto[]> _datasettPerProxyId;
    private readonly AnnotationDto[] _datasettFilterbaserte;

    public AnnotationMatcher(
        IReadOnlyCollection<AnnotationDto> datasettAnnotasjoner,
        IReadOnlyCollection<AnnotationDto> globaleAnnotasjoner)
    {
        ArgumentNullException.ThrowIfNull(datasettAnnotasjoner);
        ArgumentNullException.ThrowIfNull(globaleAnnotasjoner);

        var globale = globaleAnnotasjoner.Where(x => !x.IsDeleted).ToArray();

        _globalePerProxyId = IndekserPaaProxyId(globale);
        _globaleFilterbaserte = globale.Where(x => !HarObservasjoner(x)).ToArray();

        var datasett = datasettAnnotasjoner.Where(x => !x.IsDeleted).ToArray();

        _heleDatasettet = datasett.Where(GjelderHeleDatasettet).ToArray();
        _datasettPerProxyId = IndekserPaaProxyId(datasett);
        _datasettFilterbaserte = datasett.Where(x => !HarObservasjoner(x)).ToArray();
    }

    /// <summary>
    /// Annotasjonene som gjelder posten, i den rekkefølgen de skal anvendes.
    ///
    /// DUPLIKATER FJERNES PÅ Id, og det er ikke teoretisk: en node med tom
    /// <c>GbifDataSetId</c> får HELE det globale settet som «datasettets annotasjoner».
    /// Målt på node 135 — <c>GetForDataset(00000000-…)</c> svarer identisk med
    /// <c>GetForDataset(null)</c>, 5 405 annotasjoner i begge. Artskart 2 har samme
    /// `Distinct` og slipper dermed unna med dobbelt arbeid i stedet for dobbel
    /// anvendelse.
    ///
    /// SORTERINGEN ER ARTSKART 2s, OG DEN ER FEIL. Her sorteres stigende på
    /// <c>DatetimeCreated</c>, og <c>ApplyAnnotations</c> sorterer så synkende på samme
    /// felt — så filterets sortering er uten virkning, og presedensen bygger på
    /// opprettelsestid i stedet for endringstid. En annotasjon som er REDIGERT senere
    /// taper mot en som ble OPPRETTET senere. Plan 4.11.3 hull A2 sier det skal sorteres
    /// ett sted og på <c>DatetimeChanged</c>. Bevart som det er, fordi gullsettet skal
    /// måles til null først.
    /// </summary>
    public IReadOnlyList<AnnotationDto> Match(CacheRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var proxyId = record.Id ?? string.Empty;

        return GlobaleFor(record, proxyId)
            .Concat(DatasettFor(record, proxyId))
            .GroupBy(x => x.Id)
            .Select(g => g.First())
            .OrderBy(x => x.DatetimeCreated)
            .ToArray();
    }

    private IEnumerable<AnnotationDto> GlobaleFor(CacheRecord record, string proxyId) =>
        (_globalePerProxyId.TryGetValue(proxyId, out var treff) ? treff : [])
        .Concat(_globaleFilterbaserte.Where(a => Passer(a, record)));

    private IEnumerable<AnnotationDto> DatasettFor(CacheRecord record, string proxyId) =>
        _heleDatasettet
            .Concat(_datasettPerProxyId.TryGetValue(proxyId, out var treff) ? treff : [])
            .Concat(_datasettFilterbaserte.Where(a => Passer(a, record)));

    /// <summary>
    /// Filterkjeden for en annotasjon uten konkret postliste.
    ///
    /// TO FILTRE ER IKKE PORTERT, og det er med vilje:
    ///
    /// <list type="bullet">
    /// <item><c>ApplyPolygonFilter</c> — Artskart 3 har NetTopologySuite og kan gjøre
    /// dette bedre enn Artskart 2, men INGEN annotasjon i fiksturen har
    /// <c>PolygonWkt</c> satt. En port uten testdata er en port vi ikke vet virker, og
    /// den hører sammen med arbeidskøen i lag 3 der filteret skal bli en spørring mot
    /// indeksen i stedet for en per-post-sjekk.</item>
    /// <item><c>ApplyMarineFilter</c> og <c>ApplyTerrestrialFilter</c> — begge
    /// returnerer alltid <c>true</c> i Artskart 2, med en TODO i hver. Hull A8. Å gjengi
    /// en no-op som en no-op ville vært å skjule den; her er de utelatt, og
    /// <see cref="HarUportertFilter"/> sier fra i stedet.</item>
    /// </list>
    ///
    /// En annotasjon som bruker et av dem er derfor ikke behandlet, og kalleren må vite
    /// det — ikke oppdage det som et manglende treff.
    /// </summary>
    private static bool Passer(AnnotationDto a, CacheRecord record) =>
        !a.Skip
        && PasserArtsnavn(a, record)
        && PasserDatointervall(a, record)
        && PasserFylke(a, record)
        && !SkalUtelukkePreservedSpecimen(a, record);

    /// <summary>
    /// Bruker annotasjonen et filter som ikke er portert? Da kan ikke treffet avgjøres
    /// her, og kjøringen skal si fra i stedet for å svare feil.
    /// </summary>
    public static bool HarUportertFilter(AnnotationDto annotation)
    {
        ArgumentNullException.ThrowIfNull(annotation);

        // null betyr «ikke oppgitt», og da gjelder filteret ikke — Artskart 2s semantikk.
        return !string.IsNullOrWhiteSpace(annotation.PolygonWkt)
               || annotation.Marine is not null
               || annotation.Terrestrial is not null;
    }

    /// <summary>
    /// Port av <c>ApplyScientificNameFilter</c>. Tomt filter slipper alt gjennom.
    ///
    /// SAMMENLIGNINGEN ER «INNEHOLDER», ikke likhet, og den har et merkelig ledd:
    /// Artskart 2 krever at postens navn inneholder annotasjonens OG at lengdene er
    /// ulike, altså at det er et DELVIS treff. Er navnene like lange — identiske — faller
    /// den gjennom til den vanlige likhetssjekken lenger ned i Artskart 2s metode.
    /// Begge veier ender med treff; rekkefølgen er bare uvant.
    /// </summary>
    private static bool PasserArtsnavn(AnnotationDto a, CacheRecord record)
    {
        if (string.IsNullOrWhiteSpace(a.ScientificName)) return true;
        if (string.IsNullOrWhiteSpace(record.ScientificName)) return false;

        var postnavn = record.ScientificName.Trim();

        if (string.Equals(postnavn, a.ScientificName.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Delvis treff: posten bærer navnet pluss noe mer, typisk forfatterstrengen.
        // Da krever Artskart 2 at ScientificNameWithAuthorship stemmer helt.
        if (postnavn.Contains(a.ScientificName.Trim(), StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(a.ScientificNameWithAuthorship))
        {
            return string.Equals(
                postnavn, a.ScientificNameWithAuthorship.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    /// <summary>
    /// Port av <c>ApplyDateRangeFilter</c>.
    ///
    /// EN POST UTEN DATO SLIPPER GJENNOM. Artskart 2 har det som en konstant,
    /// <c>dateRangeDefaultIfNoRecordDate</c>, og den står på <c>true</c>. Det er en
    /// avgjørelse og ikke en følge: en annotasjon avgrenset til 2010–2015 treffer dermed
    /// også poster uten innsamlingsdato. Bevart, men verdt å spørre fagansvarlig om —
    /// det er samme spørsmål som U5 i sensitivgjennomgangen stiller om maskering.
    /// </summary>
    private static bool PasserDatointervall(AnnotationDto a, CacheRecord record)
    {
        if (a.ObservationFromDate is null && a.ObservationToDate is null) return true;

        var dato = InnsamlingsdatoForFilteret(record);

        if (dato is null) return true;

        if (a.ObservationFromDate is not null && dato < a.ObservationFromDate) return false;
        if (a.ObservationToDate is not null && dato > a.ObservationToDate) return false;

        return true;
    }

    /// <summary>
    /// Datoen datointervallfilteret måler mot. Port av
    /// <c>AnnotationsHelper.GetDateCollected</c>, og den bygger datoen av
    /// <c>YearCollected</c>/<c>MonthCollected</c>/<c>DayCollected</c> — ikke av den
    /// ferdig tolkede <c>DateTimeCollected</c>, som settes senere i kjeden.
    ///
    /// DE TRE COLLECTED-FELTENE, IKKE <c>Year</c>/<c>Month</c>/<c>Day</c>. Darwin Core
    /// har begge par, og cachen fyller bare det første: <c>Year</c> er null på hver post
    /// i gullsettet. Leses <c>Year</c>, blir datoen alltid null, og et datoavgrenset
    /// filter slipper dermed ALT gjennom — målt som 27 poster på gullsett medium, der
    /// seks navnekorreksjoner traff funn samlet inn etter at annotasjonen ble laget.
    /// Merk at <see cref="Steps.ImportSimplePropertiesStep"/> har en annen regel for sitt
    /// eget formål («Collected vinner, ellers Year»); Artskart 2s datofilter har ingen
    /// slik fallback, og porten følger filteret.
    ///
    /// MANGLENDE MÅNED OG DAG BLIR 1. Et funn oppgitt bare med år 2012 regnes som
    /// 1. januar 2012, så en annotasjon avgrenset til «etter 1. mars 2012» treffer det
    /// ikke. Artskart 2s valg, bevart.
    /// </summary>
    private static DateTime? InnsamlingsdatoForFilteret(CacheRecord record)
    {
        if (record.YearCollected <= 0) return null;

        try
        {
            return new DateTime(
                record.YearCollected,
                record.MonthCollected > 0 ? record.MonthCollected : 1,
                record.DayCollected > 0 ? record.DayCollected : 1);
        }
        catch (ArgumentOutOfRangeException)
        {
            // 31. februar og måned 13 finnes i kildedata. Artskart 2 kaster her og feller
            // posten; her svarer vi «ingen dato», som filteret slipper gjennom.
            return null;
        }
    }

    /// <summary>
    /// Port av <c>ApplyStateProvinceFilter</c>. Sammenligner mot postens
    /// <c>StateProvince</c>, som er FRITEKST fra kilden — ofte tom, engelsk, eller med
    /// fylkesnavn fra før sammenslåingen i 2020. Filteret er derfor svakere enn det ser
    /// ut, og i plan 4.11.4 lag 3 erstattes det av et oppslag mot
    /// <c>ObservationEntityIndex</c>.
    ///
    /// Merk at Artskart 2s <c>OutsideSelectedArea</c> inverterer filteret. Feltet står på
    /// alle 6 353 annotasjonene i fiksturen, så det må med.
    /// </summary>
    private static bool PasserFylke(AnnotationDto a, CacheRecord record)
    {
        if (a.StateProvinces.Count == 0) return true;

        var utenfor = a.OutsideSelectedArea;

        return a.StateProvinces.Any(s => utenfor
            ? !string.Equals(s, record.StateProvince, StringComparison.OrdinalIgnoreCase)
            : string.Equals(s, record.StateProvince, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Port av <c>ShouldExcludePreservedSpecimen</c>.</summary>
    private static bool SkalUtelukkePreservedSpecimen(AnnotationDto a, CacheRecord record) =>
        a.ExcludePreservedSpecimen
        && string.Equals(record.BasisOfRecord, "PreservedSpecimen", StringComparison.Ordinal);

    /// <summary>
    /// Port av <c>AnnotationAppliesToWholeDataset</c>: en datasettannotasjon uten
    /// observasjonsliste og uten avgrensende filtre gjelder hele datasettet.
    /// </summary>
    private static bool GjelderHeleDatasettet(AnnotationDto a) =>
        !HarObservasjoner(a)
        && string.IsNullOrWhiteSpace(a.ScientificName)
        && a.ObservationFromDate is null
        && a.ObservationToDate is null
        && string.IsNullOrWhiteSpace(a.PolygonWkt)
        && a.StateProvinces.Count == 0;

    private static bool HarObservasjoner(AnnotationDto a) =>
        a.Observations.Exists(o => !string.IsNullOrWhiteSpace(o.ObservationProxyId));

    private static Dictionary<string, AnnotationDto[]> IndekserPaaProxyId(
        IEnumerable<AnnotationDto> annotasjoner) =>
        annotasjoner
            .Where(HarObservasjoner)
            .SelectMany(a => a.Observations
                .Where(o => !string.IsNullOrWhiteSpace(o.ObservationProxyId))
                .Select(o => (ProxyId: o.ObservationProxyId!, Annotasjon: a)))
            .GroupBy(x => x.ProxyId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Annotasjon).ToArray(), StringComparer.Ordinal);
}

using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services.Interfaces;

namespace Artskart3.Core.Application.Services;

/// <summary>Hvordan en dimensjons bøtter velges ut fra filteret.</summary>
public enum CacheDimensionKind
{
    /// <summary>Én kolonne med én verdi per observasjon. Summering over valgte verdier er eksakt.</summary>
    SingleValue,

    /// <summary>Ordnet verdi som filtreres med fra/til i stedet for medlemskap.</summary>
    Range,

    /// <summary>
    /// En observasjon kan ha flere verdier. Bøtta er hele mengden observasjonen tilhører,
    /// og filterverdiene må slås opp i AreaCountCacheBucketMember først.
    /// </summary>
    MultiValue,
}

/// <summary>Bøttene et filter peker ut innenfor én dimensjon.</summary>
public abstract record BucketSelection;

/// <summary>Et eksplisitt sett. For MultiValue er verdiene medlems-id-er, ikke bøtte-id-er.</summary>
public sealed record BucketSet(IReadOnlyList<int> Values) : BucketSelection;

/// <summary>
/// Et intervall over bøtte-id-en. <paramref name="Months"/> brukes kun av periode, der
/// bøtta er år * 100 + måned og månedsfilteret blir et restledd på modulo 100.
/// </summary>
public sealed record BucketRange(int? From, int? To, IReadOnlyList<int>? Months) : BucketSelection;

/// <summary>Resultatet av å lese én dimensjon ut av et filter.</summary>
public readonly record struct DimensionSelection(bool IsActive, bool IsCacheable, BucketSelection? Buckets)
{
    /// <summary>Dimensjonen er ikke i bruk i dette filteret.</summary>
    public static DimensionSelection Inactive => new(false, true, null);

    /// <summary>Dimensjonen er i bruk, men kan ikke besvares fra bufferen. Hele oppslaget faller gjennom.</summary>
    public static DimensionSelection NotCacheable => new(true, false, null);

    public static DimensionSelection Of(BucketSelection buckets) => new(true, true, buckets);
}

/// <summary>
/// Det et utvalg trenger for å leses ut av et filter.
///
/// Filteret er <see cref="IObservationFilter"/>, ikke <see cref="LocationSearchFilterDto"/>,
/// slik at samme register kan lese både lokasjons- og observasjonsfilteret. Fasett-tallene
/// kommer fra <see cref="ObservationSearchFilterDto"/>, og uten dette måtte registeret
/// duplisseres per DTO. Alle dimensjonene leser bare felter som finnes på grensesnittet.
///
/// MERK at kartutsnittet ikke er med i grensesnittet. Det er riktig for fasett-tallene,
/// som med vilje ikke følger utsnittet, men betyr at et <see cref="LocationSearchFilterDto"/>
/// sendt hit får sin <c>Envelope</c> stilltiende ignorert — kalleren må selv ta hensyn
/// til utsnittet, som <c>AreaCountCacheService</c> gjør via cellene.
/// </summary>
public sealed record CacheDimensionContext(
    IObservationFilter Filter,
    ITaxonHierarchyService TaxonHierarchy,
    IAreaHierarchyService AreaHierarchy);

/// <summary>
/// Én dimensjon i områdebufferen.
/// </summary>
/// <param name="Id">Stabil id. Endres aldri — den ligger i bufferdataene.</param>
/// <param name="Name">Navn for logging og feilsøking.</param>
/// <param name="Kind">Styrer hvordan <paramref name="Select"/>-resultatet tolkes.</param>
/// <param name="SqlExpression">
/// Uttrykket byggejobben grupperer på, dokumentert her slik at dimensjonen beskrives
/// ett sted.
///
/// MERK: en dimensjon lagt til i denne lista er IKKE automatisk med i bygget. Verdien
/// her leses ikke av noe — byggeskriptene har sin egen #dim-liste, og begge to må
/// endres i takt. Blir de ikke det, forskyves pargruppe-id-ene, og bufferen svarer
/// riktige tall for feil par. Det er derfor CountCacheScriptSchemaVersionTests
/// sammenligner listene, og hvorfor det ikke er nok å oppdatere @SchemaVersion.
/// </param>
/// <param name="Select">Leser dimensjonen ut av filteret.</param>
public sealed record CacheDimension(
    byte Id,
    string Name,
    CacheDimensionKind Kind,
    string SqlExpression,
    Func<CacheDimensionContext, DimensionSelection> Select);

/// <summary>
/// Dimensjonene områdebufferen dekker, og pargruppe-id-ene for toernivået.
///
/// GEOGRAFI ER ÉN DIMENSJON
/// Kommune, fylke, Svalbard, verneområde og havområde er ikke fem dimensjoner, men én.
/// <c>ComputeFilteredAreaCounts</c> ORer dem sammen i én semi-join, så et utvalg over
/// flere av dem er en union — og en union lar seg ikke sette sammen av separate
/// dimensjoner uten et korreksjonsledd som ville krevd et tredje bøttenivå.
///
/// Målt alternativ: splittet i kommune/fylke og vern/hav/Svalbard ble toernivået
/// 4 316 084 rader mot 3 630 515 for én samlet dimensjon — altså større, ikke mindre,
/// fordi splittingen dobler antall par mot alle de andre dimensjonene.
///
/// Geografi har ingen NULL-bøtte: målt 0 indeksrader hører til observasjoner uten
/// område. Hver observasjon ligger i minst ett.
///
/// Katalognummer er heller ikke med: <c>ObservationIds</c> er en vilkårlig liste løst opp av
/// typeahead-endepunktet, uten noe endelig vokabular å bøtte på. Den trenger det heller
/// ikke — id-ene er allerede slått opp, så filteret er et seek på klyngeindeksen.
///
/// TAKSON
/// Kun ordensnivå. Alle taksontilfeller over ett sekund er Class eller høyere og
/// konverteres allerede til ordener av <c>ApplyTaxonFilterToEntityIndex</c>. Familie
/// (757 ms), slekt (742 ms) og art (725 ms) ligger i den raske enden og ville kostet
/// 865 000 ekstra bufferrader for ingen gevinst.
/// </summary>
public static class AreaCountCacheDimensions
{
    /// <summary>
    /// Bøtta for rader der kildekolonnen er NULL. Velges aldri av et filter — et filter
    /// peker alltid ut konkrete verdier eller et intervall — men byggejobben trenger et
    /// sted å legge radene, og intervalloppslag må kunne utelukke dem eksplisitt.
    /// </summary>
    public const int NullBucket = int.MinValue;

    /// <summary>Rangnivået takson-dimensjonen er bygget på (orden).</summary>
    public const int TaxonRankOrder = 11;

    /// <summary>
    /// Id 1 og 14-17 står ledige. De var bool-dimensjonene — bilder, annotering,
    /// sensitivitet, artsbestemmelse og opprinnelse — og ligger nå i
    /// <see cref="FilterMask"/> som en tredje nøkkel på hver bufferrad i stedet.
    ///
    /// De kan trygt gjenbrukes: <see cref="SchemaVersion"/> hasher både id, Kind og
    /// navn, så en ny dimensjon på id 1 gir ny versjon, og bufferen bygges om før
    /// den leses. Hullene er bare et spor av historikken.
    /// </summary>
    public static readonly IReadOnlyList<CacheDimension> All =
    [
        new(2, "Regstatus", CacheDimensionKind.SingleValue, "RegistrationStatusId",
            c => c.Filter.RegistrationStatusId is { } status
                ? DimensionSelection.Of(new BucketSet([status]))
                : DimensionSelection.Inactive),

        // Atferd er tinyint på indekstabellen. Verdiene filtreres til tinyint-området
        // før de brukes, akkurat som i ApplyCommonFilters: C# caster unchecked, så
        // (byte)257 ville blitt 1. Er alle utenfor området blir bøttesettet tomt, og
        // oppslaget returnerer ingen treff — aldri ufiltrert.
        new(3, "Atferd", CacheDimensionKind.SingleValue, "BehaviorId",
            c => c.Filter.BehaviorIds?.Length > 0
                ? DimensionSelection.Of(new BucketSet(
                    c.Filter.BehaviorIds.Where(id => id is >= byte.MinValue and <= byte.MaxValue).Distinct().ToArray()))
                : DimensionSelection.Inactive),

        new(4, "Funntype", CacheDimensionKind.SingleValue, "BasisOfRecordId",
            c => Set(c.Filter.BasisOfRecordIds)),

        new(5, "Kategori", CacheDimensionKind.SingleValue, "CategoryId",
            c => Set(c.Filter.CategoryIds)),

        new(6, "Institusjon", CacheDimensionKind.SingleValue, "InstitutionOrgId",
            c => Set(c.Filter.OrganizationIds)),

        new(7, "Taksongruppe", CacheDimensionKind.SingleValue, "TaxonGroupId",
            c => Set(c.Filter.TaxonGroupIds)),

        new(8, "Takson", CacheDimensionKind.SingleValue, "OrderTaxonId", SelectTaxonOrders),

        // Funn uten datasett skal være med når datasett utelates, og de finnes ikke i bufferen.
        new(9, "Datasett", CacheDimensionKind.SingleValue, "DatasetOrgId",
            c => c.Filter.ExcludeDatasets && c.Filter.DatasetOrgIds?.Length > 0
                ? DimensionSelection.NotCacheable
                : Set(c.Filter.DatasetOrgIds)),

        // Bøtta er år * 100 + måned. Årsintervallet blir et rekkeviddeoppslag på
        // klyngeindeksen, månedsutvalget et restledd på modulo 100.
        new(10, "Periode", CacheDimensionKind.Range,
            "YEAR(DateTimeCollected) * 100 + MONTH(DateTimeCollected)", SelectPeriod),

        new(11, "Koordpresisjon", CacheDimensionKind.Range, "CoordinatePrecisionInMeters",
            c => c.Filter.CoordinatePrecision is { } precision && (precision.From.HasValue || precision.To.HasValue)
                ? DimensionSelection.Of(new BucketRange(precision.From, precision.To, null))
                : DimensionSelection.Inactive),

        new(12, "Geografi", CacheDimensionKind.MultiValue, "EntityTypeId IN (1,2,3,4,6)", SelectGeography),

        new(13, "Prosjekt", CacheDimensionKind.MultiValue, "ObservationProject.ProjectOrgId",
            c => Set(c.Filter.ProjectOrgIds)),

    ];

    /// <summary>
    /// Områdetypene geografi-dimensjonen dekker, slik semi-joinen i
    /// ComputeFilteredAreaCounts gjør det.
    /// </summary>
    public const int AreaTypeMunicipality = 1;
    public const int AreaTypeCounty = 2;
    public const int AreaTypeRestricted = 3;
    public const int AreaTypeOcean = 4;
    public const int AreaTypeSvalbard = 6;

    /// <summary>
    /// Medlems-id-ene i geografi-dimensjonen må skille på områdetype: kommune 4206 og
    /// verneområde 4206 er ulike områder. De pakkes derfor som type * denne faktoren
    /// pluss id. Største observerte id er 5636 (kommune), så 1 000 000 gir rikelig rom
    /// og holder tallet lesbart i feilsøking: 1004206 er «kommune 4206».
    /// </summary>
    public const int AreaTypeFactor = 1_000_000;

    public static int PackAreaMember(int areaTypeId, int entityId) => areaTypeId * AreaTypeFactor + entityId;

    /// <summary>
    /// Leser hele det geografiske utvalget ut som medlems-id-er.
    ///
    /// HVORFOR ÉN DIMENSJON
    /// Semi-joinen ORer kommune, fylke, Svalbard, verneområde og havområde sammen i ett
    /// uttrykk. Et utvalg som spenner over flere av dem er altså én union, ikke flere
    /// uavhengige filtre — og en union lar seg ikke sette sammen av separate dimensjoner
    /// uten et korreksjonsledd som ville krevd et tredje bøttenivå.
    ///
    /// Som én dimensjon forsvinner problemet: observasjonen ligger i nøyaktig én bøtte,
    /// bøtta inneholder alle områdene den tilhører, og «kommune X eller havområde Y» blir
    /// summen av bøttene hvis mengde skjærer utvalget. Hver observasjon telles én gang.
    ///
    /// Det er også det som gjør overlappene ufarlige: kommune og fylke overlapper 100 %,
    /// havområde og Svalbard 100 %, og kommune og havområde med 395 observasjoner. Ingen
    /// av dem krever at koden kjenner hierarkiet.
    ///
    /// FYLKE TREFFER OGSÅ SVALBARD
    /// Semi-joinen matcher <c>EntityTypeId = 6</c> mot <c>countyIds</c>, ikke mot en egen
    /// liste. Et fylkevalg kan derfor treffe Svalbard-områder, og fylke-Fid-ene slås opp
    /// mot begge typene. Uten det ville bufferen svart noe annet enn tellingen.
    ///
    /// ET VALG SOM IKKE LØSER SEG OPP ER IKKE «INGEN FILTER»
    /// Aktiv eller ikke avgjøres av om filteret NEVNTE områder, ikke av om Fid-ene lot
    /// seg slå opp. Avgjorde den på medlemslista, ville et valg der ingen Fid kan tolkes
    /// blitt lest som «ingen geografi valgt», og bufferen hadde svart ufiltrert for hele
    /// landet — mens tellingen svarer tomt for samme filter. En tom bøttemengde gir tomt
    /// resultat, og det er det ene svaret som er trygt.
    /// </summary>
    private static DimensionSelection SelectGeography(CacheDimensionContext c)
    {
        var filter = c.Filter;

        var harOmraadevalg = filter.MunicipalityIds?.Length > 0
            || filter.CountyIds?.Length > 0
            || filter.RestrictedAreaIds?.Length > 0
            || filter.OceanAreaIds?.Length > 0;

        if (!harOmraadevalg)
            return DimensionSelection.Inactive;

        var members = new List<int>();

        foreach (var entityId in c.AreaHierarchy.FidsToEntityIds(filter.MunicipalityIds))
            members.Add(PackAreaMember(AreaTypeMunicipality, entityId));

        foreach (var entityId in c.AreaHierarchy.FidsToEntityIds(filter.CountyIds))
        {
            members.Add(PackAreaMember(AreaTypeCounty, entityId));
            members.Add(PackAreaMember(AreaTypeSvalbard, entityId));
        }

        foreach (var entityId in c.AreaHierarchy.RestrictedAreaFidsToEntityIds(filter.RestrictedAreaIds))
            members.Add(PackAreaMember(AreaTypeRestricted, entityId));

        foreach (var entityId in c.AreaHierarchy.FidsToEntityIds(filter.OceanAreaIds))
            members.Add(PackAreaMember(AreaTypeOcean, entityId));

        return DimensionSelection.Of(new BucketSet(members.Distinct().ToArray()));
    }

    private static DimensionSelection Set(int[]? values) =>
        values?.Length > 0
            ? DimensionSelection.Of(new BucketSet(values.Distinct().ToArray()))
            : DimensionSelection.Inactive;

    /// <summary>
    /// Løser taksonutvalget til ordens-id-er, eller gir opp.
    ///
    /// Bufferen har ett tall per (orden, område). Et takson som ikke kan uttrykkes som
    /// en mengde ordener — art, slekt, familie, eller et mellomnivå som må gå via
    /// ObservationTaxonHierarchy — kan ikke besvares herfra, og hele oppslaget faller
    /// gjennom til spørringen.
    ///
    /// Utvalget er normalisert av TaxonFilterNormalization før dette, så et takson og
    /// dets egen etterkommer opptrer ikke sammen. Uten den normaliseringen ville to
    /// ordener under samme klasse kunne telt de samme radene to ganger.
    /// </summary>
    private static DimensionSelection SelectTaxonOrders(CacheDimensionContext c)
    {
        // UTEN UNDERLIGGENDE TAKSA KAN BUFFEREN IKKE SVARE
        //
        // Bøtta er OrderTaxonId, altså ordenen observasjonen ligger under (eller
        // nærmeste høyere takson) — den teller alltid etterkommerne med. Ber filteret om BARE de valgte taksa,
        // finnes det ingen bøtte som uttrykker det, og et oppslag ville gitt
        // ordenens tall: raskt og for høyt. Spørringen regner det riktig.
        if (c.Filter.TaxonIds?.Length > 0 && !c.Filter.IncludeDescendantTaxa)
            return DimensionSelection.NotCacheable;

        var taxonIds = c.TaxonHierarchy.RemoveRedundantDescendants(c.Filter.TaxonIds);
        if (taxonIds is not { Length: > 0 })
            return DimensionSelection.Inactive;

        var orderIds = new HashSet<int>();
        foreach (var taxonId in taxonIds)
        {
            var rankId = c.TaxonHierarchy.GetTaxonRankId(taxonId);
            if (rankId is null)
                return DimensionSelection.NotCacheable;

            if (rankId == TaxonRankOrder)
            {
                orderIds.Add(taxonId);
                continue;
            }

            // Under ordensnivå: art, slekt, familie og alle mellomnivåer. De finnes ikke
            // som bøtter, og en orden ville vært for vid.
            if (rankId > TaxonRankOrder)
                return DimensionSelection.NotCacheable;

            // Over orden: observasjoner uten orden har bøtta til nærmeste høyere
            // takson, så taksonet selv og alt under det ned til orden dekker alle.
            orderIds.UnionWith(c.TaxonHierarchy.GetTaxonIdsDownToRank(taxonId, TaxonRankOrder));
        }

        return DimensionSelection.Of(new BucketSet(orderIds.ToArray()));
    }

    /// <summary>
    /// Oversetter årsintervallet til bøtteintervallet. Åpne ender beholdes åpne, slik at
    /// bare NULL-bøtta utelukkes — samme som spørringen, der en NULL-dato aldri matcher
    /// en datosammenligning.
    /// </summary>
    private static DimensionSelection SelectPeriod(CacheDimensionContext c)
    {
        var period = c.Filter.Period;
        if (period is null || (period.From is null && period.To is null && !(period.Months?.Any() == true)))
            return DimensionSelection.Inactive;

        return DimensionSelection.Of(new BucketRange(
            period.From is { } fromYear ? fromYear * 100 + 1 : null,
            period.To is { } toYear ? toYear * 100 + 12 : null,
            period.Months?.Length > 0 ? period.Months.Distinct().ToArray() : null));
    }

    /// <summary>
    /// Pargruppe-id for toernivået. Nøkkelen er alltid (lavest id, høyest id), slik at
    /// rekkefølgen filtrene står i ikke påvirker oppslaget.
    /// </summary>
    private static readonly Dictionary<(byte A, byte B), byte> PairIds = BuildPairIds();

    private static Dictionary<(byte, byte), byte> BuildPairIds()
    {
        var ids = All.Select(d => d.Id).OrderBy(id => id).ToArray();
        var pairs = new Dictionary<(byte, byte), byte>();
        var next = 1;

        for (var i = 0; i < ids.Length; i++)
            for (var j = i + 1; j < ids.Length; j++)
            {
                // Pargruppe-id-en er tinyint i databasen (DimensionPairId, og
                // ROW_NUMBER CAST til TINYINT i byggeskriptet). 13 dimensjoner gir 78
                // par, men 23 gir 253 og 24 gir 276 — og da ville C# rullet rundt i
                // stillhet (byte-inkrement er unchecked) mens skriptet feilet med en
                // aritmetisk overflyt. To buffere som nummererer par ulikt svarer
                // riktige tall for feil par, så dette skal stoppe her.
                if (next > byte.MaxValue)
                {
                    throw new InvalidOperationException(
                        $"{ids.Length} dimensjoner gir {ids.Length * (ids.Length - 1) / 2} par, " +
                        $"men pargruppe-id-en er tinyint og rommer {byte.MaxValue}. " +
                        "Utvid DimensionPairId til smallint i både entitetene og byggeskriptene.");
                }

                pairs[(ids[i], ids[j])] = (byte)next++;
            }

        return pairs;
    }

    /// <summary>Antall par bufferen dekker. 13 dimensjoner gir 78.</summary>
    public static int PairCount => PairIds.Count;

    /// <summary>
    /// Pargruppe-id for to dimensjoner, uavhengig av rekkefølge. Kalleren må sortere
    /// bøttene tilsvarende: BucketA hører til dimensjonen med lavest id.
    /// </summary>
    public static byte GetPairId(byte dimensionA, byte dimensionB) =>
        PairIds[dimensionA < dimensionB ? (dimensionA, dimensionB) : (dimensionB, dimensionA)];

    /// <summary>
    /// Beskriver formen på registeret. Legges en dimensjon til, forskyves pargruppe-id-ene,
    /// og en buffer bygget før endringen ville svart på feil par. Oppslaget nekter å bruke
    /// en buffer med annen versjon enn koden som leser den.
    ///
    /// Utregnet med FNV-1a, ikke string.GetHashCode: den siste er randomisert per prosess
    /// og ville gitt ny versjon ved hver omstart.
    /// </summary>
    public static int SchemaVersion { get; } = ComputeSchemaVersion();

    /// <summary>
    /// Radformen i buffertabellene, uavhengig av dimensjonsregisteret.
    ///
    /// Versjonen dekker ikke bare hvilke dimensjoner som finnes, men også hvilke
    /// kolonner en bufferrad har. Legges en kolonne til, står den tom i en buffer
    /// bygget før endringen — og en tom kolonne leses som en gyldig verdi, ikke som
    /// «mangler». Da svarer bufferen raskt og galt, uten en logglinje.
    ///
    /// Bumpes denne, må @SchemaVersion i BÅDE BuildAreaCountCache.sql og
    /// BuildLocationCountCache.sql oppdateres, og begge bufferne bygges på nytt.
    /// Områdebufferen bygges om selv om det var lokasjonsraden som endret seg —
    /// versjonen er delt, og en ekstra ombygging er billigere enn to versjoner
    /// å holde rede på.
    ///
    /// 2: MinRegistrationStatusId og MaxRegistrationStatusId på
    /// LocationCountCacheLevel1.
    /// 3: HiddenByAnnotation i Mask. I en eldre buffer er biten alltid 0, så skjulte
    /// funn ville blitt talt med i standardfilteret.
    /// 4: Takson-bøtta er nærmeste høyere takson når ordenen mangler. En eldre buffer
    /// har dem i NULL-bøtta, og klasser og høyere ville blitt talt for lavt.
    /// </summary>
    private const uint RowLayoutVersion = 4;

    private static int ComputeSchemaVersion()
    {
        unchecked
        {
            const uint offsetBasis = 2166136261;
            const uint prime = 16777619;
            var hash = offsetBasis;

            hash = (hash ^ RowLayoutVersion) * prime;

            foreach (var dimension in All.OrderBy(d => d.Id))
            {
                hash = (hash ^ dimension.Id) * prime;
                hash = (hash ^ (uint)dimension.Kind) * prime;
                foreach (var ch in dimension.Name)
                    hash = (hash ^ ch) * prime;
            }

            return (int)(hash & 0x7FFFFFFF);
        }
    }
}

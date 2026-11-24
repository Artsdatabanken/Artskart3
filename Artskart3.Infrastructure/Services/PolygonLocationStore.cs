using System.Diagnostics;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Persistence;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.Entities;
using Artskart3.Core.Domain.Enums;
using Artskart3.Infrastructure.Persistence.QueryBuilders;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using AssessmentCategory = Artskart3.Core.Domain.Entities.Category;

namespace Artskart3.Infrastructure.Services;

/// <inheritdoc />
/// <remarks>
/// KOLONNER, IKKE OBJEKTER
/// Alt ligger i parallelle arrayer indeksert på en tett observasjonsindeks.
/// 3,9 millioner objekter med ett felt hver ville kostet mer i header enn i
/// data, og skanningen ville blitt pekerjaging i stedet for sekvensiell lesing.
///
/// OBSERVASJONENE ER SORTERT PÅ LOKASJON
/// <c>ObsStart</c> gir start og slutt for hver lokasjons observasjoner,
/// slik at et kartutsnitt kan hoppe over hele lokasjoner uten å røre
/// observasjonene deres. For Oslo-utsnittet er 10 903 av 73 908 lokasjoner
/// aktuelle, så 85 % av observasjonene forbigås uten en eneste sammenligning.
/// Uten den grupperingen måtte hver av de 3,9 millionene i det minste vært lest.
///
/// WKT LIGGER SOM string, IKKE UTF-8
/// 157 MB mot 78 MB. Det dobbelte er betalt med vilje: DTO-en trenger en string,
/// så en byte-representasjon måtte dekodet og allokert per treff — nøyaktig den
/// kostnaden dette skal fjerne. Slik deles samme instans ut, og spørringen
/// kopierer bare en peker.
/// </remarks>
public sealed class PolygonLocationStore : IPolygonLocationStore
{
    private const int Ingen = int.MinValue;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ITaxonHierarchyService _taxonHierarchy;
    private readonly IAreaHierarchyService _areaHierarchy;
    private readonly ILogger<PolygonLocationStore> _logger;

    /// <summary>
    /// DET PUBLISERTE DATASETTET, eller <c>null</c> til det første er bygget.
    ///
    /// ÉN REFERANSE, OG DET ER HELE SIKKERHETSMEKANISMEN. Feltene nedenfor lå tidligere
    /// rett på lageret, og en ombygging tilordnet dem ett for ett — noen tidlig i
    /// lokasjonslastingen, andre langt senere i observasjonslastingen. En leser som alt
    /// var inne i en skanning kunne da lese rad i fra det nye datasettet og rad j fra
    /// det gamle, eller indeksere et nytt <c>ObsId</c> med forskyvninger fra et gammelt
    /// <c>ObsStart</c>. Utfallet er gale antall eller en
    /// <see cref="IndexOutOfRangeException"/>, ikke et tregt svar.
    ///
    /// Å NEKTE NYE LESERE ADGANG HOLDT IKKE. Et <c>_ready = false</c> foran
    /// ombyggingen stopper bare dem som ennå ikke har sjekket; en leser forbi sjekken
    /// leser videre.
    ///
    /// NÅ FANGER HVER LESER REFERANSEN ÉN GANG i en lokal variabel og leser alt derfra.
    /// En referansetilordning er atomær, så hun ser enten det gamle eller det nye
    /// datasettet — aldri en blanding, fordi hvert array kommer fra samme objekt.
    /// <c>volatile</c> gir riktig minnerekkefølge mot byggetråden. Det gamle datasettet
    /// lever så lenge én leser holder det, og GC-en tar det når den siste er ferdig.
    ///
    /// KOSTNADEN ER TOPPMINNET. Under en ombygging finnes begge datasettene samtidig,
    /// altså omtrent det dobbelte av de ~360 MB pluss byggeoverhead. Det må det være
    /// takhøyde for i minnegrensen.
    /// </summary>
    private volatile Datasett? _gjeldende;

    /// <summary>
    /// Ett komplett datasett. Arrayene er mutable fordi byggingen strømmer rader inn og
    /// vokser dem underveis (<c>Voks</c>), men **ingenting skriver til en instans etter
    /// at den er publisert** — byggingen rører bare den som ennå ikke er satt på
    /// <see cref="_gjeldende"/>. Det er den disiplinen som gjør lesingen trygg, og den
    /// er grunnen til at feltene er samlet her framfor på lageret.
    /// </summary>
    private sealed class Datasett
    {
        public string Beskrivelse { get; set; } = "ikke bygget";

        // --- per lokasjon, tett indeks 0..n-1 -----------------------------------
        public int[] LocId = [];
        public int[] East = [];
        public int[] North = [];
        public string?[] Locality = [];
        public string[] Wkt = [];
        public double[] BbMinX = [], BbMinY = [], BbMaxX = [], BbMaxY = [];
        public bool[] ErRutenett = [];

        // Sensitive lokaliteter er rektangler, men unntas rektangelregelen. Samme
        // unntak som databasestien i SearchRepository gjør med IsSensitive.
        public bool[] SensitivLokalitet = [];
        public int[] ObsStart = [];

        // --- per observasjon, sortert på lokasjon --------------------------------
        public int[] ObsId = [];
        public byte[] RegStatus = [];
        public byte[] Behavior = [];          // 0 = ingen
        public bool[] HarBilder = [];
        public bool[] Annotert = [];
        public bool[] Skjult = [];
        public bool[] Sensitiv = [];
        public bool[] UsikkerBestemmelse = [];
        public bool[] Innfoert = [];
        public int[] Funntype = [];
        public int[] Kategori = [];           // Ingen = null
        private HashSet<int> _fremmedartskategorier = [];
        public int[] Institusjon = [];        // Ingen = null
        public int[] Taksongruppe = [];
        public int[] Datasett_ = [];          // Ingen = null
        public int[] Koordpresisjon = [];     // Ingen = null
        public long[] SamletTicks = [];       // long.MinValue = null
        public byte[] Maaned = [];            // 0 = null
        public int[] TaksonIdx = [];          // Ingen = ukjent takson
        public int[] GeoBucketIdx = [];       // Ingen = ingen geografi
        public int[] ProjBucketIdx = [];      // Ingen = ingen prosjekt

        // --- oppslag ------------------------------------------------------------
        public Dictionary<int, int[]> TaksaUnder = new();   // forfader -> tette taksonindekser

        // Observasjonens EGET takson -> tett indeks. Brukes når filteret ber om bare de
        // valgte taksa, uten underliggende.
        public Dictionary<int, int> TettTaksonIdx = new();
        public int TaksonAntall;
        public Dictionary<int, int[]> GeoBucketsForMedlem = new();

        // Lokasjonene i hvert historiske område, av dem som ligger her. Historiske områder
        // finnes ikke i indekstabellen og kan ikke bli geobøtter, men filteret på dem er en
        // lokasjonsmengde, som matrikkelenhetene. Nøklene er alle områdene som var historiske
        // da lageret ble bygget, også de uten lokasjoner her. Null når lastingen feilet.
        public Dictionary<int, int[]>? HistoriskeLokasjoner = new();
        public Dictionary<int, int[]> ProjBucketsForMedlem = new();
        public int GeoBucketAntall, ProjBucketAntall;
    }

    public PolygonLocationStore(
        IServiceScopeFactory scopeFactory,
        ITaxonHierarchyService taxonHierarchy,
        IAreaHierarchyService areaHierarchy,
        ILogger<PolygonLocationStore> logger)
    {
        _scopeFactory = scopeFactory;
        _taxonHierarchy = taxonHierarchy;
        _areaHierarchy = areaHierarchy;
        _logger = logger;
    }

    /// <summary>
    /// Nødbryter. Settes miljøvariabelen til 1, svarer lageret aldri, og alle
    /// polygonkall går mot databasen. Finnes både for å kunne slå av i drift
    /// uten deploy, og for å kunne kjøre de to stiene mot hverandre og
    /// sammenligne svarene — som er den eneste måten å bevise at de er like.
    /// </summary>
    public const string AvBryterVariabel = "ARTSKART_DISABLE_POLYGON_MEMORY";

    private static readonly bool AvSlaatt =
        Environment.GetEnvironmentVariable(AvBryterVariabel) == "1";

    /// <summary>
    /// Tidsavbrudd for byggespørringene, i sekunder.
    ///
    /// Raust, men ENDELIG. Byggingen tar titalls sekunder og skal tåle en treg
    /// database uten å gi opp, men 0 — uendelig — betyr at en blokkert spørring
    /// holder en tilkobling for alltid, uten et eneste signal om at noe står fast.
    /// Et tidsavbrudd gir en loggført feil og databasestien som før.
    /// </summary>
    private const int ByggeTidsavbruddSekunder = 1800;

    public bool IsReady => _gjeldende is not null && !AvSlaatt;

    public string Describe() => _gjeldende?.Beskrivelse ?? "ikke bygget";

    // =======================================================================
    // Spørring
    // =======================================================================

    /// <inheritdoc />
    public IReadOnlyList<LocationPolygonDto>? TryQuery(
        LocationSearchFilterDto filter, int maxResults,
        IReadOnlySet<int>? cadastralLocationIds = null, IReadOnlySet<int>? customAreaLocationIds = null)
    {
        // FANGES ÉN GANG, OG ALT VIDERE LESES FRA DENNE REFERANSEN. Det er dette som
        // gjør en ombygging trygg: publiseringen er én referanseskriving til
        // _gjeldende, så en skanning som alt er i gang fortsetter på det datasettet
        // den startet med. Leses feltene gjennom _gjeldende underveis i stedet, er vi
        // tilbake til å kunne blande gammelt og nytt midt i en skanning.
        //
        // IKKE IsReady HER. Egenskapen leser _gjeldende på nytt, og to lesinger kan gi
        // to ulike datasett.
        var d = _gjeldende;

        if (d is null || AvSlaatt) return null;

        if (filter.CategoryIds?.Any(_fremmedartskategorier.Contains) == true) return null;

        // Matrikkelenhetene og det egendefinerte området slås opp til lokasjoner av
        // kalleren. Uten lokasjonene kan filteret ikke evalueres her.
        if (filter.CadastralUnitIds?.Length > 0 && cadastralLocationIds is null) return null;

        // Et område som ikke var historisk da lageret ble bygget, har lageret ingen
        // lokasjoner for. Databasen har dem.
        if (filter.HistoricalAreaIds?.Length > 0 &&
            (d.HistoriskeLokasjoner is not { } kjente || !filter.HistoricalAreaIds.All(kjente.ContainsKey)))
            return null;

        var eiendom = LokasjonsbaserteValg(d, filter, cadastralLocationIds);

        var egendefinert = filter.CustomAreaWkt != null ? customAreaLocationIds : null;
        if (filter.CustomAreaWkt != null && egendefinert is null) return null;

        var p = BuildPredicate(d, filter, harEiendom: eiendom is not null);

        // Et filter som ikke kan treffe noe. Tomt, aldri ufiltrert.
        if (p.AlltidTomt) return [];

        var envelope = filter.Envelope;
        int minX = 0, maxX = 0, minY = 0, maxY = 0;
        var harUtsnitt = envelope is not null;
        if (harUtsnitt)
        {
            // Samme avkorting som LocationsForFilter.
            minX = (int)envelope!.MinX; maxX = (int)envelope.MaxX;
            minY = (int)envelope.MinY; maxY = (int)envelope.MaxY;
        }

        var antallLok = d.LocId.Length;
        var treff = new List<(int Count, int LocationId, int Index)>(1024);

        for (var loc = 0; loc < antallLok; loc++)
        {
            if (harUtsnitt)
            {
                var e = d.East[loc];
                if (e < minX || e > maxX) continue;
                var n = d.North[loc];
                if (n < minY || n > maxY) continue;
            }

            // Matrikkelenhetene og de historiske områdene OR-es med områdene: en
            // observasjon på en av lokasjonene deres slipper geografisjekken. Uten
            // områdevalg er de hele geografifilteret, og andre lokasjoner hoppes over.
            var iEiendom = eiendom?.Contains(d.LocId[loc]) == true;
            if (eiendom is not null && p.GeoBucket is null && !iEiendom) continue;

            // Det egendefinerte området AND-es med alt annet, også områdene.
            if (egendefinert is not null && !egendefinert.Contains(d.LocId[loc])) continue;

            var slutt = d.ObsStart[loc + 1];
            var antall = 0;
            for (var i = d.ObsStart[loc]; i < slutt; i++)
                if (Matcher(d, i, in p, iEiendom)) antall++;

            if (antall > 0) treff.Add((antall, d.LocId[loc], loc));
        }

        // Samme rekkefølge som databasestien: antall synkende, deretter
        // LocationId stigende. Tiebreakeren er ikke pynt — uten den ville de to
        // stiene valgt ulike lokasjoner ved like tall.
        treff.Sort(static (a, b) =>
        {
            var c = b.Count.CompareTo(a.Count);
            return c != 0 ? c : a.LocationId.CompareTo(b.LocationId);
        });

        var tak = Math.Min(maxResults, treff.Count);
        var resultat = new List<LocationPolygonDto>(tak);

        // Rektangel- og boksfilteret kjører ETTER TOP, som i databasestien.
        // Det er derfor endepunktet ber om 5 000 og leverer 4 452. Flyttes
        // filtreringen før kuttet, endres hvilke polygoner som returneres.
        for (var k = 0; k < tak; k++)
        {
            var (antall, locId, loc) = treff[k];

            if (d.ErRutenett[loc] && !d.SensitivLokalitet[loc]) continue;

            if (harUtsnitt &&
                (d.BbMaxX[loc] < envelope!.MinX || d.BbMinX[loc] > envelope.MaxX ||
                 d.BbMaxY[loc] < envelope.MinY || d.BbMinY[loc] > envelope.MaxY))
                continue;

            resultat.Add(new LocationPolygonDto
            {
                LocationId = locId,
                Locality = d.Locality[loc],
                WktPolygon = d.Wkt[loc],
                ObservationCount = antall,
                IsSensitive = d.SensitivLokalitet[loc],
            });
        }

        // REKKEFØLGEN MATCHER DATABASESTIEN, SOM ER TILFELDIG
        // Der hentes geometrien med «WHERE Id IN (...)» etter at TOP-en er
        // tatt, og SQL Server leverer den i klyngeindeksrekkefølge — altså
        // sortert på LocationId, ikke på antall. Det er ingen kontrakt, bare
        // en bieffekt, men å bevare den gjør dette til en ren ytelsesendring:
        // sammenligningen av de to stiene blir eksakt, rad for rad, og ingen
        // frontend kan overraskes av at rekkefølgen plutselig ble en annen.
        //
        // Utvalget er allerede avgjort over; dette sorterer bare det som skal
        // returneres.
        resultat.Sort(static (a, b) => a.LocationId.CompareTo(b.LocationId));

        return resultat;
    }

    /// <summary>
    /// Predikatet i en form skanningen kan lese uten allokering eller
    /// virtuelle kall. Bool-flagg framfor nullable, og tette bool-arrayer
    /// framfor mengder, fordi dette leses opptil 3,9 millioner ganger.
    /// </summary>
    private readonly struct Predikat
    {
        public bool AlltidTomt { get; init; }

        public HashSet<int>? TaksongruppeSet { get; init; }
        public HashSet<int>? Kategori { get; init; }
        public HashSet<int>? Funntype { get; init; }
        public HashSet<int>? Institusjon { get; init; }
        public HashSet<byte>? Atferd { get; init; }
        public HashSet<int>? ObservasjonsIder { get; init; }
        public HashSet<byte>? Maaneder { get; init; }

        // Egen «satt»-flagg framfor 0 som sentinel: en forespørsel med
        // registrationStatusId = 0 (eller 256, som smalner til 0) ville ellers blitt
        // lest som «ikke satt» og svart med ALLE polygonene, mens spørringsstien
        // svarer tomt for samme filter. Samme mønster som HarBilderSatt.
        public bool RegStatusSatt { get; init; }
        public byte RegStatus { get; init; }
        public HashSet<int>? Datasett { get; init; }
        public bool DatasettUtelates { get; init; }
        public bool HarBilderSatt { get; init; }
        public bool HarBilder { get; init; }

        // Taggfiltrene. Samme «satt»-mønster som HarBilder: false er en gyldig
        // verdi brukeren kan velge, så nullable ville kostet en unboxing per rad
        // i en løkke som kjører millioner av ganger.
        public bool AnnotertSatt { get; init; }
        public bool Annotert { get; init; }
        public bool SkjultSatt { get; init; }
        public bool Skjult { get; init; }
        public bool SensitivSatt { get; init; }
        public bool Sensitiv { get; init; }
        public bool UsikkerBestemmelseSatt { get; init; }
        public bool UsikkerBestemmelse { get; init; }
        public bool InnfoertSatt { get; init; }
        public bool Innfoert { get; init; }

        public int KoordFra { get; init; }           // Ingen = ikke satt
        public int KoordTil { get; init; }
        public long TicksFra { get; init; }          // long.MinValue = ikke satt

        // EKSKLUSIV grense: ticks for 1. januar året etter. Se PeriodBounds —
        // spørringsstien sammenligner på samme måte, og en inklusiv 23:59:59
        // utelot brøkdelene datetime2 faktisk lagrer.
        public long TicksFoer { get; init; }         // long.MinValue = ikke satt

        public bool[]? Takson { get; init; }         // tett taksonindeks -> treffer
        public bool[]? GeoBucket { get; init; }      // tett bucketindeks -> treffer
        public bool[]? ProjBucket { get; init; }
    }

    /// <summary>
    /// Lokasjonene til matrikkelenhetene og de historiske områdene i filteret, som én
    /// mengde, eller null når filteret ikke har noen av dem.
    /// </summary>
    private static IReadOnlySet<int>? LokasjonsbaserteValg(Datasett d, LocationSearchFilterDto filter, IReadOnlySet<int>? matrikkel)
    {
        var harMatrikkel = filter.CadastralUnitIds?.Length > 0;
        var historiske = filter.HistoricalAreaIds;
        if (historiske is not { Length: > 0 } || d.HistoriskeLokasjoner is not { } lokasjoner)
            return harMatrikkel ? matrikkel : null;

        var mengde = harMatrikkel && matrikkel is not null ? new HashSet<int>(matrikkel) : new HashSet<int>();
        foreach (var omraade in historiske)
        {
            if (lokasjoner.TryGetValue(omraade, out var ider)) mengde.UnionWith(ider);
        }
        return mengde;
    }

    private static bool Matcher(Datasett d, int i, in Predikat p, bool iEiendom)
    {
        if (p.TaksongruppeSet is { } tg && !tg.Contains(d.Taksongruppe[i])) return false;

        if (p.Kategori is { } kat)
        {
            var v = d.Kategori[i];
            if (v == Ingen || !kat.Contains(v)) return false;
        }

        if (p.Funntype is { } ft && !ft.Contains(d.Funntype[i])) return false;

        if (p.Institusjon is { } inst)
        {
            var v = d.Institusjon[i];
            if (v == Ingen || !inst.Contains(v)) return false;
        }

        if (p.Atferd is { } atf)
        {
            var v = d.Behavior[i];
            if (v == 0 || !atf.Contains(v)) return false;
        }

        if (p.RegStatusSatt && d.RegStatus[i] != p.RegStatus) return false;

        if (p.Datasett is { } ds)
        {
            var v = d.Datasett_[i];
            var iUtvalget = v != Ingen && ds.Contains(v);
            if (iUtvalget == p.DatasettUtelates) return false;
        }

        if (p.HarBilderSatt && d.HarBilder[i] != p.HarBilder) return false;

        if (p.AnnotertSatt && d.Annotert[i] != p.Annotert) return false;
        if (p.SkjultSatt && d.Skjult[i] != p.Skjult) return false;
        if (p.SensitivSatt && d.Sensitiv[i] != p.Sensitiv) return false;
        if (p.UsikkerBestemmelseSatt && d.UsikkerBestemmelse[i] != p.UsikkerBestemmelse) return false;
        if (p.InnfoertSatt && d.Innfoert[i] != p.Innfoert) return false;

        if (p.KoordFra != Ingen)
        {
            var v = d.Koordpresisjon[i];
            if (v == Ingen || v < p.KoordFra) return false;
        }
        if (p.KoordTil != Ingen)
        {
            var v = d.Koordpresisjon[i];
            if (v == Ingen || v > p.KoordTil) return false;
        }

        if (p.TicksFra != long.MinValue)
        {
            var v = d.SamletTicks[i];
            if (v == long.MinValue || v < p.TicksFra) return false;
        }
        if (p.TicksFoer != long.MinValue)
        {
            var v = d.SamletTicks[i];
            if (v == long.MinValue || v >= p.TicksFoer) return false;
        }

        if (p.Maaneder is { } mnd)
        {
            var v = d.Maaned[i];
            if (v == 0 || !mnd.Contains(v)) return false;
        }

        if (p.ObservasjonsIder is { } ids && !ids.Contains(d.ObsId[i])) return false;

        if (p.Takson is { } tax)
        {
            var t = d.TaksonIdx[i];
            if (t == Ingen || !tax[t]) return false;
        }

        if (p.GeoBucket is { } geo && !iEiendom)
        {
            var b = d.GeoBucketIdx[i];
            if (b == Ingen || !geo[b]) return false;
        }

        if (p.ProjBucket is { } prj)
        {
            var b = d.ProjBucketIdx[i];
            if (b == Ingen || !prj[b]) return false;
        }

        return true;
    }

    /// <summary>
    /// Oversetter filteret. Hver gren speiler ApplyCommonFilters ordrett —
    /// inkludert vaktene der, som at atferds-ID-er utenfor tinyint gir tomt og
    /// ikke ufiltrert.
    /// </summary>
    private Predikat BuildPredicate(Datasett d, LocationSearchFilterDto f, bool harEiendom)
    {
        var tomt = false;

        HashSet<byte>? atferd = null;
        if (f.BehaviorIds?.Length > 0)
        {
            atferd = f.BehaviorIds.Where(x => x is >= byte.MinValue and <= byte.MaxValue)
                                  .Select(x => (byte)x).ToHashSet();
            if (atferd.Count == 0) tomt = true;
        }

        HashSet<byte>? maaneder = null;
        if (f.Period?.Months?.Length > 0)
        {
            maaneder = f.Period.Months.Where(m => m is >= 1 and <= 12).Select(m => (byte)m).ToHashSet();
            // HashSet dedupliserer alt, men spørringsstien må kalle Distinct selv.
            if (maaneder.Count == 0) tomt = true;
        }

        // Takson: samme normalisering og samme hierarkioppslag som
        // ApplyCommonFilters, men mot forfedrene vi bygget ved oppstart.
        //
        // UTEN UNDERLIGGENDE TAKSA treffer vi på observasjonens EGET takson i
        // stedet. Her går det eksakt — d.TaksonIdx[i] ER det egne taksonet — så
        // dette filteret trenger ingen fall-through til databasen, i motsetning
        // til tellebufferne, som bøtter på OrderTaxonId.
        //
        // Normaliseringen gjelder bare den hierarkiske grenen: fjernes en
        // etterkommer når bare de valgte taksa skal treffe, forsvinner et
        // takson brukeren uttrykkelig ba om.
        bool[]? takson = null;
        if (f.TaxonIds is { Length: > 0 } valgteTaksa && !f.IncludeDescendantTaxa)
        {
            takson = new bool[d.TaksonAntall];
            var noenTreff = false;
            foreach (var id in valgteTaksa)
            {
                if (!d.TettTaksonIdx.TryGetValue(id, out var idx)) continue;
                takson[idx] = true;
                noenTreff = true;
            }
            if (!noenTreff) tomt = true;
        }
        else
        {
            var taxonIds = _taxonHierarchy.RemoveRedundantDescendants(f.TaxonIds);
            if (taxonIds is { Length: > 0 })
            {
                takson = new bool[d.TaksonAntall];
                var noenTreff = false;
                foreach (var id in taxonIds)
                {
                    if (!d.TaksaUnder.TryGetValue(id, out var under)) continue;
                    foreach (var idx in under) takson[idx] = true;
                    noenTreff = true;
                }
                if (!noenTreff) tomt = true;
            }
        }

        // Geografi: ORes sammen som i semi-joinen, og fylkes-ID-er slås opp mot
        // BÅDE fylke og Svalbard — akkurat som ellers i løsningen.
        bool[]? geo = null;
        var harOmraade = f.MunicipalityIds?.Length > 0 || f.CountyIds?.Length > 0
                         || f.RestrictedAreaIds?.Length > 0 || f.OceanAreaIds?.Length > 0;
        if (harOmraade)
        {
            var medlemmer = new List<int>();
            foreach (var id in _areaHierarchy.FidsToEntityIds(f.MunicipalityIds))
                medlemmer.Add(AreaCountCacheDimensions.PackAreaMember(AreaCountCacheDimensions.AreaTypeMunicipality, id));
            foreach (var id in _areaHierarchy.FidsToEntityIds(f.CountyIds))
            {
                medlemmer.Add(AreaCountCacheDimensions.PackAreaMember(AreaCountCacheDimensions.AreaTypeCounty, id));
                medlemmer.Add(AreaCountCacheDimensions.PackAreaMember(AreaCountCacheDimensions.AreaTypeSvalbard, id));
            }
            foreach (var id in _areaHierarchy.RestrictedAreaFidsToEntityIds(f.RestrictedAreaIds))
                medlemmer.Add(AreaCountCacheDimensions.PackAreaMember(AreaCountCacheDimensions.AreaTypeRestricted, id));
            foreach (var id in _areaHierarchy.FidsToEntityIds(f.OceanAreaIds))
                medlemmer.Add(AreaCountCacheDimensions.PackAreaMember(AreaCountCacheDimensions.AreaTypeOcean, id));

            geo = new bool[d.GeoBucketAntall];
            var noen = false;
            foreach (var m in medlemmer.Distinct())
            {
                if (!d.GeoBucketsForMedlem.TryGetValue(m, out var buckets)) continue;
                foreach (var b in buckets) geo[b] = true;
                noen = true;
            }
            // Med en matrikkelenhet i tillegg kan treffene fortsatt komme derfra.
            if (!noen && !harEiendom) tomt = true;
        }

        bool[]? proj = null;
        if (f.ProjectOrgIds?.Length > 0)
        {
            // Union over de valgte prosjektene, som geografiblokka over: flere
            // prosjekter er ett ELLER, ikke ett OG.
            proj = new bool[d.ProjBucketAntall];
            var noenProsjekt = false;
            foreach (var prosjektId in f.ProjectOrgIds.Distinct())
            {
                if (!d.ProjBucketsForMedlem.TryGetValue(prosjektId, out var buckets)) continue;
                foreach (var b in buckets) proj[b] = true;
                noenProsjekt = true;
            }
            if (!noenProsjekt) tomt = true;
        }

        return new Predikat
        {
            AlltidTomt = tomt,
            TaksongruppeSet = f.TaxonGroupIds?.Length > 0 ? f.TaxonGroupIds.ToHashSet() : null,
            Kategori = f.CategoryIds?.Length > 0 ? f.CategoryIds.ToHashSet() : null,
            Funntype = f.BasisOfRecordIds?.Length > 0 ? f.BasisOfRecordIds.ToHashSet() : null,
            Institusjon = f.OrganizationIds?.Length > 0 ? f.OrganizationIds.ToHashSet() : null,
            Atferd = atferd,
            ObservasjonsIder = f.ObservationIds?.Length > 0 ? f.ObservationIds.ToHashSet() : null,
            Maaneder = maaneder,
            RegStatusSatt = f.RegistrationStatusId.HasValue,
            RegStatus = f.RegistrationStatusId is { } rs and >= 0 and <= 255 ? (byte)rs : (byte)0,
            Datasett = f.DatasetOrgIds?.Length > 0 ? f.DatasetOrgIds.ToHashSet() : null,
            DatasettUtelates = f.ExcludeDatasets,
            HarBilderSatt = f.WithImages.HasValue,
            AnnotertSatt = f.ChangedByAnnotation.HasValue,
            Annotert = f.ChangedByAnnotation ?? false,
            SkjultSatt = f.HiddenObservations.RequiredHiddenValue().HasValue,
            Skjult = f.HiddenObservations.RequiredHiddenValue() ?? false,
            SensitivSatt = f.Sensitive.HasValue,
            Sensitiv = f.Sensitive ?? false,
            UsikkerBestemmelseSatt = f.UncertainIdentification.HasValue,
            UsikkerBestemmelse = f.UncertainIdentification ?? false,
            InnfoertSatt = f.Introduced.HasValue,
            Innfoert = f.Introduced ?? false,
            HarBilder = f.WithImages ?? false,
            KoordFra = f.CoordinatePrecision?.From ?? Ingen,
            KoordTil = f.CoordinatePrecision?.To ?? Ingen,
            TicksFra = f.Period?.From is { } fra ? PeriodBounds.InclusiveLower(fra).Ticks : long.MinValue,
            TicksFoer = f.Period?.To is { } til ? PeriodBounds.ExclusiveUpper(til).Ticks : long.MinValue,
            Takson = takson,
            GeoBucket = geo,
            ProjBucket = proj,
        };
    }

    // =======================================================================
    // Bygging
    // =======================================================================

    /// <inheritdoc />
    public async Task BuildAsync(CancellationToken cancellationToken = default)
    {
        // TRYGG Å KALLE OM IGJEN MENS TJENESTEN SVARER. Alt bygges inn i en lokal
        // Datasett-instans som ingen leser ser, og publiseres til slutt med én
        // referanseskriving til det volatile _gjeldende. Leserne fanger referansen én
        // gang hver, så de ser enten det gamle eller det nye datasettet — aldri en
        // blanding. Det gamle serverer trafikk gjennom hele byggingen.
        //
        // KASTER DEN, PUBLISERES INGENTING. Da står det forrige datasettet urørt, og
        // det er riktig: et halvbygget datasett er verre enn et gammelt.
        var d = new Datasett();

        var klokke = Stopwatch.StartNew();
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<IArtsKartDbContext>();

        var lokIndeks = await LastLokasjonerAsync(d, context, cancellationToken);
        _fremmedartskategorier = (await context.Set<AssessmentCategory>().AsNoTracking()
            .Where(category => !category.IsDeleted && category.CategoryType.Name == "Fremmedart")
            .Select(category => category.Id)
            .ToListAsync(cancellationToken)).ToHashSet();

        var lokIndeks = await LastLokasjonerAsync(context, cancellationToken);
        _logger.LogInformation("PolygonLocationStore: {Antall} lokasjoner etter {Sek}s",
            d.LocId.Length, klokke.Elapsed.TotalSeconds.ToString("F1"));

        var taksonIdx = await LastTaksonomiAsync(d, context, cancellationToken);
        _logger.LogInformation("PolygonLocationStore: {Takson} takson etter {Sek}s",
            d.TaksonAntall, klokke.Elapsed.TotalSeconds.ToString("F1"));

        await LastObservasjonerAsync(d, context, lokIndeks, taksonIdx, cancellationToken);
        _logger.LogInformation("PolygonLocationStore: {Geo} geobøtter, {Proj} prosjektbøtter",
            d.GeoBucketAntall, d.ProjBucketAntall);

        // Uten de historiske områdene kan resten av lageret brukes som før. Filtre med
        // historiske områder går da til databasen, se TryQuery.
        try
        {
            await LastHistoriskeOmraaderAsync(d, context, cancellationToken);
            _logger.LogInformation("PolygonLocationStore: {Omraader} historiske områder etter {Sek}s",
                d.HistoriskeLokasjoner!.Count, klokke.Elapsed.TotalSeconds.ToString("F1"));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            d.HistoriskeLokasjoner = null;
            _logger.LogWarning(ex, "PolygonLocationStore: historiske områder kunne ikke lastes, de slås opp i databasen");
        }

        d.Beskrivelse = $"{d.LocId.Length:N0} lokasjoner, {d.ObsId.Length:N0} observasjoner, " +
                        $"bygget på {klokke.Elapsed.TotalSeconds:F1}s";

        // PUBLISERINGEN. Én skriving, og fra dette punktet rører byggingen ingenting.
        _gjeldende = d;

        _logger.LogInformation("PolygonLocationStore klar: {Beskrivelse}", d.Beskrivelse);
    }

    /// <summary>
    /// Lokasjonene, med WKT, omsluttende boks og rutenettflagg regnet ut én
    /// gang. Det er her NTS-materialiseringen og AsText() betales — 130 ms per
    /// kall i databasestien, her én gang totalt.
    /// </summary>
    private async Task<Dictionary<int, int>> LastLokasjonerAsync(
        Datasett d, IArtsKartDbContext context, CancellationToken ct)
    {
        var rader = await context.Set<Location>().AsNoTracking()
            .Where(l => LocationGeometryRules.TegnedeGeometrityper.Contains(l.GeometryTypeId) && l.Geometry != null)
            .OrderBy(l => l.Id)
            .Select(l => new { l.Id, l.East, l.North, l.Locality, l.Geometry, l.LookupId })
            .ToListAsync(ct);

        var n = rader.Count;
        d.LocId = new int[n]; d.East = new int[n]; d.North = new int[n];
        d.Locality = new string?[n]; d.Wkt = new string[n];
        d.BbMinX = new double[n]; d.BbMinY = new double[n];
        d.BbMaxX = new double[n]; d.BbMaxY = new double[n];
        d.ErRutenett = new bool[n];
        d.SensitivLokalitet = new bool[n];

        var indeks = new Dictionary<int, int>(n);
        for (var i = 0; i < n; i++)
        {
            var r = rader[i];
            d.LocId[i] = r.Id; d.East[i] = r.East; d.North[i] = r.North; d.Locality[i] = r.Locality;

            var wkt = r.Geometry!.AsText();
            d.Wkt[i] = wkt;
            d.ErRutenett[i] = LocationGeometryRules.IsRectangularPolygon(wkt);
            d.SensitivLokalitet[i] = LocationGeometryRules.ErSensitivLokalitet(r.LookupId);

            var env = r.Geometry.EnvelopeInternal;
            d.BbMinX[i] = env.MinX; d.BbMinY[i] = env.MinY;
            d.BbMaxX[i] = env.MaxX; d.BbMaxY[i] = env.MaxY;

            indeks[r.Id] = i;
        }

        return indeks;
    }

    /// <summary>
    /// Hvilke av lokasjonene her som ligger i hvert historiske område. Samme
    /// lokasjonsutvalg som LastLokasjonerAsync, så bare noen titusen rader kommer ut av
    /// LocationAreas.
    /// </summary>
    private async Task LastHistoriskeOmraaderAsync(Datasett d, IArtsKartDbContext context, CancellationToken ct)
    {
        var historiske = context.Set<Area>().Where(a => !a.IsCurrent).Select(a => a.Id);

        var rader = await LocationAreaLinks.All(context)
            .Where(la => historiske.Contains(EF.Property<int>(la, LocationAreaLinks.AreaId)))
            .Join(context.Set<Location>().Where(l => LocationGeometryRules.TegnedeGeometrityper.Contains(l.GeometryTypeId) && l.Geometry != null),
                la => EF.Property<int>(la, LocationAreaLinks.LocationId), l => l.Id,
                (la, l) => new { AreaId = EF.Property<int>(la, LocationAreaLinks.AreaId), LocationId = l.Id })
            .ToListAsync(ct);

        // Også områdene uten lokasjoner her, så de gir et tomt svar i stedet for et oppslag i
        // databasen.
        var utenLokasjoner = await historiske.ToListAsync(ct);

        var lokasjoner = rader
            .GroupBy(r => r.AreaId)
            .ToDictionary(g => g.Key, g => g.Select(r => r.LocationId).ToArray());
        foreach (var id in utenLokasjoner) lokasjoner.TryAdd(id, []);
        d.HistoriskeLokasjoner = lokasjoner;
    }

    /// <summary>
    /// Leser bøttemedlemskapet som forberedelsen nettopp bygget i tempdb.
    ///
    /// BØTTENE NUMMERERES HER, IKKE LÅNT FRA AreaCountCacheBucketMember
    /// Det var fristende å låne dem — områdebufferen har allerede nøyaktig
    /// denne strukturen — men det ville koblet minnelageret til at et annet
    /// byggeskript hadde kjørt. Var den tabellen tom, ville hvert geografi- og
    /// prosjektfilter stille returnert null polygoner i stedet for å feile.
    /// Bøttene er billige å regne ut, og selvstendighet er verdt mer enn
    /// gjenbruk her.
    ///
    /// Bøtta er HELE mengden områder en observasjon tilhører, ikke
    /// enkeltområdet. Summerer man per område i stedet, telles en observasjon i
    /// to verneområder to ganger når begge er valgt.
    /// </summary>
    private static Dictionary<int, int> LesBoetter(Datasett d, SqlDataReader leser, bool geografi)
    {
        var forMedlem = new Dictionary<int, List<int>>();
        var tett = new Dictionary<int, int>();

        while (leser.Read())
        {
            var bucketId = leser.GetInt32(0);
            var memberId = leser.GetInt32(1);

            if (!tett.TryGetValue(bucketId, out var idx))
                tett[bucketId] = idx = tett.Count;

            if (!forMedlem.TryGetValue(memberId, out var liste))
                forMedlem[memberId] = liste = [];
            liste.Add(idx);
        }

        var ferdig = forMedlem.ToDictionary(kv => kv.Key, kv => kv.Value.Distinct().ToArray());

        if (geografi) { d.GeoBucketsForMedlem = ferdig; d.GeoBucketAntall = tett.Count; }
        else { d.ProjBucketsForMedlem = ferdig; d.ProjBucketAntall = tett.Count; }

        return tett;
    }


    /// <summary>
    /// Bygger forfedrene per takson, og snur dem til «hvilke takson ligger
    /// under X». Uten den inverteringen måtte hver spørring gått gjennom alle
    /// takson for å finne treffene.
    ///
    /// Forfedrene leses fra ObservationTaxonHierarchy, som er nøyaktig det
    /// GetObservationIdsByTaxonHierarchy filtrerer mot. Hadde vi i stedet
    /// utledet dem fra takson-treet, kunne de to stiene divergert.
    ///
    /// HIERARKIET JOINES MED LEFT JOIN, OG DET ER IKKE LIKEGYLDIG
    /// Den tette taksonindeksen denne bygger brukes til TO ting: å slå opp
    /// forfedre (etterkommer-inklusivt filter), og å treffe observasjonens EGET
    /// takson (uten underliggende taksa). Bare det første trenger en hierarkirad.
    ///
    /// Med INNER JOIN fikk en observasjon uten hierarkirad ingen taksonindeks, og
    /// det eksakte treffet forkastet den stille — mens databasestien finner den,
    /// for den ser bare på Observation.TaxonId. Minnelageret svarte da tomt der
    /// databasen svarte med lokaliteten.
    ///
    /// FORFEDRENE ER PER TAKSON, MENS DATABASEN FILTRERER PER OBSERVASJON
    /// Her ligger en kjent divergens, og den er verdt å lese før noen endrer dette.
    ///
    /// <c>forfedre</c> er nøklet på TaxonId og blir UNIONEN av forfedrene til alle
    /// observasjoner som deler taksonet — spørringen er DISTINCT over (TaxonId,
    /// forfedre), så flere rader for samme takson slås sammen her. Matcher slår så
    /// opp observasjonens eget takson (<c>d.TaksonIdx</c>). Databasestien,
    /// GetObservationIdsByTaxonHierarchy, filtrerer derimot rader i
    /// ObservationTaxonHierarchy og velger ObservationId — altså PER OBSERVASJON.
    ///
    /// To observasjoner deler takson T. Bare den ene har en hierarkirad, som peker
    /// på klassen C. Da inneholder forfedre[T] likevel C, d.TaksaUnder[C] peker på
    /// tett[T], og et etterkommer-inklusivt filter på C treffer BEGGE i
    /// minnelageret. Databasen finner bare den med rad. Resultatet er en lokalitet
    /// for mye og et for høyt antall — og siden minnelageret svarer på alt etter
    /// oppstart, er det dette svaret brukeren ser.
    ///
    /// EN TIDLIGERE UTGAVE AV DENNE KOMMENTAREN SA DET MOTSATTE — at et takson uten
    /// hierarkirad ikke havner i d.TaksaUnder. Det holder bare når INGEN observasjon
    /// av taksonet har en rad.
    ///
    /// IKKE LUKKET, FORDI MENGDEN ER TOM. Målt 23.10.2026 mot
    /// Artskart3IndexProdLikeTestMigrations: 0 av 3 946 488 observasjoner på
    /// polygonlokalitet mangler hierarkirad, og 0 i hele Observation-tabellen gjør
    /// det. Invarianten «hver observasjon har en hierarkirad» holder overalt, og da
    /// kan ingen arve en forfader fra et søsken. Avgjør om det fortsatt stemmer med:
    ///
    ///     SELECT COUNT_BIG(*) FROM dbo.Observation o
    ///     WHERE NOT EXISTS (SELECT 1 FROM dbo.ObservationTaxonHierarchy h
    ///                       WHERE h.ObservationId = o.Id);
    ///
    /// Å lukke hullet krever at LastObservasjonerAsync også joiner
    /// ObservationTaxonHierarchy, for å vite per observasjon om raden finnes — en
    /// join mot en stor tabell i en laster som i dag bruker 46 sekunder.
    /// PolygonLocationStoreIntegrationTests.Delt_takson_der_bare_den_ene_har_hierarkirad_behandles_likt
    /// reproduserer divergensen og står avskrudd med denne begrunnelsen. Slå den på
    /// hvis spørringen over gir noe annet enn 0.
    ///
    /// DET SAMME GJELDER ULIKE FORFEDRE FOR SAMME TAKSON. Har to observasjoner av
    /// takson T hver sin hierarkirad med ULIKE forfedre — for eksempel etter en
    /// taksonomirevisjon der gamle rader ikke er utledet på nytt — blir unionen
    /// {C1, C2}, og et filter på C1 treffer begge her. Det hjelper ikke å spore
    /// hvilke observasjoner som HAR en rad; bare per-observasjon-oppslag løser det.
    /// </summary>
    private async Task<Dictionary<int, int>> LastTaksonomiAsync(Datasett d, IArtsKartDbContext context, CancellationToken ct)
    {
        const string sql = """
            SELECT DISTINCT o.TaxonId,
                h.KingdomTaxonId, h.SubkingdomTaxonId, h.PhylumTaxonId, h.SubphylumTaxonId,
                h.SuperclassTaxonId, h.ClassTaxonId, h.SubclassTaxonId, h.InfraclassTaxonId,
                h.CohortTaxonId, h.SuperorderTaxonId, h.OrderTaxonId, h.SuborderTaxonId,
                h.InfraorderTaxonId, h.SuperfamilyTaxonId, h.FamilyTaxonId, h.SubfamilyTaxonId,
                h.TribeTaxonId, h.SubtribeTaxonId, h.GenusTaxonId, h.SubgenusTaxonId,
                h.SectionTaxonId, h.SpeciesTaxonId, h.SubspeciesTaxonId, h.VarietyTaxonId,
                h.FormTaxonId, h.NotSetTaxonId
            FROM dbo.Observation o
            LEFT JOIN dbo.ObservationTaxonHierarchy h ON h.ObservationId = o.Id
            JOIN dbo.Location l ON l.Id = o.LocationId
            WHERE l.GeometryTypeId IN (2,3,4,5)
            """;

        var tett = new Dictionary<int, int>();
        var forfedre = new Dictionary<int, HashSet<int>>();

        await using (var conn = NyTilkobling(context))
        {
            await conn.OpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.CommandTimeout = ByggeTidsavbruddSekunder;

            await using var leser = await cmd.ExecuteReaderAsync(ct);
            while (await leser.ReadAsync(ct))
            {
                var taxonId = leser.GetInt32(0);
                if (!tett.ContainsKey(taxonId)) tett[taxonId] = tett.Count;

                if (!forfedre.TryGetValue(taxonId, out var sett))
                    forfedre[taxonId] = sett = [];

                for (var c = 1; c <= 26; c++)
                    if (!leser.IsDBNull(c)) sett.Add(leser.GetInt32(c));
            }
        }

        d.TaksonAntall = tett.Count;

        var under = new Dictionary<int, List<int>>();
        foreach (var (taxonId, sett) in forfedre)
        {
            var idx = tett[taxonId];
            foreach (var forfar in sett)
            {
                if (!under.TryGetValue(forfar, out var liste))
                    under[forfar] = liste = [];
                liste.Add(idx);
            }
        }

        d.TaksaUnder = under.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
        d.TettTaksonIdx = tett;
        return tett;
    }

    private async Task LastObservasjonerAsync(
        Datasett d, IArtsKartDbContext context, Dictionary<int, int> lokIndeks,
        Dictionary<int, int> taksonIdx, CancellationToken ct)
    {
        // Sortert på LocationId slik at CSR-oppsettet faller ut av lesingen.
        const string sql = """
            SELECT o.Id, o.LocationId, o.TaxonId, o.TaxonGroupId, o.CategoryId,
                   o.BasisOfRecordId, o.InstitutionOrgId, o.DatasetOrgId,
                   o.RegistrationStatusId, o.BehaviorId, o.HasMediaFiles,
                   o.CoordinatePrecisionInMeters, o.DateTimeCollected, o.MonthCollected,
                   g.BucketId AS GeoBucket, p.BucketId AS ProjBucket,
                   o.ChangedByAnnotation, o.Sensitive, o.UncertainIdentification, o.Introduced,
                   o.HiddenByAnnotation
            FROM dbo.Observation o
            JOIN dbo.Location l ON l.Id = o.LocationId
            LEFT JOIN #geo g ON g.ObservationId = o.Id
            LEFT JOIN #proj p ON p.ObservationId = o.Id
            WHERE l.GeometryTypeId IN (2,3,4,5)
            ORDER BY o.LocationId
            """;

        // Bøttetilordningen bygges i tempdb først; å gjøre den i spørringen
        // over ville kjørt STRING_AGG over hele indekstabellen per rad.
        const string forberedelse = """
            SET QUOTED_IDENTIFIER ON;
            CREATE TABLE #sig (ObservationId INT PRIMARY KEY, Signatur NVARCHAR(4000) COLLATE DATABASE_DEFAULT);
            INSERT #sig
            SELECT i.ObservationId,
                   CAST(STRING_AGG(CAST(i.EntityTypeId * 1000000 + i.EntityId AS VARCHAR(12)), ',')
                        WITHIN GROUP (ORDER BY i.EntityTypeId, i.EntityId) AS NVARCHAR(4000))
            FROM dbo.ObservationEntityIndex i
            JOIN dbo.Observation o ON o.Id = i.ObservationId
            JOIN dbo.Location l ON l.Id = o.LocationId
            WHERE l.GeometryTypeId IN (2,3,4,5) AND i.EntityTypeId IN (1,2,3,4,6)
            GROUP BY i.ObservationId;

            -- Signaturen MAA ikke vaere avkortet. CAST til en kort strengtype
            -- avkorter i stillhet, og to ulike omraademengder som avkortes til
            -- samme tekst faar samme boette - da matcher minnelageret flere
            -- observasjoner enn spoerringen. Feiler dette, logges det og
            -- polygonsoeket bruker databasen som foer.
            IF EXISTS (SELECT 1 FROM #sig WHERE LEN(Signatur) >= 3990)
                THROW 50001, 'Geografi-signaturen kan vaere avkortet. Minnelageret bygges ikke.', 1;

            -- Boettene nummereres her, av signaturene selv. Se LesBoetter for
            -- hvorfor de ikke laanes fra AreaCountCacheBucketMember.
            SELECT Signatur, CAST(DENSE_RANK() OVER (ORDER BY Signatur) AS INT) AS BucketId
            INTO #gb FROM (SELECT DISTINCT Signatur FROM #sig) q;

            SELECT s.ObservationId, b.BucketId INTO #geo FROM #sig s JOIN #gb b ON b.Signatur = s.Signatur;
            CREATE CLUSTERED INDEX ix ON #geo(ObservationId);

            CREATE TABLE #psig (ObservationId INT PRIMARY KEY, Signatur NVARCHAR(4000) COLLATE DATABASE_DEFAULT);
            INSERT #psig
            SELECT pr.ObservationId,
                   CAST(STRING_AGG(CAST(pr.ProjectOrgId AS VARCHAR(12)), ',') WITHIN GROUP (ORDER BY pr.ProjectOrgId) AS NVARCHAR(4000))
            FROM dbo.ObservationProject pr
            JOIN dbo.Observation o ON o.Id = pr.ObservationId
            JOIN dbo.Location l ON l.Id = o.LocationId
            WHERE l.GeometryTypeId IN (2,3,4,5)
            GROUP BY pr.ObservationId;

            IF EXISTS (SELECT 1 FROM #psig WHERE LEN(Signatur) >= 3990)
                THROW 50002, 'Prosjekt-signaturen kan vaere avkortet. Minnelageret bygges ikke.', 1;

            SELECT Signatur, CAST(DENSE_RANK() OVER (ORDER BY Signatur) AS INT) AS BucketId
            INTO #pb FROM (SELECT DISTINCT Signatur FROM #psig) q;

            SELECT s.ObservationId, b.BucketId INTO #proj FROM #psig s JOIN #pb b ON b.Signatur = s.Signatur;
            CREATE CLUSTERED INDEX ix ON #proj(ObservationId);
            """;

        // Bøttemedlemskapet leses tilbake fra de samme signaturene.
        const string boetter = """
            SELECT b.BucketId, CAST(v.value AS INT)
            FROM #gb b CROSS APPLY STRING_SPLIT(b.Signatur, ',') v;

            SELECT b.BucketId, CAST(v.value AS INT)
            FROM #pb b CROSS APPLY STRING_SPLIT(b.Signatur, ',') v;
            """;

        await using var conn = NyTilkobling(context);
        await conn.OpenAsync(ct);

        // Antallet leses på SAMME tilkobling som dataene. Gjøres det på en egen, er
        // de to spørringene ikke engang i samme sesjon, og en import imellom gir flere
        // rader enn arrayene har plass til. Rekkevidden er likevel bare et anslag —
        // to setninger er to øyeblikksbilder — så løkka under vokser arrayene framfor
        // å stole på tallet.
        var antall = await TellAsync(conn,
            "SELECT COUNT_BIG(*) FROM dbo.Observation o JOIN dbo.Location l ON l.Id = o.LocationId WHERE l.GeometryTypeId IN (2,3,4,5)",
            ct);

        var n = (int)antall;
        d.ObsId = new int[n]; d.RegStatus = new byte[n]; d.Behavior = new byte[n];
        d.HarBilder = new bool[n]; d.Funntype = new int[n]; d.Kategori = new int[n];
        d.Institusjon = new int[n]; d.Taksongruppe = new int[n]; d.Datasett_ = new int[n];
        d.Koordpresisjon = new int[n]; d.SamletTicks = new long[n]; d.Maaned = new byte[n];
        d.TaksonIdx = new int[n]; d.GeoBucketIdx = new int[n]; d.ProjBucketIdx = new int[n];
        d.Annotert = new bool[n]; d.Skjult = new bool[n]; d.Sensitiv = new bool[n];
        d.UsikkerBestemmelse = new bool[n]; d.Innfoert = new bool[n];

        var teller = new int[d.LocId.Length + 1];

        await using (var forb = conn.CreateCommand())
        {
            forb.CommandText = forberedelse;
            forb.CommandTimeout = ByggeTidsavbruddSekunder;
            await forb.ExecuteNonQueryAsync(ct);
        }

        // BØTTEKARTENE ER BYGGELOKALE. De lå som felt på lageret, og det var samme
        // felle som arrayene: to byggekjøringer ville skrevet over hverandres kart,
        // og observasjonsraden fått bøtteindeks fra feil datasett. Her lever de bare
        // så lenge denne byggingen gjør.
        Dictionary<int, int> geoTett;
        Dictionary<int, int> projTett;

        await using (var bcmd = conn.CreateCommand())
        {
            bcmd.CommandText = boetter;
            bcmd.CommandTimeout = ByggeTidsavbruddSekunder;
            await using var bleser = await bcmd.ExecuteReaderAsync(ct);
            geoTett = LesBoetter(d, bleser, geografi: true);
            await bleser.NextResultAsync(ct);
            projTett = LesBoetter(d, bleser, geografi: false);
        }

        var i = 0;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = sql;
            cmd.CommandTimeout = ByggeTidsavbruddSekunder;
            await using var leser = await cmd.ExecuteReaderAsync(ct);
            while (await leser.ReadAsync(ct))
            {
                var locId = leser.GetInt32(1);
                if (!lokIndeks.TryGetValue(locId, out var loc)) continue;

                // Kom det flere rader enn antallet lovet, vokser vi framfor å kaste
                // eller å la rader falle ut: en manglende observasjon ville gitt for
                // lave tall uten at noe feilet.
                if (i == d.ObsId.Length) Voks(d, i + 1);

                teller[loc + 1]++;

                d.ObsId[i] = leser.GetInt32(0);
                d.TaksonIdx[i] = !leser.IsDBNull(2) && taksonIdx.TryGetValue(leser.GetInt32(2), out var t) ? t : Ingen;
                d.Taksongruppe[i] = leser.GetInt32(3);
                d.Kategori[i] = leser.IsDBNull(4) ? Ingen : leser.GetInt32(4);
                d.Funntype[i] = leser.GetInt32(5);
                d.Institusjon[i] = leser.IsDBNull(6) ? Ingen : leser.GetInt32(6);
                d.Datasett_[i] = leser.IsDBNull(7) ? Ingen : leser.GetInt32(7);
                d.RegStatus[i] = leser.GetByte(8);
                d.Behavior[i] = leser.IsDBNull(9) ? (byte)0 : leser.GetByte(9);
                d.HarBilder[i] = leser.GetBoolean(10);
                d.Koordpresisjon[i] = leser.IsDBNull(11) ? Ingen : leser.GetInt32(11);
                d.SamletTicks[i] = leser.IsDBNull(12) ? long.MinValue : leser.GetDateTime(12).Ticks;
                d.Maaned[i] = leser.IsDBNull(13) ? (byte)0 : (byte)leser.GetInt32(13);
                d.GeoBucketIdx[i] = leser.IsDBNull(14) ? Ingen : geoTett[leser.GetInt32(14)];
                d.ProjBucketIdx[i] = leser.IsDBNull(15) ? Ingen : projTett[leser.GetInt32(15)];
                d.Annotert[i] = leser.GetBoolean(16);
                d.Sensitiv[i] = leser.GetBoolean(17);
                d.UsikkerBestemmelse[i] = leser.GetBoolean(18);
                d.Innfoert[i] = leser.GetBoolean(19);
                d.Skjult[i] = leser.GetBoolean(20);
                i++;
            }
        }

        // Radene kom sortert på LocationId, så offsettene er bare en
        // kumulativ sum — ingen omstokking trengs.
        d.ObsStart = new int[d.LocId.Length + 1];
        for (var k = 1; k <= d.LocId.Length; k++) d.ObsStart[k] = d.ObsStart[k - 1] + teller[k];

        if (i != d.ObsId.Length) EndreStoerrelse(d, i);
    }

    /// <summary>
    /// Vokser radarrayene til minst <paramref name="minimum"/> plasser.
    ///
    /// Vokser IKKE ved dobling. Oversvømmelsen dette finnes for er per konstruksjon
    /// liten — rader som kom til mellom tellingen og lesningen på samme tilkobling —
    /// og en dobling fra 3,9 millioner ville allokert et helt nytt sett med femten
    /// arrayer, altså ~300 MB ekstra, for å ta imot en håndfull rader. Et påslag på
    /// en åttendedel, minst 1024 plasser, holder kopieringene amortisert billige
    /// uten det spranget. Nedre grense på 1024 er det som gjør at et nulltall fra
    /// tellingen ikke gir én omallokering per rad.
    /// </summary>
    private static void Voks(Datasett d, int minimum)
    {
        var paaslag = Math.Max(1024, d.ObsId.Length / 8);
        var vokst = (int)Math.Min((long)d.ObsId.Length + paaslag, int.MaxValue);
        EndreStoerrelse(d, Math.Max(minimum, vokst));
    }

    /// <summary>
    /// Alle radarrayene er parallelle — rad i betyr det samme i alle femten. De må
    /// derfor endre størrelse sammen; treffer en endring bare noen av dem, leses
    /// resten på feil rad.
    /// </summary>
    private static void EndreStoerrelse(Datasett d, int stoerrelse)
    {
        Array.Resize(ref d.ObsId, stoerrelse); Array.Resize(ref d.RegStatus, stoerrelse);
        Array.Resize(ref d.Behavior, stoerrelse); Array.Resize(ref d.HarBilder, stoerrelse);
        Array.Resize(ref d.Funntype, stoerrelse); Array.Resize(ref d.Kategori, stoerrelse);
        Array.Resize(ref d.Institusjon, stoerrelse); Array.Resize(ref d.Taksongruppe, stoerrelse);
        Array.Resize(ref d.Datasett_, stoerrelse); Array.Resize(ref d.Koordpresisjon, stoerrelse);
        Array.Resize(ref d.SamletTicks, stoerrelse); Array.Resize(ref d.Maaned, stoerrelse);
        Array.Resize(ref d.TaksonIdx, stoerrelse); Array.Resize(ref d.GeoBucketIdx, stoerrelse);
        Array.Resize(ref d.ProjBucketIdx, stoerrelse);
        Array.Resize(ref d.Annotert, stoerrelse); Array.Resize(ref d.Skjult, stoerrelse);
        Array.Resize(ref d.Sensitiv, stoerrelse);
        Array.Resize(ref d.UsikkerBestemmelse, stoerrelse); Array.Resize(ref d.Innfoert, stoerrelse);
    }

    private static SqlConnection NyTilkobling(IArtsKartDbContext context) =>
        new(((DbContext)context).Database.GetConnectionString());

    private static async Task<long> TellAsync(SqlConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = ByggeTidsavbruddSekunder;
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }
}

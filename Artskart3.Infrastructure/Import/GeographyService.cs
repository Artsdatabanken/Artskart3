using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Models;
using Artskart3.Core.Application.Import.Writing;
using Microsoft.Extensions.Logging;
using NetTopologySuite;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.IO;
using Coordinate = NetTopologySuite.Geometries.Coordinate;
using Geometry = NetTopologySuite.Geometries.Geometry;
using Point = NetTopologySuite.Geometries.Point;

namespace Artskart3.Infrastructure.Import;

/// <summary>
/// Geografioppslagene importen gjør. Port av de fire metodene importstien bruker i
/// Artskart 2s <c>GeographyService</c>.
///
/// OMRÅDENE LIGGER I MINNET, IKKE I EN SPØRRING PER POST.
///
/// Artskart 2 kjører én romlig spørring mot <c>Area</c> for hver koordinat, med en
/// retry-løkke som sover et sekund og prøver fem ganger når den feiler. Det er
/// kostnaden i kostnadsmodellen: 4,6 ms per ny lokalitet. Over 5,1 millioner
/// lokaliteter blir det omtrent seks og en halv time — bare på dette oppslaget.
///
/// Områdedataene er små nok til å slippe det: 4 224 rader, 82,9 MB geometri. Lastet én
/// gang i et romlig søketre (<c>STRtree</c>) med forberedte geometrier er oppslaget
/// billig, og retry-løkken er unødvendig — det finnes ikke noe nettverk å feile på.
///
/// MÅLT MOT <c>Artskart3IndexProdLikeTestMigrations</c>, 10 000 oppslag spredt over
/// Norge (<c>GeographyServiceSmokeTests</c>):
///
/// <list type="bullet">
/// <item>Lasting og bygging av treet: 2,3 s, én spørring</item>
/// <item>Minne: 319 MB for 82,9 MB WKB</item>
/// <item>0,134 ms per oppslag, mot Artskart 2s 4,6 ms — 34 ganger raskere</item>
/// <item>Uten forberedte geometrier: 1,58 ms. Kantindeksen er altså det som gjør
/// forskjellen, ikke søketreet alene</item>
/// </list>
///
/// For 5,1 millioner nye lokaliteter er det omtrent elleve minutter mot seks og en
/// halv time. Prisen er 319 MB i workerprosessen, og den er verdt det for en jobb som
/// uansett kjører alene.
///
/// LASTES VED FØRSTE BRUK, ikke i konstruktøren. Importen er en jobb som startes, ikke
/// noe som kjører hele tiden; en worker som ikke importerer skal ikke bruke minnet.
/// Tjenesten er tenkt som singleton per prosess, og lastingen er tråd-trygg.
///
/// ALT ER 25833. Artskart 2 bygger punktene sine som 32633 fordi det er det lagringen
/// var merket med; etter <c>RelabelGeometrySridTo25833</c> er alt 25833, og
/// koordinatene er de samme tallene.
/// </summary>
public class GeographyService : IGeographyService
{
    /// <summary>
    /// Grovt polygon rundt Norge med omliggende havområder. WKT-en er kopiert ordrett
    /// fra Artskart 2 (<c>caNorsk</c>) — den er håndtegnet, og en «opprydding» ville
    /// flyttet grensen for hva som regnes som nær Norge.
    /// </summary>
    private const string NorgePolygonWkt =
        "POLYGON ((1333484 8210294, 1190568 8688625, 783698 9336932, 503262 9308580, "
        + "-425708 8202515, -556834 8020884, -565075 8002376, -266966 6343792, "
        + "-231552 6279616, -149564 6302957, 138121 6411462, 307178 6534437, "
        + "1114892 7797551, 1264943 8070294, 1333484 8210294))";

    private readonly IAreaGeometrySource _source;
    private readonly ICoordinateTransformer _transformer;
    private readonly ILogger<GeographyService> _logger;
    private readonly Lock _låse = new();

    private readonly Geometry _norge;
    private readonly WKTReader _wktReader = new(NtsGeometryServices.Instance);

    private STRtree<IndeksertOmrade>? _tre;
    private Dictionary<(string Municipality, string County), Sentroideoppforing>? _sentroider;

    /// <summary>
    /// Koordinatsystemet områdene i treet er merket med, lest av det første området som
    /// ble lagt inn. <c>null</c> når ingen områder har geometri — da finnes det ingen
    /// treff å feilmerke heller.
    /// </summary>
    private int? _treSrid;

    /// <summary>
    /// <c>ImportOptions.CurrentAreasOnly</c>. Se den for hvorfor standarden er å IKKE
    /// filtrere, altså samme oppførsel som Artskart 2.
    /// </summary>
    private readonly bool _bareGjeldende;

    public GeographyService(
        IAreaGeometrySource source,
        ICoordinateTransformer transformer,
        ILogger<GeographyService> logger,
        ImportOptions? innstillinger = null)
    {
        _source = source;
        _transformer = transformer;
        _logger = logger;
        _bareGjeldende = innstillinger?.CurrentAreasOnly ?? false;

        _norge = _wktReader.Read(NorgePolygonWkt);
        _norge.SRID = CoordinateSystems.Etrs89UtmZone33N;
    }

    public IReadOnlyList<AreaGeometry> GetAreasForCoordinate(int east, int north) =>
        SlåOpp(Punkt(east, north));

    public IReadOnlyList<AreaGeometry> GetAreasForGeometry(Geometry geometri)
    {
        ArgumentNullException.ThrowIfNull(geometri);

        // Treet må lastes før SRID-en kan leses av det.
        var treSrid = HentTreSrid();

        // OMRISSET OG OMRÅDENE MÅ VÆRE I SAMME KOORDINATSYSTEM, og det er ikke noe NTS
        // håndhever: `Intersects` sammenligner tall og ser aldri på SRID. Et omriss i
        // grader mot områder i meter gir derfor ikke en feil — det gir NULL TREFF, og da
        // avviser `ImportGeometryStep` hele posten med `NoHitOnRequiredAreadatasets` som
        // om den lå utenfor Norge. `TryValidateFootprint` leverer alltid 25833, så dette
        // kan bare slå til om en av de to sidene endres; da skal det stoppe høylytt
        // framfor å avvise poster i stillhet.
        if (treSrid is int srid && geometri.SRID != srid)
        {
            throw new InvalidOperationException(
                $"Omrisset er merket SRID {geometri.SRID}, mens områdene i søketreet er "
                + $"merket {srid}. Områdeoppslag fra omriss krever samme koordinatsystem.");
        }

        return SlåOpp(geometri);
    }

    /// <summary>
    /// Områdene en geometri berører. Felles for punktoppslaget og omrissoppslaget —
    /// Artskart 2 bruker samme romlige predikat (<c>STIntersects</c>) i begge, og
    /// forskjellen er bare hvilken geometri som sendes inn.
    /// </summary>
    private IReadOnlyList<AreaGeometry> SlåOpp(Geometry geometri)
    {
        var tre = HentTre();

        // Søketreet gir kandidater ut fra omsluttende rektangler; omrisset må testes
        // presist etterpå.
        //
        // FILTRERER IKKE SOM STANDARD, slik Artskart 2 ikke gjør: verken
        // `TryAreasForCoordinate`, `ImportGeometry` eller `StoreLocation` filtrerer der.
        // En lokalitet kobles til hvert område geometrien berører, gjeldende eller
        // utgått.
        //
        // FILTERET VAR PÅ FOR Å LETTE PARITETSMÅLINGEN, og det kostet poster. Et punkt
        // som bare dekkes av et utgått område ga tom liste, og da avviser
        // `ImportGeometryStep` HELE posten — 32 poster i Pasvik lå 2,7 til 14,5 m
        // utenfor den gjeldende kommunegrensen fordi den nye generasjonen av registeret
        // har fem ganger så mange hjørner. Se ForskjellerAK2OgAK3.md kap. 7n.
        //
        // PRISEN FOR Å SLÅ DET AV er at `Area.ObservationCount` spriker mot Artskart 2:
        // målt på node 43 ga det 444 ekstra koblinger for 133 lokaliteter og en telling
        // på 48 629 mot Artskart 2s 20 160. `ObservationEntityIndex` filtrerer på
        // `IsCurrent = 1` selv, så søket ser det ikke — bare tellingen gjør det.
        //
        // Sentroidtabellen under laster historiske områder uansett: en post som navngir
        // en kommune som ikke finnes lenger skal fortsatt kunne plasseres.
        var treff = tre.Query(geometri.EnvelopeInternal)
            .Where(x => x.Berører(geometri))
            .Select(x => x.Område)
            .Where(x => !_bareGjeldende || x.IsCurrent)
            .ToList();

        // Ingen påkrevd områdetype blant treffene betyr utenfor Norge, og da skal
        // ingenting returneres — heller ikke verneområdet geometrien tilfeldigvis
        // berører.
        //
        // EN HISTORISK KOMMUNE TELLER SOM PÅKREVD TREFF når filteret er av. Det er
        // meningen: geometrien ligger i Norge, registeret har bare ikke en gjeldende
        // polygon som dekker den. Slås `CurrentAreasOnly` på, må treffet være gjeldende,
        // og da forsvinner posten — se kommentaren over.
        if (!treff.Any(x => x.IsRequired)) return [];

        return treff
            .OrderBy(x => x.AreaTypeId)
            .ThenBy(x => x.Fid, StringComparer.Ordinal)
            .ToList();
    }

    public bool CloseToNorway(int east, int north) => _norge.Contains(Punkt(east, north));

    public bool TryValidateFootprint(
        string? footprintWkt,
        string? footprintSrs,
        int decimals,
        out FootprintGeometry? result)
    {
        result = null;

        if (string.IsNullOrWhiteSpace(footprintWkt)) return false;

        if (TryTolk(footprintWkt, footprintSrs, decimals, out result)) return true;

        // Artskart 2s andre forsøk: noen kilder leverer et polygon som ikke er lukket.
        // Førstepunktet limes inn før avslutningsparentesen og omrisset prøves igjen.
        var lukket = LukkRing(footprintWkt);

        return lukket is not null && TryTolk(lukket, footprintSrs, decimals, out result);
    }

    public bool TryGetMunicipalityCentroid(string? municipality, string? county, out CentroidHit? result)
    {
        result = null;

        // «&» skrives «og» i områdenavnene. Artskart 2 gjør samme bytte på begge sider.
        var kommune = Normaliser(municipality);
        var fylke = Normaliser(county);

        if (string.IsNullOrEmpty(kommune)) return false;

        var sentroider = HentSentroider();

        // 1. Kommune og fylke stemmer.
        if (sentroider.TryGetValue((kommune, fylke), out var treff))
        {
            result = treff.Treff with { MatchedOn = "kommune+fylke" };
            return true;
        }

        // 2. Kommunenavnet alene, uansett fylke. Bare et entydig treff gjelder, ellers
        //    får posten ingen koordinat. Avvik fra Artskart 2, som tar et vilkårlig treff.
        var påKommune = EntydigPåKommunenavn(sentroider, kommune, out var flereKommuner);
        if (påKommune is not null)
        {
            result = påKommune with { MatchedOn = "kommunenavn" };
            return true;
        }

        if (flereKommuner) return false;

        // 3. Fylket alene.
        if (fylke.Length > 0 && sentroider.TryGetValue((string.Empty, fylke), out var fylkesTreff))
        {
            result = fylkesTreff.Treff with { MatchedOn = "fylke" };
            return true;
        }

        // 4. Byttet om: kommunenavnet står i fylkesfeltet og omvendt. Vanlig nok i
        //    kildedata at Artskart 2 prøver det.
        if (sentroider.TryGetValue((fylke, kommune), out var byttetTreff))
        {
            result = byttetTreff.Treff with { MatchedOn = "byttet om" };
            return true;
        }

        // Med tomt fylkesfelt ville dette truffet alle fylkene, som har tom kommunedel.
        if (fylke.Length > 0)
        {
            var påFylkeSomKommune = EntydigPåKommunenavn(sentroider, fylke, out var flereFylker);
            if (påFylkeSomKommune is not null)
            {
                result = påFylkeSomKommune with { MatchedOn = "fylkesfeltet som kommunenavn" };
                return true;
            }

            if (flereFylker) return false;
        }

        // 5. Kommunefeltet som fylkesnavn.
        if (sentroider.TryGetValue((string.Empty, kommune), out var kommuneSomFylke))
        {
            result = kommuneSomFylke.Treff with { MatchedOn = "kommunefeltet som fylkesnavn" };
            return true;
        }

        return false;
    }

    /// <summary>
    /// Senterpunktet for et kommunenavn uansett fylke, når det er entydig. Finnes navnet
    /// blant de gjeldende kommunene, teller bare de. Treff med samme senterpunkt og
    /// presisjon regnes som ett. <paramref name="flere"/> er sann når treffene peker
    /// på ulike steder.
    /// </summary>
    private static CentroidHit? EntydigPåKommunenavn(
        Dictionary<(string Municipality, string County), Sentroideoppforing> sentroider,
        string navn,
        out bool flere)
    {
        var kandidater = sentroider
            .Where(x => x.Key.Municipality == navn)
            .Select(x => x.Value)
            .ToList();

        if (kandidater.Any(x => x.Gjeldende)) kandidater = kandidater.Where(x => x.Gjeldende).ToList();

        var steder = kandidater
            .Select(x => x.Treff)
            .DistinctBy(x => (x.Point.X, x.Point.Y, x.PrecisionInMeters))
            .ToList();

        flere = steder.Count > 1;

        return steder.Count == 1 ? steder[0] : null;
    }

    /// <summary>Et senterpunkt i navneoppslaget, og om området er gjeldende.</summary>
    private sealed record Sentroideoppforing(CentroidHit Treff, bool Gjeldende);

    private bool TryTolk(string wkt, string? footprintSrs, int decimals, out FootprintGeometry? result)
    {
        result = null;

        Geometry geometri;

        try
        {
            geometri = _wktReader.Read(wkt);
        }
        catch (Exception e) when (e is ParseException or ArgumentException or FormatException)
        {
            return false;
        }

        // TOPOLOGISK UGYLDIGE OMRISS SKAL BEHOLDES, IKKE AVVISES.
        //
        // Her sto tidligere `|| !geometri.IsValid`. Det er NTS sin vurdering, ikke SQL
        // Servers `STIsValid` som Artskart 2 bruker, og de er ikke enige om
        // selvkryssende polygoner. Paritetsriggen målte følgen på gullsett medium:
        // 37 lokaliteter endte med et PUNKT i Artskart 3 der Artskart 2 har et polygon
        // på opptil 4 994 koordinater. Omrisset falt bort, og lokaliteten ble stedfestet
        // av koordinaten alene — uten at noe ble logget.
        //
        // Artskart 2 avviser ikke; den reparerer. For de 39 omrissene Artskart 3 lagret
        // som ugyldige er `MakeValid()` byte-identisk med det Artskart 2 har lagret, i
        // alle 39. Reparasjonen gjøres derfor på skrivesiden, av SQL Server, der den
        // reproduserer Artskart 2 eksakt — se `PublishSql`.
        //
        // Et tomt omriss er fortsatt ingen geometri og gir `false`.
        if (geometri.IsEmpty) return false;

        GeoPoint? sentroide = null;

        if (ErGrader(geometri, footprintSrs))
        {
            // Senterpunktet i grader hentes FØR transformasjonen — kallstedet bruker det
            // som observasjonens lengde- og breddegrad når posten mangler koordinat.
            var senter = geometri.Centroid;
            sentroide = new GeoPoint(senter.X, senter.Y, CoordinateSystems.Wgs84LatLon);

            geometri.SRID = CoordinateSystems.Wgs84LatLon;
            geometri = _transformer.TransformGeometry(
                geometri, CoordinateSystems.Wgs84LatLon, CoordinateSystems.Etrs89UtmZone33N, 2);
        }
        else
        {
            geometri.SRID = CoordinateSystems.Etrs89UtmZone33N;
        }

        if (decimals != -1) RundAv(geometri, decimals);

        result = new FootprintGeometry(
            geometri,
            geometri.AsText(),
            RadiusAvOmriss(geometri),
            sentroide);

        return true;
    }

    /// <summary>
    /// Er omrisset oppgitt i lengde- og breddegrad? To kjennetegn, begge Artskart 2s:
    /// kilden sier <c>EPSG:4326</c>, eller førstepunktets nordverdi er under 1000 —
    /// en UTM-northing i Norge er over seks millioner, så en verdi på 59 er grader.
    /// </summary>
    private static bool ErGrader(Geometry geometri, string? footprintSrs)
    {
        if (string.Equals(footprintSrs, "EPSG:4326", StringComparison.OrdinalIgnoreCase)) return true;

        var første = geometri.Coordinates.FirstOrDefault();

        return første is not null && første.Y < 1000;
    }

    /// <summary>
    /// Halve diagonalen i det omsluttende rektangelet, slik Artskart 2 regner
    /// presisjonen til et omriss. Taket på 2 000 000 000 er deres — det fanger en
    /// geometri med vrange koordinater før tallet renner over.
    /// </summary>
    private static int RadiusAvOmriss(Geometry geometri)
    {
        var omriss = geometri.EnvelopeInternal;
        var bredde = Math.Abs(omriss.MaxX - omriss.MinX);
        var høyde = Math.Abs(omriss.MaxY - omriss.MinY);
        var radius = 0.5 * Math.Sqrt((bredde * bredde) + (høyde * høyde));

        return radius < 2000000000 ? (int)radius : 2000000000;
    }

    private static void RundAv(Geometry geometri, int decimals)
    {
        foreach (var koordinat in geometri.Coordinates)
        {
            koordinat.X = Math.Round(koordinat.X, decimals, MidpointRounding.ToEven);
            koordinat.Y = Math.Round(koordinat.Y, decimals, MidpointRounding.ToEven);
        }

        geometri.GeometryChanged();
    }

    /// <summary>
    /// Limer førstepunktet inn før avslutningsparentesen, slik Artskart 2 gjør når
    /// første tolkning feiler.
    /// </summary>
    private static string? LukkRing(string wkt)
    {
        if (!wkt.Contains("))", StringComparison.Ordinal)) return null;

        var deler = wkt.Split(',');
        var førstePunkt = deler[0].Split('(').LastOrDefault();

        if (string.IsNullOrWhiteSpace(førstePunkt)) return null;

        return wkt.Replace("))", "," + førstePunkt + "))", StringComparison.Ordinal);
    }

    private static string Normaliser(string? navn)
    {
        if (string.IsNullOrEmpty(navn)) return string.Empty;

        var uten = navn.Contains('&', StringComparison.Ordinal) ? navn.Replace("&", "og") : navn;

        return uten.ToLowerInvariant().Trim();
    }

    /// <summary>
    /// Stedsnavnene kildedata bruker om Svalbard og Jan Mayen, med fid-en de peker på i
    /// Artskart 3.
    ///
    /// HVORFOR EN TABELL OG IKKE EN NAVNEREGEL. Områdene i type 6 heter «Svalbard med
    /// kystnære områder», «Jan Mayen med kystnære områder» og så videre, mens kilden
    /// skriver stedsnavnet alene. Alternativet var å kutte haleleddet av navnet, men det
    /// ville gjort oppslaget avhengig av en navnekonvensjon i dataene. Fid-en er det
    /// stabile i Artskart 3s egen geografi, og tabellen sier eksplisitt hva den
    /// oversetter.
    ///
    /// NAVNENE STÅR NORMALISERT — små bokstaver, trimmet — slik <see cref="Normaliser"/>
    /// leverer dem, så tabellen ikke trenger normaliseres ved hver lasting.
    ///
    /// FID-ENE GJELDER ARTSKART 3, OG BARE DEN. Artskart 2s fid 2102 er Hopen, Artskart
    /// 3s er Kong Karls Land — fid-ene er gjenbrukt mellom basene, så ingen av dem kan
    /// antas å bety det samme. <see cref="Last"/> advarer hvis en fid her ikke finnes
    /// blant områdene, slik at en omnummerering ikke kan slå ut i stillhet.
    /// </summary>
    private static readonly (string Navn, string Fid)[] Øygruppestedsnavn =
    [
        ("svalbard", "2101"),
        ("kong karls land", "2102"),
        ("kvitøya", "2103"),
        ("hopen", "2104"),
        ("bjørnøya", "2105"),
        ("jan mayen", "2201")
    ];

    private static Point Punkt(int east, int north) =>
        new(new Coordinate(east, north)) { SRID = CoordinateSystems.Etrs89UtmZone33N };

    private STRtree<IndeksertOmrade> HentTre()
    {
        if (_tre is not null) return _tre;

        lock (_låse)
        {
            if (_tre is not null) return _tre;

            Last();

            return _tre!;
        }
    }

    private int? HentTreSrid()
    {
        HentTre();

        return _treSrid;
    }

    private Dictionary<(string Municipality, string County), Sentroideoppforing> HentSentroider()
    {
        if (_sentroider is not null) return _sentroider;

        lock (_låse)
        {
            if (_sentroider is not null) return _sentroider;

            Last();

            return _sentroider!;
        }
    }

    /// <summary>
    /// Laster områdene og bygger både søketreet og sentroidordboken. Kalt under lås.
    /// </summary>
    private void Last()
    {
        var klokke = System.Diagnostics.Stopwatch.StartNew();
        var områder = _source.LoadAll();

        var tre = new STRtree<IndeksertOmrade>();

        int? treSrid = null;

        foreach (var område in områder)
        {
            if (område.Geometry.IsEmpty) continue;

            treSrid ??= område.Geometry.SRID;

            tre.Insert(område.Geometry.EnvelopeInternal, new IndeksertOmrade(område));
        }

        // STRtree må bygges før første spørring, og er uforanderlig etterpå.
        tre.Build();

        var manglendeØygruppefider = new List<string>();

        _sentroider = ByggSentroider(områder, manglendeØygruppefider);

        if (manglendeØygruppefider.Count > 0)
        {
            // HARDKODEDE FID-ER SKAL IKKE KUNNE SLUTTE AA VIRKE I STILLHET. Finner vi
            // ikke fid-en et stedsnavn peker paa, mister postene som bare har det
            // navnet posisjonen sin — og det var nettopp feilen tabellen ble lagt inn
            // for aa rette. Da skal det staa i loggen, ikke oppdages i en maaling.
            _logger.LogWarning(
                "Sentroidoppslaget mangler {Antall} oygruppeomrade(r): {Fider}. Poster "
                + "som bare har disse stedsnavnene far ingen posisjon.",
                manglendeØygruppefider.Count, string.Join(", ", manglendeØygruppefider));
        }
        // SRID-en settes FØR treet. HentTreSrid leser den rett etter at HentTre har gitt
        // et ikke-null tre, og rekkefølgen her er det som gjør at den da er satt.
        _treSrid = treSrid;
        _tre = tre;

        klokke.Stop();

        _logger.LogInformation(
            "Lastet {AreaCount} områder og {CentroidCount} sentroider til minnet på {ElapsedMs} ms",
            områder.Count, _sentroider.Count, klokke.ElapsedMilliseconds);
    }

    /// <summary>
    /// Bygger oppslaget fra navn til senterpunkt. Kommuner nøkles på
    /// (kommune, fylke), fylker på (tom, fylke) — samme to former Artskart 2 bruker.
    ///
    /// GJELDENDE OMRÅDE VINNER. Kommunenavn gjenbrukes gjennom kommunereformene, og
    /// uten denne regelen ville en sammenslått kommune fra 1960 kunne overskrive dagens.
    ///
    /// EN KOMMUNE UTEN GJENKJENT FYLKE TAS MED MED TOMT FYLKESNAVN. Artskart 2 slår opp
    /// fylket på <c>ParentFid</c> og kaller <c>.Name</c> på resultatet uten å sjekke for
    /// null — finnes ikke fylket, kaster hele byggingen. Her får kommunen tomt
    /// fylkesnavn i stedet, slik at de øvrige kommunene fortsatt kan slås opp.
    /// </summary>
    private static Dictionary<(string Municipality, string County), Sentroideoppforing> ByggSentroider(
        IReadOnlyList<AreaGeometry> områder,
        List<string> manglendeØygruppefider)
    {
        var fylkerPåFid = områder
            .Where(x => x.AreaTypeId == 2)
            .GroupBy(x => x.Fid, StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.Ordinal);

        var resultat = new Dictionary<(string, string), Sentroideoppforing>();

        void LeggTil((string, string) nøkkel, AreaGeometry område)
        {
            if (resultat.TryGetValue(nøkkel, out var fantes))
            {
                // Finnes nøkkelen fra før, overskrives den bare av et gjeldende område.
                if (!område.IsCurrent || fantes.Gjeldende) return;
            }

            resultat[nøkkel] = new Sentroideoppforing(Sentroide(område), område.IsCurrent);
        }

        foreach (var kommune in områder.Where(x => x.AreaTypeId == 1))
        {
            var fylkesnavn = kommune.ParentFid is not null
                             && fylkerPåFid.TryGetValue(kommune.ParentFid, out var fylke)
                ? Normaliser(fylke.Name)
                : string.Empty;

            LeggTil((Normaliser(kommune.Name), fylkesnavn), kommune);
        }

        foreach (var fylke in områder.Where(x => x.AreaTypeId == 2))
        {
            LeggTil((string.Empty, Normaliser(fylke.Name)), fylke);
        }

        // SVALBARD, BJØRNØYA OG JAN MAYEN LIGGER I TYPE 6, IKKE I 1 ELLER 2.
        //
        // MÅLT 11. november 2026: 5 644 observasjoner mistet posisjonen sin fordi
        // ordboken bare ble bygget av kommuner og fylker. I Artskart 2 er Svalbard
        // BÅDE fylke (fid 21) og kommune (fid 2101), så navnet sto der. I Artskart 3
        // har de samme stedene fått en egen områdetype — «Svalbard, Bjørnøya and Jan
        // Mayen», type 6 — og falt dermed ut av oppslaget.
        //
        // FØLGEN VAR IKKE BARE EN MANGLENDE KOORDINAT. Uten posisjon havnet posten på
        // 0,0 i Guineabukta, traff ingen av de 4 349 områdene, fikk ikke
        // Svalbard-vurderingen, og endte på fastlandets rødlistekategori. 2 955 av
        // 3 923 CategoryId-avvik i paritetsriggen kom herfra, og det var også dette
        // som gjorde at områdeindeksen manglet rader på nodene 405 og 460.
        //
        // TO REGISTRERINGER PER OMRÅDE, OG BEGGE TRENGS.
        //
        // Først områdets eget navn, slik det står i dataene. Så stedsnavnet kilden
        // faktisk skriver, oversatt gjennom <see cref="Øygruppestedsnavn"/>: ingen
        // område i Artskart 3 heter «Svalbard» eller «Jan Mayen» alene — målt til 0
        // treff på eksakt navn over alle typer — så uten tabellen ville dette
        // tillegget ikke endret noe i det hele tatt.
        //
        // OG I BEGGE NØKKELFORMENE. Av de 5 644 kom 5 557 fra Artskart 2s FYLKE
        // «Svalbard» og 65 fra KOMMUNEN med samme navn. Oppslaget prøver formene i tur,
        // så begge må finnes for at begge tilfellene skal treffe.
        //
        // KOORDINATEN BLIR IKKE DEN SAMME SOM I ARTSKART 2, og det er ikke mulig:
        // Artskart 3s fid 21 har overtatt Artskart 2s fid 99-geometri, så
        // senterpunktet for fylket «Svalbard» finnes ikke lenger. Nærmeste motstykke
        // er fid 2101 — 6,4 km fra Artskart 2s kommunesenter, 24 km fra fylkessenteret.
        // Se ForskjellerAK2OgAK3.md kapittel 7i.
        var øygrupperPåFid = områder
            .Where(x => x.AreaTypeId == 6)
            .GroupBy(x => x.Fid, StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.Ordinal);

        foreach (var øygruppe in øygrupperPåFid.Values)
        {
            LeggTilBeggeFormer(Normaliser(øygruppe.Name), øygruppe);
        }

        foreach (var (navn, fid) in Øygruppestedsnavn)
        {
            if (øygrupperPåFid.TryGetValue(fid, out var område)) LeggTilBeggeFormer(navn, område);
            else manglendeØygruppefider.Add($"{fid} ({navn})");
        }

        return resultat;

        // Kilden kan skrive stedsnavnet i kommunefeltet eller i fylkesfeltet, og
        // oppslaget prøver formene i tur. Begge nøklene koster én oppføring hver.
        void LeggTilBeggeFormer(string navn, AreaGeometry område)
        {
            if (string.IsNullOrEmpty(navn)) return;

            LeggTil((navn, string.Empty), område);
            LeggTil((string.Empty, navn), område);
        }
    }

    /// <summary>
    /// Ett område i søketreet, med en forberedt geometri som bygges første gang noen
    /// faktisk tester mot det.
    ///
    /// HVORFOR: et punkt-i-polygon-test mot et fylke med titusenvis av hjørner går
    /// gjennom alle kantene. <c>PreparedGeometry</c> bygger en intern kantindeks én
    /// gang, og gjør testene etterpå logaritmiske. Målt på 10 000 oppslag spredt over
    /// Norge: 1,58 ms per oppslag uten, se klassekommentaren for tallet med.
    ///
    /// Kantindeksen er det samme som gjør omrissoppslaget overkommelig: der testes
    /// polygon mot polygon, og uten indeksen ville hver kant i omrisset vært prøvd mot
    /// hver kant i fylket.
    ///
    /// HVORFOR LAT: forberedelsen koster både tid og minne per område, og 3 394 av de
    /// 4 224 områdene er verneområder som de færreste koordinatene er i nærheten av.
    /// Lat bygging betyr at bare de områdene som faktisk testes mot betaler.
    ///
    /// To tråder kan bygge den samtidig. Det er ufarlig: resultatet er det samme, og
    /// den ene tilordningen overskriver den andre.
    /// </summary>
    private sealed class IndeksertOmrade(AreaGeometry område)
    {
        private IPreparedGeometry? _forberedt;

        public AreaGeometry Område { get; } = område;

        public bool Berører(Geometry geometri)
        {
            _forberedt ??= PreparedGeometryFactory.Prepare(Område.Geometry);

            return _forberedt.Intersects(geometri);
        }
    }

    private static CentroidHit Sentroide(AreaGeometry område)
    {
        var senter = område.Geometry.Centroid;

        // Avrundingen er Artskart 2s: heltall meter. Senterpunktet i en kommune trenger
        // ikke centimeter.
        var punkt = new GeoPoint(
            Math.Round(senter.X, 0),
            Math.Round(senter.Y, 0),
            CoordinateSystems.Etrs89UtmZone33N);

        return new CentroidHit(punkt, RadiusAvOmriss(område.Geometry), "ukjent");
    }
}

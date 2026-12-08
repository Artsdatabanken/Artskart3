using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Models;
using Artskart3.Core.Application.Import.Writing;
using Artskart3.Infrastructure.Import;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NetTopologySuite;
using NetTopologySuite.IO;
using Geometry = NetTopologySuite.Geometries.Geometry;

namespace Artskart3.Tests.Unit;

public class GeographyServiceTests
{
    private static readonly WKTReader Leser = new(NtsGeometryServices.Instance);

    /// <summary>
    /// Områdekilde med håndlagde polygoner. Oppslagslogikken er den samme enten den får
    /// tre områder eller 4 224.
    /// </summary>
    private sealed class FakeKilde(params AreaGeometry[] områder) : IAreaGeometrySource
    {
        public int Lastinger { get; private set; }

        public IReadOnlyList<AreaGeometry> LoadAll()
        {
            Lastinger++;
            return områder;
        }
    }

    /// <summary>
    /// Rektangel merket 25833, som områdene i basen er etter
    /// <c>RelabelGeometrySridTo25833</c>. Merkingen er ikke pynt: omrissoppslaget
    /// kontrollerer at omrisset og områdene er i samme koordinatsystem.
    /// </summary>
    private static Geometry Rute(double minX, double minY, double maxX, double maxY)
    {
        var rute = Leser.Read(
            $"POLYGON (({minX} {minY}, {maxX} {minY}, {maxX} {maxY}, {minX} {maxY}, {minX} {minY}))");

        rute.SRID = CoordinateSystems.Etrs89UtmZone33N;

        return rute;
    }

    private static AreaGeometry Område(
        int id,
        string fid,
        string navn,
        int areaTypeId,
        bool isRequired,
        Geometry geometri,
        bool isCurrent = true,
        string? parentFid = null) =>
        new(id, fid, navn, areaTypeId, isRequired, isCurrent, parentFid, geometri);

    private static GeographyService Tjeneste(IAreaGeometrySource kilde, bool bareGjeldende = false) =>
        new(kilde, new ProjNetCoordinateTransformer(), NullLogger<GeographyService>.Instance,
            new ImportOptions { CurrentAreasOnly = bareGjeldende });

    // --- Områdeoppslag ------------------------------------------------------

    /// <summary>En kommune (påkrevd type 1) og et verneområde (ikke påkrevd) som overlapper.</summary>
    private static FakeKilde OsloKilde() => new(
        Område(1, "0301", "Oslo", 1, true, Rute(250000, 6630000, 275000, 6660000), parentFid: "03"),
        Område(2, "03", "Oslo", 2, true, Rute(240000, 6620000, 285000, 6670000)),
        Område(3, "Naturbase VV123", "Nordmarka", 3, false, Rute(255000, 6645000, 265000, 6655000)));

    [Fact]
    public void Finner_omradene_en_koordinat_ligger_i()
    {
        var tjeneste = Tjeneste(OsloKilde());

        var treff = tjeneste.GetAreasForCoordinate(260000, 6650000);

        treff.Select(x => x.Fid).Should().Equal(["0301", "03", "Naturbase VV123"]);
    }

    /// <summary>Rekkefølgen er områdetype, så Fid — den samme Artskart 2 sorterer på.</summary>
    [Fact]
    public void Sorterer_paa_omradetype_og_deretter_fid()
    {
        var kilde = new FakeKilde(
            Område(1, "0302", "B", 1, true, Rute(0, 0, 100, 100)),
            Område(2, "0301", "A", 1, true, Rute(0, 0, 100, 100)),
            Område(3, "03", "Fylke", 2, true, Rute(0, 0, 100, 100)));

        var treff = Tjeneste(kilde).GetAreasForCoordinate(50, 50);

        treff.Select(x => x.Fid).Should().Equal(["0301", "0302", "03"]);
    }

    [Fact]
    public void Gir_ingen_omrader_utenfor_alle_polygoner()
    {
        Tjeneste(OsloKilde()).GetAreasForCoordinate(900000, 7900000).Should().BeEmpty();
    }

    /// <summary>
    /// Treff bare på en ikke-påkrevd områdetype regnes som utenfor Norge, og da
    /// returneres ingenting — heller ikke verneområdet koordinaten ligger i. Det er
    /// denne regelen som avviser utenlandske koordinater.
    /// </summary>
    [Fact]
    public void Gir_ingen_omrader_naar_bare_ikke_paakrevd_type_treffer()
    {
        var kilde = new FakeKilde(
            Område(3, "Naturbase VV123", "Et verneområde", 3, false, Rute(0, 0, 100, 100)));

        Tjeneste(kilde).GetAreasForCoordinate(50, 50).Should().BeEmpty();
    }

    /// <summary>
    /// STANDARD ER Å TA MED HISTORISKE OMRÅDER, slik Artskart 2 gjør: oppslaget der
    /// filtrerer ikke, verken i <c>TryAreasForCoordinate</c>, <c>ImportGeometry</c> eller
    /// <c>StoreLocation</c>.
    ///
    /// Begrunnelsen for filteret var at Artskart 2s data «likevel bare inneholder
    /// gjeldende områder i LocationAreas». Det er ikke en egenskap: riggen teller
    /// 13 466 084 historiske koblinger bare i Artskart 2, og Pasvik-lokalitetene har
    /// bare historiske. Artskart 2s koblinger ble skrevet da andre generasjoner av
    /// registeret var gjeldende. ForskjellerAK2OgAK3.md kap. 7n.
    /// </summary>
    [Fact]
    public void Tar_med_historiske_omrader_som_standard()
    {
        var kilde = new FakeKilde(
            Område(1, "0301", "Oslo", 1, true, Rute(0, 0, 100, 100)),
            Område(2, "0101_2019", "Halden gammel", 1, true, Rute(0, 0, 100, 100), isCurrent: false));

        var treff = Tjeneste(kilde).GetAreasForCoordinate(50, 50);

        treff.Should().HaveCount(2, "Artskart 2 kobler til begge");
    }

    /// <summary>
    /// MED FLAGGET PÅ faller de historiske bort. Det er kjøringen der
    /// <c>Area.ObservationCount</c> skal sammenlignes mot Artskart 2: målt på node 43
    /// skrev importen uten filteret 747 rader der Artskart 2 har 305, og tellingen ble
    /// 48 629 mot 20 160.
    /// </summary>
    [Fact]
    public void Utelater_historiske_omrader_naar_flagget_er_paa()
    {
        var kilde = new FakeKilde(
            Område(1, "0301", "Oslo", 1, true, Rute(0, 0, 100, 100)),
            Område(2, "0101_2019", "Halden gammel", 1, true, Rute(0, 0, 100, 100), isCurrent: false));

        var treff = Tjeneste(kilde, bareGjeldende: true).GetAreasForCoordinate(50, 50);

        treff.Should().ContainSingle().Which.Id.Should().Be(1);
    }

    /// <summary>
    /// DETTE ER POSTEN SOM BLE BORTE. Treffer koordinaten bare et historisk påkrevd
    /// område, returnerte oppslaget tom liste med filteret på — og da avviser
    /// <c>ImportGeometryStep</c> HELE posten, ikke bare områdekoblingen. 32 poster i
    /// Pasvik lå 2,7 til 14,5 m utenfor den gjeldende kommunegrensen, fordi den nye
    /// generasjonen av registeret har fem ganger så mange hjørner.
    ///
    /// Uten filteret beholdes posten, og den kobles til det historiske området — som er
    /// nøyaktig det Artskart 2 gjør for de samme postene.
    /// </summary>
    [Fact]
    public void Historisk_pakrevd_omrade_er_nok_til_a_beholde_posten()
    {
        var kilde = new FakeKilde(
            Område(1, "0101_2019", "Halden gammel", 1, true, Rute(0, 0, 100, 100), isCurrent: false),
            Område(2, "Naturbase VV123", "Et verneområde", 3, false, Rute(0, 0, 100, 100)));

        Tjeneste(kilde).GetAreasForCoordinate(50, 50)
            .Should().HaveCount(2, "det historiske omradet teller som pakrevd treff");

        Tjeneste(kilde, bareGjeldende: true).GetAreasForCoordinate(50, 50)
            .Should().BeEmpty("med filteret paa forsvinner posten");
    }

    [Fact]
    public void Laster_omradene_bare_en_gang()
    {
        var kilde = OsloKilde();
        var tjeneste = Tjeneste(kilde);

        tjeneste.GetAreasForCoordinate(260000, 6650000);
        tjeneste.GetAreasForCoordinate(260000, 6650000);
        tjeneste.TryGetMunicipalityCentroid("Oslo", "Oslo", out _);

        kilde.Lastinger.Should().Be(1);
    }

    // --- Områdeoppslag fra omriss -------------------------------------------

    /// <summary>
    /// KJERNEN I ENDRINGEN. Punktet ligger i Oslo kommune, men utenfor verneområdet.
    /// Omrisset strekker seg inn i verneområdet, og da skal koblingen komme — det er
    /// nettopp de koblingene Artskart 2 har fra
    /// <c>AreasImporter.AttachAndDetachLocationsToAreas</c> og Artskart 3 manglet.
    ///
    /// Begge oppslagene kjøres i samme test, så forskjellen mellom dem er det som måles
    /// og ikke bare at omrissoppslaget gir et svar.
    /// </summary>
    [Fact]
    public void Kobler_omradet_omrisset_berorer_men_punktet_ligger_utenfor()
    {
        var tjeneste = Tjeneste(OsloKilde());

        // Inne i kommune 0301 og fylke 03, utenfor verneområdet (255000–265000 x
        // 6645000–6655000).
        var fraPunktet = tjeneste.GetAreasForCoordinate(252000, 6635000);

        fraPunktet.Select(x => x.Fid).Should().Equal(["0301", "03"]);

        // Omriss fra samme punkt og inn i verneområdet.
        var fraOmrisset = tjeneste.GetAreasForGeometry(Rute(252000, 6635000, 256000, 6646000));

        fraOmrisset.Select(x => x.Fid).Should().Equal(["0301", "03", "Naturbase VV123"]);
    }

    /// <summary>
    /// Regelen «ingen påkrevd områdetype betyr utenfor Norge» gjelder omrisset på samme
    /// måte som punktet. Her berører omrisset bare et verneområde, og da skal listen være
    /// tom — ikke inneholde verneområdet.
    /// </summary>
    [Fact]
    public void Gir_tom_liste_for_omriss_uten_treff_paa_pakrevd_omradetype()
    {
        var kilde = new FakeKilde(
            Område(1, "0301", "Oslo", 1, true, Rute(250000, 6630000, 275000, 6660000)),
            Område(2, "Naturbase VV123", "Et verneområde", 3, false, Rute(0, 0, 100, 100)));

        var tjeneste = Tjeneste(kilde);

        tjeneste.GetAreasForGeometry(Rute(10, 10, 90, 90)).Should().BeEmpty();

        // Og helt utenfor alt er også tomt.
        tjeneste.GetAreasForGeometry(Rute(900000, 7900000, 910000, 7910000)).Should().BeEmpty();
    }

    /// <summary>
    /// SRID-VAKTEN. <c>Intersects</c> i NTS ser ikke på koordinatsystem, så et omriss i
    /// grader mot områder i meter ville gitt null treff — og null treff avviser posten
    /// med <c>NoHitOnRequiredAreadatasets</c>, som om den lå utenfor Norge. Da er en
    /// unntakstilstand riktigere enn stille avviste poster.
    /// </summary>
    [Fact]
    public void Krever_samme_koordinatsystem_paa_omriss_og_omrader()
    {
        var omrissIGrader = Leser.Read(
            "POLYGON ((10.70 59.90, 10.80 59.90, 10.80 59.95, 10.70 59.95, 10.70 59.90))");
        omrissIGrader.SRID = CoordinateSystems.Wgs84LatLon;

        var kall = () => Tjeneste(OsloKilde()).GetAreasForGeometry(omrissIGrader);

        kall.Should().Throw<InvalidOperationException>()
            .WithMessage("*4326*25833*");
    }

    /// <summary>Samme sortering som punktoppslaget: områdetype, så Fid.</summary>
    [Fact]
    public void Sorterer_omrisstreffene_som_punkttreffene()
    {
        var kilde = new FakeKilde(
            Område(1, "0302", "B", 1, true, Rute(0, 0, 100, 100)),
            Område(2, "0301", "A", 1, true, Rute(0, 0, 100, 100)),
            Område(3, "03", "Fylke", 2, true, Rute(0, 0, 100, 100)));

        var treff = Tjeneste(kilde).GetAreasForGeometry(Rute(10, 10, 20, 20));

        treff.Select(x => x.Fid).Should().Equal(["0301", "0302", "03"]);
    }

    /// <summary>
    /// <c>CurrentAreasOnly</c> virker likt på begge oppslagene. Standarden er av — se
    /// <c>GeographyService.SlåOpp</c> for hvorfor — men slås den på, skal omrisset
    /// filtreres på samme vis.
    /// </summary>
    [Fact]
    public void Omrissoppslaget_folger_filteret_for_gjeldende_omrader()
    {
        var kilde = new FakeKilde(
            Område(1, "0301", "Oslo", 1, true, Rute(0, 0, 100, 100)),
            Område(2, "0101_2019", "Halden gammel", 1, true, Rute(0, 0, 100, 100), isCurrent: false));

        var omriss = Rute(10, 10, 20, 20);

        Tjeneste(kilde, bareGjeldende: false).GetAreasForGeometry(omriss)
            .Select(x => x.Fid).Should().Equal(["0101_2019", "0301"]);

        Tjeneste(kilde, bareGjeldende: true).GetAreasForGeometry(omriss)
            .Select(x => x.Fid).Should().Equal(["0301"]);
    }

    // --- Nær Norge ----------------------------------------------------------

    [Theory]
    [InlineData(262000, 6643000)]   // Oslo
    [InlineData(653423, 7731687)]   // Tromsø
    [InlineData(510000, 8650000)]   // Svalbard
    public void CloseToNorway_godtar_norske_koordinater(int east, int north)
    {
        Tjeneste(new FakeKilde()).CloseToNorway(east, north).Should().BeTrue();
    }

    [Theory]
    [InlineData(0, 0)]              // nullkoordinat
    [InlineData(500000, 5400000)]   // Mellom-Europa
    [InlineData(-900000, 7000000)]  // vest i Atlanteren
    public void CloseToNorway_avviser_koordinater_utenfor(int east, int north)
    {
        Tjeneste(new FakeKilde()).CloseToNorway(east, north).Should().BeFalse();
    }

    // --- footprintWKT -------------------------------------------------------

    [Fact]
    public void Tolker_omriss_i_utm()
    {
        var tjeneste = Tjeneste(new FakeKilde());

        var ok = tjeneste.TryValidateFootprint(
            "POLYGON ((260000 6640000, 262000 6640000, 262000 6642000, 260000 6642000, 260000 6640000))",
            footprintSrs: null,
            decimals: 2,
            out var resultat);

        ok.Should().BeTrue();
        resultat!.Geometry.SRID.Should().Be(CoordinateSystems.Etrs89UtmZone33N);
        resultat.CentroidLatLon.Should().BeNull("omrisset var alt i meter");

        // Halve diagonalen i et 2000 x 2000 m rektangel.
        resultat.PrecisionInMeters.Should().Be((int)(0.5 * Math.Sqrt(2000.0 * 2000 + 2000 * 2000)));
    }

    /// <summary>
    /// Oppgir kilden EPSG:4326, transformeres omrisset til UTM 33 — og senterpunktet i
    /// grader tas vare på, fordi kallstedet bruker det som observasjonens koordinat når
    /// posten ellers mangler én.
    /// </summary>
    [Fact]
    public void Transformerer_omriss_oppgitt_som_epsg4326()
    {
        var tjeneste = Tjeneste(new FakeKilde());

        var ok = tjeneste.TryValidateFootprint(
            "POLYGON ((10.70 59.90, 10.80 59.90, 10.80 59.95, 10.70 59.95, 10.70 59.90))",
            footprintSrs: "EPSG:4326",
            decimals: 2,
            out var resultat);

        ok.Should().BeTrue();
        resultat!.Geometry.Coordinates.Should().OnlyContain(c => c.X > 200000 && c.X < 350000);
        resultat.CentroidLatLon.Should().NotBeNull();
        resultat.CentroidLatLon!.Value.X.Should().BeApproximately(10.75, 0.01);
        resultat.CentroidLatLon.Value.Y.Should().BeApproximately(59.925, 0.01);
    }

    /// <summary>
    /// Uten oppgitt SRS kjennes grader igjen på at nordverdien er under 1000. En
    /// UTM-northing i Norge er over seks millioner.
    /// </summary>
    [Fact]
    public void Kjenner_igjen_grader_paa_at_nordverdien_er_liten()
    {
        var tjeneste = Tjeneste(new FakeKilde());

        var ok = tjeneste.TryValidateFootprint(
            "POLYGON ((10.70 59.90, 10.80 59.90, 10.80 59.95, 10.70 59.95, 10.70 59.90))",
            footprintSrs: null,
            decimals: 2,
            out var resultat);

        ok.Should().BeTrue();
        resultat!.Geometry.Coordinates.Should().OnlyContain(c => c.Y > 6600000);
    }

    [Fact]
    public void Runder_av_til_oppgitt_antall_desimaler()
    {
        var tjeneste = Tjeneste(new FakeKilde());

        tjeneste.TryValidateFootprint(
            "POLYGON ((260000.123456 6640000.123456, 262000 6640000, 262000 6642000, 260000.123456 6640000.123456))",
            null, decimals: 1, out var resultat);

        resultat!.Geometry.Coordinates[0].X.Should().Be(260000.1);
    }

    [Fact]
    public void Lar_koordinatene_sta_naar_desimaler_er_minus_en()
    {
        var tjeneste = Tjeneste(new FakeKilde());

        tjeneste.TryValidateFootprint(
            "POLYGON ((260000.123456 6640000.5, 262000 6640000, 262000 6642000, 260000.123456 6640000.5))",
            null, decimals: -1, out var resultat);

        resultat!.Geometry.Coordinates[0].X.Should().Be(260000.123456);
    }

    /// <summary>
    /// Noen kilder leverer et polygon der siste punkt ikke er lik det første. Artskart 2
    /// limer førstepunktet inn før avslutningsparentesen og prøver på nytt.
    /// </summary>
    [Fact]
    public void Lukker_en_apen_ring_og_proever_paa_nytt()
    {
        var tjeneste = Tjeneste(new FakeKilde());

        var ok = tjeneste.TryValidateFootprint(
            "POLYGON ((260000 6640000, 262000 6640000, 262000 6642000))",
            null, decimals: 2, out var resultat);

        ok.Should().BeTrue();
        resultat!.Geometry.Coordinates.Should().HaveCount(4);
    }

    /// <summary>
    /// Et selvkryssende polygon — et «timeglass» — er topologisk ugyldig etter NTS, men
    /// Artskart 2 avviser det ikke: den reparerer og beholder flaten. Porten gjorde det
    /// motsatt, og paritetsriggen målte at 37 lokaliteter på gullsett medium endte med et
    /// punkt der Artskart 2 har et polygon. Reparasjonen skjer på skrivesiden
    /// (<c>PublishSql</c> kaller <c>MakeValid()</c>), så her skal omrisset slippe inn.
    /// </summary>
    [Fact]
    public void Beholder_et_selvkryssende_omriss_i_stedet_for_aa_avvise_det()
    {
        var tjeneste = Tjeneste(new FakeKilde());

        const string timeglass =
            "POLYGON ((260000 6640000, 262000 6642000, 262000 6640000, 260000 6642000, 260000 6640000))";

        new WKTReader().Read(timeglass).IsValid
            .Should().BeFalse("testen er meningsløs hvis NTS mener omrisset er gyldig");

        var ok = tjeneste.TryValidateFootprint(timeglass, null, decimals: 2, out var resultat);

        ok.Should().BeTrue();
        resultat!.PrecisionInMeters.Should().Be(1414, "halve diagonalen i et omriss på 2 000 × 2 000 meter");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ikke wkt i det hele tatt")]
    [InlineData("POLYGON ((0 0))")]
    public void Avviser_ugyldig_omriss(string? wkt)
    {
        Tjeneste(new FakeKilde())
            .TryValidateFootprint(wkt, null, 2, out var resultat)
            .Should().BeFalse();

        resultat.Should().BeNull();
    }

    [Fact]
    public void Tolker_ogsaa_punkt_og_linje()
    {
        var tjeneste = Tjeneste(new FakeKilde());

        tjeneste.TryValidateFootprint("POINT (260000 6640000)", null, 2, out var punkt).Should().BeTrue();
        punkt!.PrecisionInMeters.Should().Be(0, "et punkt har ingen utstrekning");

        tjeneste.TryValidateFootprint("LINESTRING (260000 6640000, 263000 6644000)", null, 2, out var linje)
            .Should().BeTrue();
        linje!.PrecisionInMeters.Should().Be(2500, "halve diagonalen i 3000 x 4000 m");
    }

    // --- Kommunesentroider --------------------------------------------------

    private static FakeKilde SentroideKilde() => new(
        Område(1, "0301", "Oslo", 1, true, Rute(250000, 6630000, 270000, 6650000), parentFid: "03"),
        Område(2, "03", "Oslo", 2, true, Rute(240000, 6620000, 280000, 6660000)),
        Område(3, "4601", "Bergen", 1, true, Rute(-30000, 6700000, -10000, 6720000), parentFid: "46"),
        Område(4, "46", "Vestland", 2, true, Rute(-60000, 6650000, 20000, 6800000)));

    [Fact]
    public void Finner_senterpunkt_paa_kommune_og_fylke()
    {
        var ok = Tjeneste(SentroideKilde())
            .TryGetMunicipalityCentroid("Oslo", "Oslo", out var treff);

        ok.Should().BeTrue();
        treff!.MatchedOn.Should().Be("kommune+fylke");
        treff.Point.X.Should().Be(260000);
        treff.Point.Y.Should().Be(6640000);
        treff.Point.Epsg.Should().Be(CoordinateSystems.Etrs89UtmZone33N);
        treff.PrecisionInMeters.Should().Be((int)(0.5 * Math.Sqrt(20000.0 * 20000 + 20000 * 20000)));
    }

    [Fact]
    public void Finner_senterpunkt_paa_kommunenavn_alene()
    {
        var ok = Tjeneste(SentroideKilde())
            .TryGetMunicipalityCentroid("Bergen", "Et fylke som ikke finnes", out var treff);

        ok.Should().BeTrue();
        treff!.MatchedOn.Should().Be("kommunenavn");
    }

    [Fact]
    public void Faller_tilbake_til_fylket()
    {
        var ok = Tjeneste(SentroideKilde())
            .TryGetMunicipalityCentroid("En kommune som ikke finnes", "Vestland", out var treff);

        ok.Should().BeTrue();
        treff!.MatchedOn.Should().Be("fylke");
    }

    /// <summary>Kommunenavnet står i fylkesfeltet og omvendt — vanlig nok i kildedata.</summary>
    [Fact]
    public void Taaler_at_kommune_og_fylke_er_byttet_om()
    {
        var ok = Tjeneste(SentroideKilde())
            .TryGetMunicipalityCentroid("Vestland", "Bergen", out var treff);

        ok.Should().BeTrue();
        treff!.MatchedOn.Should().Be("byttet om");
    }

    [Fact]
    public void Bruker_kommunefeltet_som_fylkesnavn_til_slutt()
    {
        var ok = Tjeneste(SentroideKilde())
            .TryGetMunicipalityCentroid("Vestland", "Et fylke som ikke finnes", out var treff);

        ok.Should().BeTrue();
        treff!.MatchedOn.Should().Be("kommunefeltet som fylkesnavn");
    }

    /// <summary>
    /// Står fylkesnavnet i kommunefeltet og fylkesfeltet er tomt, treffer «byttet om»
    /// først: nøkkelen den slår opp blir (tomt, kommunefeltet), som er den samme formen
    /// fylker er lagret på. Leddet «kommunefeltet som fylkesnavn» er derfor bare
    /// nåelig når fylkesfeltet er utfylt med noe som ikke finnes.
    /// </summary>
    [Fact]
    public void Byttet_om_treffer_forst_naar_fylkesfeltet_er_tomt()
    {
        var ok = Tjeneste(SentroideKilde())
            .TryGetMunicipalityCentroid("Vestland", null, out var treff);

        ok.Should().BeTrue();
        treff!.MatchedOn.Should().Be("byttet om");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Gir_ingen_sentroide_uten_kommunenavn(string? kommune)
    {
        Tjeneste(SentroideKilde())
            .TryGetMunicipalityCentroid(kommune, "Oslo", out var treff)
            .Should().BeFalse();

        treff.Should().BeNull();
    }

    [Fact]
    public void Gir_ingen_sentroide_naar_ingenting_treffer()
    {
        Tjeneste(SentroideKilde())
            .TryGetMunicipalityCentroid("Reykjavik", "Island", out _)
            .Should().BeFalse();
    }

    /// <summary>Ampersand skrives «og» i områdenavnene, og byttet gjøres på begge sider.</summary>
    [Fact]
    public void Bytter_ampersand_med_og()
    {
        var kilde = new FakeKilde(
            Område(1, "5401", "Nord-Troms og Finnmark", 1, true, Rute(0, 0, 100, 100), parentFid: "54"),
            Område(2, "54", "Troms og Finnmark", 2, true, Rute(0, 0, 200, 200)));

        var ok = Tjeneste(kilde)
            .TryGetMunicipalityCentroid("Nord-Troms & Finnmark", "Troms & Finnmark", out var treff);

        ok.Should().BeTrue();
        treff!.MatchedOn.Should().Be("kommune+fylke");
    }

    /// <summary>
    /// Kommunenavn gjenbrukes gjennom kommunereformene. Uten denne regelen kunne en
    /// sammenslått kommune fra 1960 overskrevet dagens.
    /// </summary>
    [Fact]
    public void Gjeldende_omrade_vinner_over_historisk()
    {
        var kilde = new FakeKilde(
            Område(1, "0101_1960", "Halden", 1, true, Rute(0, 0, 100, 100), isCurrent: false, parentFid: "01"),
            Område(2, "3101", "Halden", 1, true, Rute(500, 500, 700, 700), isCurrent: true, parentFid: "01"),
            Område(3, "01", "Østfold", 2, true, Rute(0, 0, 1000, 1000)));

        Tjeneste(kilde).TryGetMunicipalityCentroid("Halden", "Østfold", out var treff);

        treff!.Point.X.Should().Be(600, "den gjeldende kommunen skal vinne");
    }

    // --- Flere treff på kommunenavnet alene ---------------------------------

    /// <summary>To kommuner, gjeldende og historisk, med samme navn og ulike grenser.</summary>
    private static FakeKilde ToFylkerKilde(params AreaGeometry[] kommuner) => new(
        [
            Område(100, "01", "Østfold", 2, true, Rute(0, 0, 1000, 1000)),
            Område(101, "18", "Nordland", 2, true, Rute(5000, 5000, 9000, 9000)),
            .. kommuner
        ]);

    [Fact]
    public void Gjeldende_kommune_vinner_naar_fylket_mangler()
    {
        // Trondheim: 1601 er historisk, 5001 gjeldende med Klæbu.
        var kilde = ToFylkerKilde(
            Område(1, "1601", "Trondheim", 1, true, Rute(0, 0, 100, 100), isCurrent: false, parentFid: "01"),
            Område(2, "5001", "Trondheim", 1, true, Rute(0, 0, 300, 300), isCurrent: true, parentFid: "18"));

        Tjeneste(kilde).TryGetMunicipalityCentroid("Trondheim", null, out var treff).Should().BeTrue();

        treff!.Point.X.Should().Be(150, "den gjeldende kommunen");
        treff.MatchedOn.Should().Be("kommunenavn");
    }

    [Fact]
    public void Flere_gjeldende_kommuner_med_samme_navn_gir_ingen_koordinat()
    {
        var kilde = ToFylkerKilde(
            Område(1, "0101", "Bø", 1, true, Rute(0, 0, 100, 100), parentFid: "01"),
            Område(2, "1867", "Bø", 1, true, Rute(6000, 6000, 6100, 6100), parentFid: "18"));

        Tjeneste(kilde).TryGetMunicipalityCentroid("Bø", null, out var treff).Should().BeFalse();
        treff.Should().BeNull();
    }

    [Fact]
    public void Flere_historiske_kommuner_med_samme_navn_gir_ingen_koordinat()
    {
        var kilde = ToFylkerKilde(
            Område(1, "0101", "Vik", 1, true, Rute(0, 0, 100, 100), isCurrent: false, parentFid: "01"),
            Område(2, "1801", "Vik", 1, true, Rute(6000, 6000, 6100, 6100), isCurrent: false, parentFid: "18"));

        Tjeneste(kilde).TryGetMunicipalityCentroid("Vik", null, out _).Should().BeFalse();
    }

    /// <summary>Sarpsborg finnes som 105, 3003 og 3105 med samme omriss.</summary>
    [Fact]
    public void Treff_med_samme_senterpunkt_regnes_som_ett()
    {
        var kilde = ToFylkerKilde(
            Område(1, "3003", "Sarpsborg", 1, true, Rute(0, 0, 100, 100), parentFid: "30"),
            Område(2, "3105", "Sarpsborg", 1, true, Rute(0, 0, 100, 100), parentFid: "01"));

        Tjeneste(kilde).TryGetMunicipalityCentroid("Sarpsborg", null, out var treff).Should().BeTrue();
        treff!.Point.X.Should().Be(50);
    }

    /// <summary>
    /// Skjerstad finnes ikke i områdene. Med tomt fylkesfelt traff «fylkesfeltet som
    /// kommunenavn» alle fylkene, og posten fikk et vilkårlig fylke.
    /// </summary>
    [Fact]
    public void Ukjent_kommune_uten_fylke_gir_ikke_et_vilkarlig_fylke()
    {
        Tjeneste(ToFylkerKilde())
            .TryGetMunicipalityCentroid("Skjerstad", null, out var treff)
            .Should().BeFalse();

        treff.Should().BeNull();
    }

    /// <summary>
    /// En kommune uten gjenkjent fylke får tomt fylkesnavn. Artskart 2 kaller
    /// <c>.Name</c> på oppslaget uten nullsjekk, og kaster for hele byggingen.
    /// </summary>
    [Fact]
    public void Taaler_kommune_uten_gjenkjent_fylke()
    {
        var kilde = new FakeKilde(
            Område(1, "9999", "Foreldreløs", 1, true, Rute(0, 0, 100, 100), parentFid: "finnes-ikke"),
            Område(2, "0301", "Oslo", 1, true, Rute(500, 500, 600, 600), parentFid: "03"),
            Område(3, "03", "Oslo", 2, true, Rute(400, 400, 700, 700)));

        var tjeneste = Tjeneste(kilde);

        tjeneste.TryGetMunicipalityCentroid("Foreldreløs", null, out var treff).Should().BeTrue();
        treff!.MatchedOn.Should().Be("kommune+fylke", "tomt fylkesnavn er nøkkelen den fikk");

        tjeneste.TryGetMunicipalityCentroid("Oslo", "Oslo", out _).Should().BeTrue(
            "de øvrige kommunene skal fortsatt kunne slås opp");
    }

    // --- Svalbard og Jan Mayen (områdetype 6) -------------------------------

    /// <summary>
    /// Svalbard slik Artskart 3 modellerer det: øygruppa ligger i type 6, og fid 21 er
    /// et havområde (type 4) som dekker både land og sjø. Ingen av dem er kommune eller
    /// fylke, og ingen av dem heter «Svalbard» alene.
    /// </summary>
    private static FakeKilde SvalbardKilde() => new(
        Område(1, "21", "Svalbard og Bjørnøya med havområder", 4, true,
               Rute(400000, 8600000, 800000, 8900000)),
        Område(2, "2101", "Svalbard med kystnære områder", 6, true,
               Rute(500000, 8700000, 650000, 8800000), parentFid: "21"),
        Område(3, "2201", "Jan Mayen med kystnære områder", 6, true,
               Rute(-350000, 8030000, -320000, 8050000), parentFid: "22"),
        Område(4, "0301", "Oslo", 1, true, Rute(250000, 6630000, 275000, 6660000), parentFid: "03"),
        Område(5, "03", "Oslo", 2, true, Rute(240000, 6620000, 285000, 6670000)));

    [Fact]
    public void Stedsnavnet_Svalbard_alene_finner_oygruppa()
    {
        // MÅLT 11. november 2026: 5 644 observasjoner mistet posisjonen fordi
        // sentroidordboken bare ble bygget av kommuner og fylker. Kilden skriver
        // «Svalbard», områdene heter «Svalbard med kystnære områder».
        var tjeneste = Tjeneste(SvalbardKilde());

        tjeneste.TryGetMunicipalityCentroid("Svalbard", null, out var treff).Should().BeTrue(
            "kilden skriver stedsnavnet alene");

        treff!.Point.X.Should().BeApproximately(575000, 1, "senterpunktet til fid 2101");
        treff.Point.Y.Should().BeApproximately(8750000, 1);
    }

    [Fact]
    public void Jan_Mayen_finner_oygruppa_pa_samme_mate()
    {
        var tjeneste = Tjeneste(SvalbardKilde());

        tjeneste.TryGetMunicipalityCentroid("Jan Mayen", null, out var treff).Should().BeTrue();
        treff!.Point.X.Should().BeApproximately(-335000, 1);
    }

    [Fact]
    public void Det_fulle_omradenavnet_virker_ogsaa()
    {
        var tjeneste = Tjeneste(SvalbardKilde());

        tjeneste.TryGetMunicipalityCentroid("Svalbard med kystnære områder", null, out var treff)
            .Should().BeTrue("omradet registreres under sitt eget navn, ikke bare stedsnavnet");

        treff!.Point.X.Should().BeApproximately(575000, 1);
    }

    [Fact]
    public void Stedsnavnet_finnes_ogsaa_i_fylkesformen()
    {
        // Av de 5 644 kom 5 557 fra Artskart 2s FYLKE «Svalbard» og 65 fra KOMMUNEN med
        // samme navn. Kommer navnet i fylkesfeltet, skal det fortsatt treffe.
        var tjeneste = Tjeneste(SvalbardKilde());

        tjeneste.TryGetMunicipalityCentroid("ukjent kommune", "Svalbard", out var treff)
            .Should().BeTrue();

        treff!.Point.X.Should().BeApproximately(575000, 1);
    }

    [Fact]
    public void Havomradet_blir_ikke_med_i_sentroidoppslaget()
    {
        // Fid 21 er type 4 og dekker både land og sjø. Tok den plass i ordboken, ville
        // en post på Svalbard fått et senterpunkt 69 km unna — Artskart 3s fid 21 har
        // overtatt Artskart 2s fid 99-geometri.
        var tjeneste = Tjeneste(SvalbardKilde());

        // Invarianten er at havområdets EGET senterpunkt aldri returneres.
        tjeneste.TryGetMunicipalityCentroid("Svalbard og Bjørnøya med havområder", null, out var treff);

        treff?.Point.X.Should().NotBeApproximately(600000, 1,
            "fid 21 er type 4 og skal ikke staa i ordboken");
    }

    [Fact]
    public void Fastlandet_slas_fortsatt_opp()
    {
        var tjeneste = Tjeneste(SvalbardKilde());

        tjeneste.TryGetMunicipalityCentroid("Oslo", "Oslo", out var treff).Should().BeTrue();
        treff!.MatchedOn.Should().Be("kommune+fylke");
    }

    [Fact]
    public void Stedsnavn_som_peker_paa_ukjent_fid_gir_ikke_oygruppa()
    {
        // Tabellen oversetter stedsnavn til fid, og fid-ene er gjenbrukt mellom basene:
        // Artskart 2s 2102 er Hopen, Artskart 3s er Kong Karls Land. Blir de
        // omnummerert, slutter navnet å peke på området — og `Last` logger en advarsel
        // om det, slik at det ikke skjer i stillhet.
        var kilde = new FakeKilde(
            Område(1, "9988", "Svalbard med kystnære områder", 6, true,
                   Rute(500000, 8700000, 650000, 8800000)),
            Område(2, "0301", "Oslo", 1, true, Rute(250000, 6630000, 275000, 6660000), parentFid: "03"),
            Område(3, "03", "Oslo", 2, true, Rute(240000, 6620000, 285000, 6670000)));

        var tjeneste = Tjeneste(kilde);

        tjeneste.TryGetMunicipalityCentroid("Svalbard", null, out var treff);

        treff?.Point.X.Should().NotBeApproximately(575000, 1,
            "fid 9988 står ikke i tabellen, så stedsnavnet oversettes ikke");

        tjeneste.TryGetMunicipalityCentroid("Svalbard med kystnære områder", null, out var fullt)
            .Should().BeTrue("områdets eget navn virker uavhengig av tabellen");

        fullt!.Point.X.Should().BeApproximately(575000, 1);
    }
}

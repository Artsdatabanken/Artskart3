extern alias workers;

using System.Net;
using System.Text;
using Artskart3.Core.Application.Areas;
using Artskart3.Core.Application.Import;
using Artskart3.Core.Application.Import.Models;
using ArcGisProtectedAreaSource = workers::Artskart3.Workers.Areas.ArcGisProtectedAreaSource;
using ProtectedAreaOptions = workers::Artskart3.Workers.Areas.ProtectedAreaOptions;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NetTopologySuite.Geometries;

namespace Artskart3.Tests.Unit;

/// <summary>
/// GeoJSON-tolkningen i <see cref="ArcGisProtectedAreaSource"/>. Leseren er skrevet for
/// hånd framfor å ta inn en pakke, og da må delmengden den dekker være pinnet.
/// </summary>
public class ProtectedAreaSourceTests
{
    /// <summary>Svarer med ferdige strenger, én per kall, slik pagineringen ser dem.</summary>
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Queue<string> _svar;

        public FakeHandler(params string[] svar) => _svar = new Queue<string>(svar);

        public List<string> Forespørsler { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Forespørsler.Add(request.RequestUri!.Query);

            var innhold = _svar.Count > 0 ? _svar.Dequeue() : """{"features":[]}""";

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(innhold, Encoding.UTF8, "application/json")
            });
        }
    }

    /// <summary>
    /// Gir geometrien tilbake uendret, bare merket med målsystemet. Reprojiseringen er
    /// testet for seg; her er det tolkningen som skal måles.
    /// </summary>
    private sealed class FakeTransformator : ICoordinateTransformer
    {
        public GeoPoint Transform(GeoPoint point, int targetEpsg) => point;

        public Geometry TransformGeometry(Geometry geometry, int sourceEpsg, int targetEpsg, int decimals = 8)
        {
            var kopi = geometry.Copy();
            kopi.SRID = targetEpsg;
            return kopi;
        }
    }

    private static ArcGisProtectedAreaSource Kilde(FakeHandler handler, ProtectedAreaOptions? oppsett = null) =>
        new(new HttpClient(handler),
            new FakeTransformator(),
            oppsett ?? new ProtectedAreaOptions { PageSize = 2 },
            NullLogger<ArcGisProtectedAreaSource>.Instance);

    private static async Task<List<ProtectedArea>> Les(ArcGisProtectedAreaSource kilde)
    {
        var alle = new List<ProtectedArea>();

        await foreach (var side in kilde.ReadAllAsync(CancellationToken.None)) alle.AddRange(side);

        return alle;
    }

    private const string EttPolygon = """
    {"features":[{"properties":{"naturvernId":"VV00001","offisieltNavn":"Testreservat","verneform":"Naturreservat"},
      "geometry":{"type":"Polygon","coordinates":[[[10.0,59.0],[10.1,59.0],[10.1,59.1],[10.0,59.1],[10.0,59.0]]]}}]}
    """;

    [Fact]
    public async Task Leser_et_polygon_og_bygger_fid_med_naturbase_prefiks()
    {
        var alle = await Les(Kilde(new FakeHandler(EttPolygon)));

        alle.Should().HaveCount(1);
        alle[0].Fid.Should().Be("Naturbase VV00001");
        alle[0].Name.Should().Be("Testreservat");
        alle[0].Geometry.Should().BeOfType<Polygon>();
        alle[0].Geometry.SRID.Should().Be(CoordinateSystems.Etrs89UtmZone33N, "lagringsmerkingen er 25833");
    }

    /// <summary>
    /// Artskart 2 bruker <c>offisieltNavn</c> først og faller tilbake på <c>navn</c>.
    /// </summary>
    [Fact]
    public async Task Faller_tilbake_paa_navn_naar_offisieltNavn_mangler()
    {
        var json = """
        {"features":[{"properties":{"naturvernId":"VV00002","navn":"Reservenavnet"},
          "geometry":{"type":"Polygon","coordinates":[[[10.0,59.0],[10.1,59.0],[10.1,59.1],[10.0,59.0]]]}}]}
        """;

        var alle = await Les(Kilde(new FakeHandler(json)));

        alle.Should().HaveCount(1);
        alle[0].Name.Should().Be("Reservenavnet");
    }

    /// <summary>Første ring er ytterkant, resten er hull.</summary>
    [Fact]
    public async Task Tolker_hull_i_polygonet()
    {
        var json = """
        {"features":[{"properties":{"naturvernId":"VV00003","navn":"Med hull"},
          "geometry":{"type":"Polygon","coordinates":[
            [[0.0,0.0],[10.0,0.0],[10.0,10.0],[0.0,10.0],[0.0,0.0]],
            [[2.0,2.0],[4.0,2.0],[4.0,4.0],[2.0,4.0],[2.0,2.0]]]}}]}
        """;

        var alle = await Les(Kilde(new FakeHandler(json)));

        var polygon = alle[0].Geometry.Should().BeOfType<Polygon>().Subject;
        polygon.NumInteriorRings.Should().Be(1);
        polygon.Area.Should().BeApproximately(100 - 4, 0.001, "hullet skal trekkes fra");
    }

    [Fact]
    public async Task Tolker_multipolygon()
    {
        var json = """
        {"features":[{"properties":{"naturvernId":"VV00004","navn":"To deler"},
          "geometry":{"type":"MultiPolygon","coordinates":[
            [[[0.0,0.0],[1.0,0.0],[1.0,1.0],[0.0,0.0]]],
            [[[5.0,5.0],[6.0,5.0],[6.0,6.0],[5.0,5.0]]]]}}]}
        """;

        var alle = await Les(Kilde(new FakeHandler(json)));

        alle[0].Geometry.Should().BeOfType<MultiPolygon>().Which.NumGeometries.Should().Be(2);
    }

    /// <summary>En ring som ikke er lukket i kilden skal lukkes, ikke forkastes.</summary>
    [Fact]
    public async Task Lukker_en_aapen_ring()
    {
        var json = """
        {"features":[{"properties":{"naturvernId":"VV00005","navn":"Aapen ring"},
          "geometry":{"type":"Polygon","coordinates":[[[0.0,0.0],[4.0,0.0],[4.0,4.0],[0.0,4.0]]]}}]}
        """;

        var alle = await Les(Kilde(new FakeHandler(json)));

        var polygon = alle[0].Geometry.Should().BeOfType<Polygon>().Subject;
        polygon.IsValid.Should().BeTrue();
        polygon.Area.Should().BeApproximately(16, 0.001);
    }

    /// <summary>
    /// Verneformene Artskart 2 utelater er grenselinjer og -punkter, ikke verneområder.
    /// </summary>
    [Theory]
    [InlineData("Naturverngrense")]
    [InlineData("Teiggrensepunkt")]
    public async Task Hopper_over_verneformene_artskart2_utelater(string verneform)
    {
        // Konkatenering framfor interpolert råstreng: JSON-klammene kolliderer med
        // {{ }} i en $$"""-streng.
        var json = """
        {"features":[{"properties":{"naturvernId":"VV00006","navn":"Grense","verneform":"VERNEFORM"},
          "geometry":{"type":"Polygon","coordinates":[[[0.0,0.0],[1.0,0.0],[1.0,1.0],[0.0,0.0]]]}}]}
        """.Replace("VERNEFORM", verneform);

        (await Les(Kilde(new FakeHandler(json)))).Should().BeEmpty();
    }

    [Fact]
    public async Task Hopper_over_feature_uten_geometri_eller_id()
    {
        var json = """
        {"features":[
          {"properties":{"naturvernId":"VV00007","navn":"Uten geometri"}},
          {"properties":{"navn":"Uten id"},"geometry":{"type":"Polygon","coordinates":[[[0.0,0.0],[1.0,0.0],[1.0,1.0],[0.0,0.0]]]}}]}
        """;

        (await Les(Kilde(new FakeHandler(json)))).Should().BeEmpty();
    }

    /// <summary>
    /// TJENESTEN SVARER 200 MED HTML NÅR DEN FEILER. Målt: en side på 2 000 features ga
    /// en HTML-side med «Application Error» og statuskode 200. Det må bli en
    /// utilgjengelig kilde, ikke en tom side — ellers stopper hentingen stille og vi
    /// tror vi har lest alt.
    /// </summary>
    [Fact]
    public async Task Behandler_html_svar_som_utilgjengelig_kilde()
    {
        var handler = new FakeHandler("<!DOCTYPE html><html><body>Application Error</body></html>");

        var kall = async () => await Les(Kilde(handler));

        await kall.Should().ThrowAsync<ProtectedAreaSourceUnavailableException>();
    }

    [Fact]
    public async Task Behandler_arcgis_feilobjekt_som_utilgjengelig_kilde()
    {
        var handler = new FakeHandler("""{"error":{"code":500,"message":"Internal error"}}""");

        var kall = async () => await Les(Kilde(handler));

        await kall.Should().ThrowAsync<ProtectedAreaSourceUnavailableException>();
    }

    /// <summary>Pagineringen stopper på første tomme side, og sender riktig offset.</summary>
    [Fact]
    public async Task Paginerer_til_tom_side()
    {
        var side1 = """
        {"features":[
          {"properties":{"naturvernId":"VV1","navn":"A"},"geometry":{"type":"Polygon","coordinates":[[[0.0,0.0],[1.0,0.0],[1.0,1.0],[0.0,0.0]]]}},
          {"properties":{"naturvernId":"VV2","navn":"B"},"geometry":{"type":"Polygon","coordinates":[[[0.0,0.0],[1.0,0.0],[1.0,1.0],[0.0,0.0]]]}}]}
        """;

        var handler = new FakeHandler(side1, """{"features":[]}""");

        var alle = await Les(Kilde(handler, new ProtectedAreaOptions { PageSize = 2 }));

        alle.Should().HaveCount(2);
        handler.Forespørsler.Should().HaveCount(2);
        handler.Forespørsler[0].Should().Contain("resultOffset=0").And.Contain("resultRecordCount=2");
        handler.Forespørsler[1].Should().Contain("resultOffset=2");
    }

    /// <summary>
    /// Bbox er heltall, og Artskart 2 **avkorter** — det er en cast, ikke avrunding.
    /// </summary>
    [Fact]
    public async Task Bbox_er_avkortede_heltall()
    {
        var json = """
        {"features":[{"properties":{"naturvernId":"VV00008","navn":"Bbox"},
          "geometry":{"type":"Polygon","coordinates":[[[1.9,2.9],[5.9,2.9],[5.9,6.9],[1.9,2.9]]]}}]}
        """;

        var alle = await Les(Kilde(new FakeHandler(json)));

        alle[0].Bbox.Should().Be("1,2,5,6");
    }
}

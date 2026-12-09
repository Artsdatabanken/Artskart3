using System.Runtime.CompilerServices;
using System.Text.Json;
using Artskart3.Core.Application.Areas;
using Artskart3.Core.Application.Import;
using NetTopologySuite.Geometries;

namespace Artskart3.Workers.Areas;

/// <summary>
/// Henter verneområdene fra Miljødirektoratets ArcGIS-tjeneste. Port av det Artskart 2
/// gjør i <c>GeographyService.LoadAreas</c> med <c>path == "auto"</c>, med samme
/// feltbruk og samme geometribehandling. Se plan 4.12.10.
///
/// GEOJSON PARSES FOR HÅND. Delmengden tjenesten leverer er <c>Polygon</c> og
/// <c>MultiPolygon</c>, og den er liten nok til at en egen leser er tydeligere enn en ny
/// pakkeavhengighet. Ringene tolkes som NetTopologySuite gjør det: første ring er
/// ytterkant, resten er hull.
/// </summary>
public sealed class ArcGisProtectedAreaSource : IProtectedAreaSource
{
    /// <summary>Kildens koordinatsystem. Tjenesten leverer lengde/bredde.</summary>
    private const int KildeEpsg = 4326;

    /// <summary>
    /// Målsystemet. Reprojiseringen til UTM 33 er reell; at den merkes 25833 og ikke
    /// 32633 følger beslutningen i plan 4.12.3 — samme koordinater, ny etikett.
    /// </summary>
    private const int MaalEpsg = CoordinateSystems.Etrs89UtmZone33N;

    /// <summary>
    /// Desimaler i den lagrede geometrien. Artskart 2 runder til to — centimeter — med
    /// «banker's rounding», og det skal lagres likt her.
    /// </summary>
    private const int Desimaler = 2;

    private readonly HttpClient _klient;
    private readonly ICoordinateTransformer _transformator;
    private readonly ProtectedAreaOptions _oppsett;
    private readonly ILogger<ArcGisProtectedAreaSource> _logger;
    private readonly GeometryFactory _fabrikk = new(new PrecisionModel(PrecisionModels.Floating), KildeEpsg);

    public ArcGisProtectedAreaSource(
        HttpClient klient,
        ICoordinateTransformer transformator,
        ProtectedAreaOptions oppsett,
        ILogger<ArcGisProtectedAreaSource> logger)
    {
        _klient = klient;
        _transformator = transformator;
        _oppsett = oppsett;
        _logger = logger;

        _klient.Timeout = oppsett.RequestTimeout;
    }

    public async IAsyncEnumerable<IReadOnlyList<ProtectedArea>> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var offset = 0;
        var sider = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var innhold = await HentSideAsync(offset, cancellationToken);
            var side = Tolk(innhold, offset);

            sider++;

            // Tjenesten svarer med en tom features-liste når det ikke er mer. Antallet
            // kan også være mindre enn sidestørrelsen på siste side med data.
            if (side.Count == 0) break;

            yield return side;

            offset += _oppsett.PageSize;
        }

        _logger.LogInformation("Verneområder: leste {Sider} sider à {Sidestorrelse}", sider, _oppsett.PageSize);
    }

    private async Task<string> HentSideAsync(int offset, CancellationToken cancellationToken)
    {
        var url = $"{_oppsett.QueryUrl}?where=1%3D1"
                  + "&outFields=naturvernId,offisieltNavn,navn,verneform"
                  + "&f=geojson"
                  + $"&resultOffset={offset}"
                  + $"&resultRecordCount={_oppsett.PageSize}";

        try
        {
            using var svar = await _klient.GetAsync(url, cancellationToken);

            svar.EnsureSuccessStatusCode();

            return await svar.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new ProtectedAreaSourceUnavailableException(
                $"Verneområdetjenesten svarte ikke på offset {offset}.", e);
        }
    }

    /// <summary>
    /// Features fra ett svar.
    ///
    /// TJENESTEN SVARER 200 MED HTML NÅR DEN FEILER. Det er målt: en side på 2 000
    /// features ga en HTML-side med teksten «Application Error» og statuskode 200. Et
    /// svar som ikke er JSON må derfor behandles som utilgjengelig kilde og ikke som
    /// tom side — ellers stopper hentingen stille og vi tror vi er ferdige.
    /// </summary>
    private List<ProtectedArea> Tolk(string innhold, int offset)
    {
        if (!innhold.TrimStart().StartsWith('{'))
        {
            throw new ProtectedAreaSourceUnavailableException(
                $"Verneområdetjenesten svarte med noe annet enn JSON på offset {offset} "
                + $"(starter med «{new string(innhold.TrimStart().Take(40).ToArray())}»).");
        }

        using var dokument = JsonDocument.Parse(innhold);

        if (dokument.RootElement.TryGetProperty("error", out var feil))
        {
            throw new ProtectedAreaSourceUnavailableException(
                $"Verneområdetjenesten returnerte en feil på offset {offset}: {feil}");
        }

        if (!dokument.RootElement.TryGetProperty("features", out var features)
            || features.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var resultat = new List<ProtectedArea>(_oppsett.PageSize);

        foreach (var feature in features.EnumerateArray())
        {
            var omraade = TolkFeature(feature);

            if (omraade is not null) resultat.Add(omraade);
        }

        return resultat;
    }

    private ProtectedArea? TolkFeature(JsonElement feature)
    {
        if (!feature.TryGetProperty("properties", out var egenskaper)) return null;

        var verneform = Tekst(egenskaper, "verneform");

        if (verneform is not null && _oppsett.ExcludedProtectionForms.Contains(verneform))
        {
            return null;
        }

        var naturvernId = Tekst(egenskaper, "naturvernId");

        if (string.IsNullOrWhiteSpace(naturvernId))
        {
            _logger.LogWarning("Verneområder: hoppet over en feature uten naturvernId");
            return null;
        }

        // offisieltNavn først, slik Artskart 2 gjør. Navnet kan endres i kilden, og det
        // er en av endringene oppdateringen skal plukke opp.
        var navn = Tekst(egenskaper, "offisieltNavn") ?? Tekst(egenskaper, "navn");

        if (string.IsNullOrWhiteSpace(navn))
        {
            _logger.LogWarning("Verneområder: {Fid} har verken offisieltNavn eller navn", naturvernId);
            return null;
        }

        if (!feature.TryGetProperty("geometry", out var geometri) || geometri.ValueKind == JsonValueKind.Null)
        {
            _logger.LogWarning("Verneområder: {Fid} har ingen geometri", naturvernId);
            return null;
        }

        var omriss = TolkGeometri(geometri);

        if (omriss is null) return null;

        var projisert = _transformator.TransformGeometry(omriss, KildeEpsg, MaalEpsg, Desimaler);

        return new ProtectedArea(
            Fid: "Naturbase " + naturvernId,
            Name: navn,
            Geometry: projisert,
            Bbox: TilBbox(projisert));
    }

    /// <summary>
    /// Polygon eller MultiPolygon til NetTopologySuite. Andre typer logges og hoppes
    /// over — tjenesten leverer bare disse to i dag.
    /// </summary>
    private Geometry? TolkGeometri(JsonElement geometri)
    {
        var type = Tekst(geometri, "type");

        if (!geometri.TryGetProperty("coordinates", out var koordinater)) return null;

        switch (type)
        {
            case "Polygon":
                return TolkPolygon(koordinater);

            case "MultiPolygon":
                var deler = koordinater.EnumerateArray()
                    .Select(TolkPolygon)
                    .Where(x => x is not null)
                    .Cast<Polygon>()
                    .ToArray();

                return deler.Length == 0 ? null : _fabrikk.CreateMultiPolygon(deler);

            default:
                _logger.LogWarning("Verneområder: geometritypen {Type} håndteres ikke", type);
                return null;
        }
    }

    /// <summary>
    /// Første ring er ytterkant, resten er hull. Det er samme tolkning som
    /// NetTopologySuite sin egen GeoJSON-leser gjør, og den er uavhengig av hvilken vei
    /// ringene går — GeoJSON-spesifikasjonen krever en orientering, men produsenter
    /// følger den ikke alltid.
    /// </summary>
    private Polygon? TolkPolygon(JsonElement ringer)
    {
        LinearRing? ytre = null;
        var hull = new List<LinearRing>();

        foreach (var ring in ringer.EnumerateArray())
        {
            var punkter = ring.EnumerateArray()
                .Select(TolkPunkt)
                .Where(x => x is not null)
                .Cast<Coordinate>()
                .ToArray();

            // En ring trenger minst fire punkter, der første og siste er like.
            if (punkter.Length < 4) continue;

            var lukket = punkter[0].Equals2D(punkter[^1])
                ? punkter
                : [.. punkter, punkter[0]];

            var linearRing = _fabrikk.CreateLinearRing(lukket);

            if (ytre is null) ytre = linearRing;
            else hull.Add(linearRing);
        }

        return ytre is null ? null : _fabrikk.CreatePolygon(ytre, hull.ToArray());
    }

    private static Coordinate? TolkPunkt(JsonElement punkt)
    {
        if (punkt.ValueKind != JsonValueKind.Array) return null;

        var tall = punkt.EnumerateArray().ToArray();

        return tall.Length < 2 ? null : new Coordinate(tall[0].GetDouble(), tall[1].GetDouble());
    }

    /// <summary>
    /// <c>minx,miny,maxx,maxy</c> med heltall, slik Artskart 2 skriver
    /// <c>Area.Bbox</c> i <c>EnvelopeToBbox</c>. Verdiene avkortes, ikke rundes — det er
    /// en cast i Artskart 2.
    /// </summary>
    private static string TilBbox(Geometry geometri)
    {
        var e = geometri.EnvelopeInternal;

        return $"{(int)e.MinX},{(int)e.MinY},{(int)e.MaxX},{(int)e.MaxY}";
    }

    private static string? Tekst(JsonElement element, string navn) =>
        element.TryGetProperty(navn, out var verdi) && verdi.ValueKind == JsonValueKind.String
            ? verdi.GetString()
            : null;
}

using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;

namespace Artskart3.Core.Application.Import.Sensitivity;

/// <summary>
/// Finner maskeringsruten et funn skal grovnes til. Port av Artskart 2s
/// <c>SqlCustomGridService</c> og <c>GeometryUtils</c>.
///
/// RUTENE FORHÅNDSLASTES I ET SØKETRE. Artskart 2 gjør ett SQL-oppslag per sensitiv
/// observasjon, med en egen tilkobling hver gang. Tabellene er små — 89 736 + 22 608 +
/// 5 784 ruter — så de lastes én gang per størrelse og legges i et <c>STRtree</c>, slik
/// <c>GeographyService</c> gjør for områdene. Plan 4.10.1 punkt 5.
///
/// SYNKRON. Artskart 2s maskeringsmetoder er `async` og kalles med
/// `.GetAwaiter().GetResult()` i hvert ledd — en falsk asynkronitet planen ber oss rydde
/// (4.10.1 punkt 4). Oppslaget er et minneoppslag, så synkront er det riktige.
/// </summary>
public sealed class MaskingGridService : IMaskingGridService
{
    /// <summary>
    /// Origo for det beregnede rutenettet. Artskart 2s verdi, og alle rutene i
    /// <c>Maskeringsruter_*</c> ligger på dette gitteret — målt på alle 118 128.
    /// </summary>
    private const int GitterØst = -216000;
    private const int GitterNord = 6326000;

    /// <summary>Størrelsene som har en tabell. Over 16 km beregnes ruten alltid.</summary>
    private static readonly int[] Tabellstørrelser = [4, 8, 16];

    private readonly IMaskingGridSource _kilde;
    private readonly GeometryFactory _fabrikk =
        new(new PrecisionModel(PrecisionModels.Floating), CoordinateSystems.Etrs89UtmZone33N);

    private readonly Dictionary<int, STRtree<Geometry>> _trær = [];
    private readonly Lock _låse = new();

    public MaskingGridService(IMaskingGridSource kilde) => _kilde = kilde;

    public MaskingCell GetCell(int east, int north, int cellSizeKm)
    {
        if (cellSizeKm <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cellSizeKm), cellSizeKm,
                "Rutestørrelse 0 betyr skjul, og da skal det ikke slås opp en rute.");
        }

        var fraTabell = FinnIRutenett(east, north, cellSizeKm);

        return fraTabell ?? BeregnRute(east, north, cellSizeKm);
    }

    /// <summary>
    /// Ruten fra <c>Maskeringsruter_*</c>, eller <c>null</c> om størrelsen ikke har en
    /// tabell eller rutenettet ikke dekker punktet.
    /// </summary>
    private MaskingCell? FinnIRutenett(int east, int north, int cellSizeKm)
    {
        if (!Tabellstørrelser.Contains(cellSizeKm)) return null;

        var punkt = _fabrikk.CreatePoint(new Coordinate(east, north));
        var tre = HentTre(cellSizeKm);

        foreach (var rute in tre.Query(punkt.EnvelopeInternal))
        {
            if (!rute.Intersects(punkt)) continue;

            var senter = rute.Centroid;

            return new MaskingCell(
                rute,
                (int)senter.X,
                (int)senter.Y,
                HalveDiagonalen(cellSizeKm),
                FromGridTable: true);
        }

        return null;
    }

    /// <summary>
    /// Ruten beregnet fra det faste gitteret. Artskart 2s
    /// <c>GetStandardSquarePolygonForPoint</c>.
    ///
    /// HELTALLSDIVISJONEN AVKORTER MOT NULL, ikke nedover. For punkter vest for origo
    /// (øst under -216 000) gir det en annen rute enn en gulvfunksjon ville gitt. Det er
    /// Artskart 2s oppførsel, og den er bevart — i Norge ligger ingen koordinat der, så
    /// forskjellen er teoretisk.
    /// </summary>
    private MaskingCell BeregnRute(int east, int north, int cellSizeKm)
    {
        var celle = cellSizeKm * 1000;
        var kolonne = (int)((east - (double)GitterØst) / celle);
        var rad = (int)((north - (double)GitterNord) / celle);

        var startØst = GitterØst + (kolonne * celle);
        var startNord = GitterNord + (rad * celle);

        var omriss = _fabrikk.CreatePolygon(_fabrikk.CreateLinearRing(
        [
            new Coordinate(startØst, startNord),
            new Coordinate(startØst + celle, startNord),
            new Coordinate(startØst + celle, startNord + celle),
            new Coordinate(startØst, startNord + celle),
            new Coordinate(startØst, startNord)
        ]));

        return new MaskingCell(
            omriss,
            startØst + (celle / 2),
            startNord + (celle / 2),
            HalveDiagonalen(cellSizeKm),
            FromGridTable: false);
    }

    /// <summary>
    /// Halve diagonalen i ruten, avkortet — radiusen i den omskrevne sirkelen. Det er
    /// hvor feil den maskerte koordinaten kan være: 2 828 m for en 4 km-rute, 35 355 for
    /// 50 km.
    ///
    /// Artskart 2 tar <c>Math.Max</c> mot postens egen presisjon. Det hører på
    /// observasjonen og ikke på ruten, så det gjøres i steget.
    /// </summary>
    public static int HalveDiagonalen(int cellSizeKm) => (int)(cellSizeKm * 1000 * Math.Sqrt(2) / 2);

    private STRtree<Geometry> HentTre(int cellSizeKm)
    {
        lock (_låse)
        {
            if (_trær.TryGetValue(cellSizeKm, out var ferdig)) return ferdig;

            var tre = new STRtree<Geometry>();

            foreach (var rute in _kilde.LoadCells(cellSizeKm))
            {
                tre.Insert(rute.EnvelopeInternal, rute);
            }

            // STRtree må bygges før første spørring, og er uforanderlig etterpå.
            tre.Build();
            _trær[cellSizeKm] = tre;

            return tre;
        }
    }
}

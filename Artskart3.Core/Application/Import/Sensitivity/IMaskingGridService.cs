using NetTopologySuite.Geometries;

namespace Artskart3.Core.Application.Import.Sensitivity;

/// <summary>
/// Maskeringsrutenettet. Finner ruten et punkt ligger i, og senterpunktet funnet skal
/// flyttes til.
/// </summary>
public interface IMaskingGridService
{
    /// <summary>
    /// Ruten punktet ligger i, for oppgitt cellestørrelse.
    ///
    /// FINNER ALLTID EN RUTE. Mangler rutenettet dekning, eller er cellestørrelsen over
    /// 16 km, beregnes ruten fra et fast gitter i stedet. Det er Artskart 2s oppførsel —
    /// se <see cref="MaskingCell.FromGridTable"/> for hvordan de to skilles.
    /// </summary>
    /// <param name="east">Østkoordinat i UTM 33.</param>
    /// <param name="north">Nordkoordinat i UTM 33.</param>
    /// <param name="cellSizeKm">Rutestørrelsen i kilometer.</param>
    MaskingCell GetCell(int east, int north, int cellSizeKm);
}

/// <summary>
/// Én maskeringsrute.
/// </summary>
/// <param name="Polygon">Rutens omriss. Blir den maskerte lokalitetens geometri.</param>
/// <param name="CentreEast">Senterpunktets østkoordinat, avkortet til heltall slik Artskart 2 gjør.</param>
/// <param name="CentreNorth">Senterpunktets nordkoordinat.</param>
/// <param name="PrecisionInMeters">
/// Halve diagonalen i ruten, avkortet. Det er hvor feil den maskerte koordinaten kan
/// være — 2 828 for en 4 km-rute, 35 355 for 50 km.
/// </param>
/// <param name="FromGridTable">
/// Kom ruten fra <c>Maskeringsruter_*</c>-tabellene, eller ble den beregnet? Beregnet
/// betyr at rutenettet manglet dekning, og det er verdt å logge — Artskart 2 gjør det
/// stille, og da går en endring i rutenettet upåaktet hen.
/// </param>
public readonly record struct MaskingCell(
    Geometry Polygon,
    int CentreEast,
    int CentreNorth,
    int PrecisionInMeters,
    bool FromGridTable);

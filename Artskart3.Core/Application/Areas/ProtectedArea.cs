using NetTopologySuite.Geometries;

namespace Artskart3.Core.Application.Areas;

/// <summary>
/// Ett verneområde slik det kommer fra kilden, etter at geometrien er reprojisert og
/// rundet. Flat med vilje — den skal bare bære det <c>Area</c>-raden trenger.
/// </summary>
/// <param name="Fid">
/// <c>"Naturbase " + naturvernId</c>, slik Artskart 2 bygger den. Alle 3 514 id-ene i
/// kilden starter med <c>VV</c> — verifisert — men det er en egenskap ved dataene, ikke
/// en garanti i skjemaet. Se plan 4.12.10.
/// </param>
/// <param name="Name">
/// <c>offisieltNavn</c> hvis satt, ellers <c>navn</c>. Navn kan endres i kilden, og det
/// er noe oppdateringen skal plukke opp.
/// </param>
/// <param name="Geometry">
/// Omrisset i UTM 33, rundet til to desimaler og merket 25833. Reprojiseringen fra
/// lengde/bredde er reell; SRID-merkingen følger beslutningen i plan 4.12.3.
/// </param>
/// <param name="Bbox">
/// Omsluttende rektangel som <c>minx,miny,maxx,maxy</c> med heltall, slik Artskart 2
/// skriver det i <c>Area.Bbox</c>.
/// </param>
public sealed record ProtectedArea(
    string Fid,
    string Name,
    Geometry Geometry,
    string Bbox);

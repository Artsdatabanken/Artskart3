using NetTopologySuite.Geometries;

namespace Artskart3.Core.Application.Import.Sensitivity;

/// <summary>
/// Leverer maskeringsrutene til <see cref="IMaskingGridService"/>. Egen abstraksjon av
/// samme grunn som <c>IAreaGeometrySource</c>: tjenesten laster dem én gang og holder
/// dem i minnet, og en test skal kunne gi tre ruter i stedet for 118 128.
/// </summary>
public interface IMaskingGridSource
{
    /// <summary>
    /// Rutene for én cellestørrelse. Kalles én gang per størrelse per tjenesteinstans.
    /// </summary>
    /// <param name="cellSizeKm">4, 8 eller 16. Andre størrelser har ingen tabell.</param>
    IReadOnlyList<Geometry> LoadCells(int cellSizeKm);
}

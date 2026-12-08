using NetTopologySuite.Geometries;

namespace Artskart3.Core.Domain.Entities;

public partial class SensitiveObservationDatum
{
    public int ObservationId { get; set; }

    public double Latitude { get; set; }

    public double Longitude { get; set; }

    public int? CoordinatePrecisionInMeters { get; set; }

    public int East { get; set; }

    public int North { get; set; }

    public string? Locality { get; set; }

    public string? Notes { get; set; }

    public DateTime? DateTimeCollected { get; set; }

    public Geometry? Geometry { get; set; }

    /// <summary>
    /// Feltene maskeringen tømmer, som JSON sortert på nøkkel — den ordrette
    /// datostrengen, bestemmelsesdatoen og de dynamiske egenskapene som bærer posisjon.
    ///
    /// UTEN DENNE ER MASKERINGEN IRREVERSIBEL. De andre ti kolonnene bærer koordinat,
    /// presisjon, lokalitet, merknad, innsamlingsdato og geometri, men ikke disse. Samme
    /// kolonne og type som Artskart 2 (<c>nvarchar(max)</c>, nullbar).
    /// </summary>
    public string? MaskedProperties { get; set; }

    public virtual Observation Observation { get; set; } = null!;
}

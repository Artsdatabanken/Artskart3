using Artskart3.Core.Domain.Enums;

namespace Artskart3.Core.Application.DTOs;

/// <summary>Sorteringen av listevisningen. Tomme verdier kommer sist i begge retninger.</summary>
public class ObservationSortDto
{
    public ObservationSortColumn Column { get; set; }

    public bool Descending { get; set; }

    /// <summary>
    /// ID-ene i kolonnen i stigende rekkefølge, slik klienten vil ha dem. Påkrevd når
    /// <see cref="ObservationSortColumnExtensions.NeedsValueOrder"/>. ID-er som mangler,
    /// sorteres som tomme.
    /// </summary>
    public int[]? ValueOrder { get; set; }
}

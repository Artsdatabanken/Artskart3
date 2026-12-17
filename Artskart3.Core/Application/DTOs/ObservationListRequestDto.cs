namespace Artskart3.Core.Application.DTOs;

/// <summary>
/// Filteret og sorteringen til listevisningen. Sorteringen er ikke en del av filteret, så den
/// blir ikke med i lagrede filtre, eksporter eller tellinger.
/// </summary>
public class ObservationListRequestDto : ObservationSearchFilterDto
{
    /// <summary>Uten verdi: nyeste funn først.</summary>
    public ObservationSortDto? Sort { get; set; }
}

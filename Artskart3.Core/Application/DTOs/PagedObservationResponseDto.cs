namespace Artskart3.Core.Application.DTOs;

public class PagedObservationResponseDto
{
    public IEnumerable<ObservationDto>? Items { get; set; }

    public int PageNumber { get; set; }

    public int ResultsPerPage { get; set; }

    public int LookaheadCount { get; set; }

    public bool HasMorePages { get; set; }

    /// <summary>
    /// Filteret har flere funn enn <see cref="Constants.SearchConstants.MaxSortableObservations"/>.
    /// Siden er da sortert med nyeste funn først i stedet for på kolonnen det ble spurt om.
    /// </summary>
    public bool SortLimitExceeded { get; set; }
}

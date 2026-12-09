namespace Artskart3.Core.Application.DTOs;

public class ObservationSummaryRequestDto
{
    public IEnumerable<int> LocationIds { get; set; } = [];
    public ObservationSearchFilterDto? Filter { get; set; }
}

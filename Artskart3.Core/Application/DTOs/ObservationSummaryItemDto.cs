namespace Artskart3.Core.Application.DTOs;

public class ObservationSummaryItemDto
{
    public int Id { get; set; }
    public DateTime? DateTimeCollected { get; set; }
    public string? Collector { get; set; }
    public int LocationId { get; set; }
}

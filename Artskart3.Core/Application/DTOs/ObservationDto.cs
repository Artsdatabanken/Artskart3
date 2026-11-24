namespace Artskart3.Core.Application.DTOs;

public record ObservationDto
{
    public int Id { get; set; }

    public string? PreferredPopularName { get; set; }

    public string? ScientificName { get; set; }

    public string? Author { get; set; }

    public string? Institution { get; set; }

    public string? Dataset { get; set; }

    public string? Locality { get; set; }

    public string? MunicipalityId { get; set; }

    public string? CountyId { get; set; }

    public int? TaxonGroupId { get; set; }

    public int? CategoryId { get; set; }

    public int? BasisOfRecordId { get; set; }

    public int? BehaviorId { get; set; }

    public int RegistrationStatusId { get; set; }

    public string? IndividualCount { get; set; }

    public string? Collector { get; set; }

    public int? AlienSpeciesCategoryId { get; set; }

    public DateTime? DateTimeCollected { get; set; }

    public int? CoordinatePrecisionInMeters { get; set; }

    public ObservationPointDto? Point { get; set; }
}

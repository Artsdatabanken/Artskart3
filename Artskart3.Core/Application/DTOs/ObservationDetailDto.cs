namespace Artskart3.Core.Application.DTOs;

public class ObservationDetailDto
{
    public int Id { get; init; }
    public string? PopularName { get; init; }
    public string? ScientificName { get; init; }
    public string? Author { get; init; }
    public int ExternalTaxonId { get; init; }
    public int? CategoryId { get; init; }
    public string? CategoryCode { get; init; }
    public int? CategoryTypeId { get; init; }
    public string? AssessmentUrl { get; set; }
    public List<ObservationAssessmentDto> Assessments { get; init; } = [];
    public DateTime? Collected { get; init; }
    public ObservationPeriodDto? CollectedPeriod { get; set; }
    public string? Collector { get; init; }
    public string? IdentifiedBy { get; set; }
    public int? IdentifiedYear { get; init; }
    public string? IdentificationRemarks { get; set; }
    public string? BasisOfRecord { get; init; }
    public List<string> Behaviors { get; init; } = [];
    /// <summary>Artsobservasjoners aktivitetskode, for eksempel «Call». Mer detaljert enn <see cref="Behaviors"/>.</summary>
    public string? Activity { get; set; }
    public string? Count { get; set; }
    /// <summary>DwC organismQuantityType som kilden skrev den, for eksempel «Plants» eller «% cover».</summary>
    public string? CountUnit { get; set; }
    public int? Quality { get; init; }
    public List<string> Tags { get; init; } = [];
    public bool HasErrors { get; init; }
    public string? Habitat { get; set; }
    public string? Substrate { get; set; }
    public string? Notes { get; set; }
    public int? LocationId { get; init; }
    public string? Locality { get; init; }
    public List<string> ProtectedAreas { get; set; } = [];
    public List<string> Counties { get; set; } = [];
    public List<string> Municipalities { get; set; } = [];
    public ObservationPointDto? Point { get; set; }
    public int? CoordinatePrecision { get; init; }
    public string? Institution { get; init; }
    public string? Dataset { get; init; }
    public List<string> Projects { get; set; } = [];
    public string? CatalogNumber { get; init; }
    public string? OccurrenceId { get; init; }
    public string? OriginalUrl { get; init; }
    public List<ObservationMediaDto> Images { get; set; } = [];
}

/// <summary>
/// Start og slutt som ISO 8601 med den presisjonen kilden har: «2005», «2005-03», «2005-03-28»
/// eller «2005-03-28T10:35».
/// </summary>
public record ObservationPeriodDto(string Start, string End);

public class ObservationAssessmentDto
{
    public int CategoryId { get; init; }
    public string CategoryCode { get; init; } = null!;
    public int CategoryTypeId { get; init; }
    public string? AssessmentUrl { get; init; }
}

public record ObservationPointDto(double Latitude, double Longitude, int East, int North);

public class ObservationMediaDto
{
    public int Id { get; init; }
    public string? Origin { get; set; }
    public string MimeType { get; init; } = "";
    public bool HasStoredImage { get; init; }
    public string? Description { get; init; }
    public string? RightsHolder { get; init; }
    public string? License { get; init; }
}

public record ObservationImageFile(byte[] Bytes, string ContentType);

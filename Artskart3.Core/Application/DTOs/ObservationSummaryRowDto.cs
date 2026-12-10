namespace Artskart3.Core.Application.DTOs;

/// <summary>
/// Antall funn for én kombinasjon av lokasjon, takson, taksongruppe, kategori og registreringsstatus.
/// </summary>
public class ObservationSummaryRowDto
{
    public int LocationId { get; set; }
    public string? Locality { get; set; }
    public int? CoordinatePrecision { get; set; }
    public string? MunicipalityName { get; set; }
    public string? CountyName { get; set; }
    public int TaxonId { get; set; }
    public string? PreferredPopularName { get; set; }
    public string? ScientificName { get; set; }
    public int TaxonGroupId { get; set; }
    public string? TaxonGroupName { get; set; }
    public int? CategoryId { get; set; }
    public int? AlienSpeciesCategoryId { get; set; }
    public string? AlienSpeciesCategoryCode { get; set; }
    public string? CategoryCode { get; set; }
    public int? CategoryTypeId { get; set; }
    public int RegistrationStatusId { get; set; }
    public int Count { get; set; }

    /// <summary>Funnets ID når <see cref="Count"/> er 1, ellers null.</summary>
    public int? ObservationId { get; set; }
}

namespace Artskart3.Core.Application.DTOs;

/// <summary>
/// Én side med funn av ett takson med én registreringsstatus, nyeste først.
/// </summary>
public class ObservationSummaryPageRequestDto
{
    public IEnumerable<int> LocationIds { get; set; } = [];
    public ObservationSearchFilterDto? Filter { get; set; }
    public int TaxonId { get; set; }
    public int RegistrationStatusId { get; set; }

    /// <summary>Begrenser til én taksongruppe når satt.</summary>
    public int? TaxonGroupId { get; set; }

    /// <summary>Begrenser til disse kategoriene når satt. null i listen betyr funn uten kategori.</summary>
    public IEnumerable<int?>? CategoryIds { get; set; }

    /// <summary>Begrenser til disse fremmedartskategoriene. null i listen betyr funn uten fremmedartskategori.</summary>
    public IEnumerable<int?>? AlienSpeciesCategoryIds { get; set; }

    public int Skip { get; set; }
    public int Take { get; set; }
}

using Artskart3.Core.Domain.Enums;

namespace Artskart3.Core.Application.DTOs;

/// <summary>Antall registreringer med funndato i ett år.</summary>
public class StatisticsYearDto
{
    public int Year { get; set; }

    public int Count { get; set; }
}

/// <summary>
/// Én dataleverandør. <see cref="Id"/> er den samme id-en som filteret bruker i
/// <c>OrganizationIds</c>.
/// </summary>
public class StatisticsInstitutionDto
{
    public int Id { get; set; }

    public int Count { get; set; }

    /// <summary>Antall ulike arter. Funn bestemt til slekt eller høyere telles ikke.</summary>
    public int SpeciesCount { get; set; }
}

/// <summary>
/// Tabellene i statistikkfanen unntatt artene. Listene er korte og sendes hele.
/// </summary>
public class StatisticsOverviewDto
{
    /// <summary>Nyeste år først. Funn uten funndato er ikke med.</summary>
    public required List<StatisticsYearDto> Years { get; set; }

    /// <summary>Flest registreringer først.</summary>
    public required List<StatisticsInstitutionDto> Institutions { get; set; }

    /// <summary>Flest registreringer først.</summary>
    public required List<FacetBucketDto> TaxonGroups { get; set; }
}

/// <summary>
/// Én art med antall registreringer. Underarter og andre taksa under artsnivå er regnet
/// med i arten sin.
/// </summary>
public class StatisticsSpeciesDto
{
    public int TaxonId { get; set; }

    public string? ScientificName { get; set; }

    public string? Author { get; set; }

    public string? PopularName { get; set; }

    /// <summary>Den vanligste kategorien blant artens registreringer i utvalget.</summary>
    public int? CategoryId { get; set; }
    public int? AlienSpeciesCategoryId { get; set; }

    public int Count { get; set; }
}

/// <summary>Sorteringen av artstabellen. Tomme verdier kommer sist i begge retninger.</summary>
/// <param name="Column">Kolonnen.</param>
/// <param name="Descending">Synkende rekkefølge.</param>
/// <param name="CategoryOrder">
/// Kategori-ID-ene i stigende rekkefølge, slik klienten vil ha dem.
/// </param>
public sealed record StatisticsSpeciesSort(
    StatisticsSpeciesSortColumn Column, bool Descending, int[]? CategoryOrder = null);

/// <summary>Én side av artstabellen.</summary>
public class StatisticsSpeciesPageDto
{
    /// <summary>Antall arter i hele utvalget.</summary>
    public int Total { get; set; }

    public required List<StatisticsSpeciesDto> Species { get; set; }
}

/// <summary>Antall registreringer for én art med én kategori.</summary>
public sealed record SpeciesCategoryCount(int TaxonId, int? CategoryId, int Count);

/// <summary>Navnene som vises for en art.</summary>
public sealed record SpeciesNames(string? ScientificName, string? Author, string? PopularName);

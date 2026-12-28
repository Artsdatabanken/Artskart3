using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Domain.BusinessModels;
using Artskart3.Core.Domain.Enums;

namespace Artskart3.Core.Domain.RepositoryInterfaces;

public interface ISearchRepository
{
    Task<IEnumerable<TaxonDto>> GetTaxonsAsync(string name, int maxCount = 20, CancellationToken cancellationToken = default);
    Task<List<LocationModel>> GetLocationsAsync(LocationSearchFilterDto? filter = null, CancellationToken cancellationToken = default);
    Task<LocationCountDto> GetLocationCountAsync(LocationSearchFilterDto? filter = null, CancellationToken cancellationToken = default);
    Task<List<ObservationDto>> GetObservationsAsync(ObservationSearchFilterDto filter, CancellationToken cancellationToken = default);

    /// <summary>Som <see cref="GetObservationsAsync"/>, men med eldste funn først og funn uten dato sist.</summary>
    Task<List<ObservationDto>> GetOldestObservationsAsync(ObservationSearchFilterDto filter, CancellationToken cancellationToken = default);

    /// <summary>
    /// ID-ene til alle funnene i filteret, sortert på en annen kolonne enn dato. Null når det er
    /// flere enn <see cref="Constants.SearchConstants.MaxSortableObservations"/>.
    /// </summary>
    Task<int[]?> GetSortedObservationIdsAsync(
        ObservationSearchFilterDto filter, ObservationSortDto sort, CancellationToken cancellationToken = default);

    /// <summary>Siden <paramref name="filter"/> ber om, fra ferdig sorterte ID-er.</summary>
    Task<List<ObservationDto>> GetObservationsPageAsync(
        IReadOnlyList<int> sortedIds, ObservationSearchFilterDto filter, CancellationToken cancellationToken = default);

    Task<List<ObservationImageDto>> GetObservationImagesAsync(ObservationSearchFilterDto filter, CancellationToken cancellationToken = default);
    Task<List<ObservationSummaryRowDto>> GetObservationSummaryAsync(ObservationSummaryRequestDto request, CancellationToken cancellationToken = default);
    Task<List<ObservationSummaryItemDto>> GetObservationSummaryPageAsync(ObservationSummaryPageRequestDto request, CancellationToken cancellationToken = default);
    Task<IEnumerable<AreaMarkerDto>> GetAreaMarkersAsync(int zoomLevel, LocationSearchFilterDto? filter = null, CancellationToken cancellationToken = default);
    Task<IEnumerable<LocationPolygonDto>> GetLocationPolygonsAsync(LocationSearchFilterDto? filter = null, CancellationToken cancellationToken = default);
    Task<IEnumerable<AreaCountDto>> GetAreaCountsAsync(int zoomLevel, LocationSearchFilterDto? filter = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Fasett-tall for én dimensjon, aggregert live — antall per bøtte, med filteret
    /// anvendt minus dimensjonens egen gruppe. Fall-through når fasett-bufferen ikke
    /// dekker filteret.
    /// </summary>
    /// <param name="filter">Filteret fra <see cref="ResolveFacetFilterAsync"/>.</param>
    /// <param name="facet">Dimensjonen det skal telles per bøtte for.</param>
    /// <param name="mask">Bool-filtrene som skal gjelde, se <see cref="FilterMask"/>.</param>
    /// <param name="cancellationToken">Avbrytelse.</param>
    Task<Dictionary<int, int>> AggregateFacetCountsAsync(
        ResolvedFacetFilter filter, FacetDimension facet, FilterMask.Selection mask,
        CancellationToken cancellationToken = default);

    Task<Dictionary<int, int>> AggregateAlienSpeciesCategoryCountsAsync(
        ResolvedFacetFilter filter, FilterMask.Selection mask, CancellationToken cancellationToken = default);

    /// <summary>
    /// Antall observasjoner for filteret med ett bool-alternativ satt. Fall-through for
    /// maskefasettene.
    /// </summary>
    Task<int> AggregateFacetTotalAsync(
        ResolvedFacetFilter filter, FilterMask.Selection mask,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Flere fasett-tellinger i én spørring: antall per kombinasjon av dimensjonene og
    /// bool-feltene. Hele filteret gjelder, så ingen av dimensjonene kan ha et eget valg.
    /// Se <see cref="FacetAggregationPlan"/>.
    /// </summary>
    /// <param name="filter">Filteret fra <see cref="ResolveFacetFilterAsync"/>.</param>
    /// <param name="facets">Dimensjonene, i rekkefølgen verdiene skal ha i svaret.</param>
    /// <param name="bits">Bool-feltene det grupperes på, se <see cref="FilterMask"/>.</param>
    /// <param name="mask">Bool-filtrene som skal gjelde.</param>
    /// <param name="cancellationToken">Avbrytelse.</param>
    Task<IReadOnlyList<FacetCombination>> AggregateFacetCombinationsAsync(
        ResolvedFacetFilter filter, IReadOnlyList<FacetDimension> facets, byte bits, FilterMask.Selection mask,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deler opp det egendefinerte området og slår opp lokasjonene i filteret. Gjøres én
    /// gang, før aggregeringene som deler svaret.
    /// </summary>
    Task<ResolvedFacetFilter> ResolveFacetFilterAsync(
        IObservationFilter filter, CancellationToken cancellationToken = default);

    /// <summary>
    /// Fasett-tall for områdelistene: antall per område-Fid, med filteret anvendt minus
    /// brukerens egen geografi og minus kartutsnittet.
    ///
    /// Dekker fylker, kommuner, havområder og Svalbard i én omgang. Områder uten treff
    /// utelates — kalleren viser 0 for det som mangler.
    /// </summary>
    Task<Dictionary<string, int>> GetAreaFacetCountsAsync(
        IObservationFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Antall registreringer per funnår. Funn uten funndato utelates.</summary>
    /// <param name="filter">Filteret fra <see cref="ResolveFacetFilterAsync"/>.</param>
    /// <param name="cancellationToken">Avbrytelse.</param>
    Task<Dictionary<int, int>> AggregateYearCountsAsync(
        ResolvedFacetFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Antall ulike arter per dataleverandør.</summary>
    /// <param name="filter">Filteret fra <see cref="ResolveFacetFilterAsync"/>.</param>
    /// <param name="cancellationToken">Avbrytelse.</param>
    Task<Dictionary<int, int>> AggregateSpeciesPerInstitutionAsync(
        ResolvedFacetFilter filter, CancellationToken cancellationToken = default);

    /// <summary>
    /// Antall registreringer per art og kategori. Funn som ikke er bestemt til art,
    /// utelates.
    /// </summary>
    /// <param name="filter">Filteret fra <see cref="ResolveFacetFilterAsync"/>.</param>
    /// <param name="cancellationToken">Avbrytelse.</param>
    Task<IReadOnlyList<SpeciesCategoryCount>> AggregateSpeciesCountsAsync(
        ResolvedFacetFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Gjeldende fremmedartskategori per art, med Norge foran Svalbard.</summary>
    Task<Dictionary<int, int>> GetSpeciesAlienCategoryIdsAsync(
        int[] taxonIds, CancellationToken cancellationToken = default);

    /// <summary>Navnene til taksonene. Taksa som ikke finnes, er ikke med.</summary>
    Task<Dictionary<int, SpeciesNames>> GetSpeciesNamesAsync(
        IReadOnlyCollection<int> taxonIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Plassen hvert takson har når de sorteres på navnet i <paramref name="column"/>. Like navn
    /// har samme plass. Taksa uten navnet er ikke med.
    /// </summary>
    Task<Dictionary<int, int>> GetTaxonNameRanksAsync(
        StatisticsSpeciesSortColumn column, CancellationToken cancellationToken = default);
}

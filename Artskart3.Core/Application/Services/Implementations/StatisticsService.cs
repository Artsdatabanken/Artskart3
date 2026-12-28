using System.Security.Cryptography;
using System.Text.Json;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.Enums;
using Artskart3.Core.Domain.RepositoryInterfaces;
using Microsoft.Extensions.Caching.Memory;

namespace Artskart3.Core.Application.Services.Implementations;

/// <summary>
/// Tabellene i statistikkfanen, med de samme filterreglene som fasett-tallene.
///
/// Tallene leses fra fasett-bufferen når den dekker filteret, og telles ellers. Fasett-
/// tallene teller uten brukerens eget valg i gruppen, så når noe er valgt der, beholdes
/// bare de valgte.
/// </summary>
public class StatisticsService : IStatisticsService
{
    private static readonly FacetDimension TaxonGroupFacet =
        FacetCountCacheDimensions.All.Single(f => f.DimensionId == FacetDimensionIds.TaxonGroup);

    private static readonly FacetDimension InstitutionFacet =
        FacetCountCacheDimensions.All.Single(f => f.DimensionId == FacetDimensionIds.Institution);

    private static readonly TimeSpan SpeciesCacheDuration = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan TaxonNameRanksCacheDuration = TimeSpan.FromHours(1);

    private readonly IFacetCountService _facetCounts;
    private readonly IFacetCountCacheService _facetCache;
    private readonly ISearchRepository _repository;
    private readonly IFacetAggregationRunner _runner;
    private readonly FacetQueryLimiter _limiter;
    private readonly IMemoryCache _cache;

    public StatisticsService(
        IFacetCountService facetCounts,
        IFacetCountCacheService facetCache,
        ISearchRepository repository,
        IFacetAggregationRunner runner,
        FacetQueryLimiter limiter,
        IMemoryCache cache)
    {
        _facetCounts = facetCounts;
        _facetCache = facetCache;
        _repository = repository;
        _runner = runner;
        _limiter = limiter;
        _cache = cache;
    }

    /// <summary>Antall registreringer for én art, med artens vanligste kategori i utvalget.</summary>
    private sealed record SpeciesCount(int TaxonId, int? CategoryId, int Count);

    /// <inheritdoc />
    public async Task<StatisticsOverviewDto> GetOverviewAsync(
        IObservationFilter filter, CancellationToken cancellationToken = default)
    {
        // Oppslagene bruker forespørselens context og må være ferdige før fasett-tallene
        // starter, som også bruker den.
        var resolved = await _repository.ResolveFacetFilterAsync(filter, cancellationToken);
        var periods = await _facetCache.TryGetDimensionCountsAsync(
            FacetCountCacheDimensions.Period, filter, cancellationToken);
        var cachedSpeciesPerInstitution = await _facetCache.TryGetSpeciesPerInstitutionAsync(filter, cancellationToken);

        // Det bufferen ikke dekker, telles etter hverandre i én jobb. Fasett-tallene kan bruke
        // to plasser, så forespørselen holder aldri flere enn FacetCountOptions.MaxConcurrency.
        var liveCounts = periods is null || cachedSpeciesPerInstitution is null
            ? _runner.RunOnOwnContextAsync<(Dictionary<int, int>? Years, Dictionary<int, int>? SpeciesPerInstitution)>(
                async (repository, token) => (
                    periods is null ? await repository.AggregateYearCountsAsync(resolved, token) : null,
                    cachedSpeciesPerInstitution is null
                        ? await repository.AggregateSpeciesPerInstitutionAsync(resolved, token)
                        : null),
                cancellationToken)
            : Task.FromResult<(Dictionary<int, int>? Years, Dictionary<int, int>? SpeciesPerInstitution)>((null, null));
        var facets = _facetCounts.GetFacetCountsAsync(
            filter, [TaxonGroupFacet.Key, InstitutionFacet.Key], [], cancellationToken: cancellationToken);

        // Venter på begge, også når én feiler, så ingen telling fortsatt bruker en context
        // som er ryddet.
        await Task.WhenAll(liveCounts, facets);

        var dimensions = (await facets).Dimensions;
        var (liveYears, liveSpeciesPerInstitution) = await liveCounts;
        var years = periods is not null ? YearsFromPeriods(periods, filter.Period) : liveYears!;
        var speciesCounts = cachedSpeciesPerInstitution ?? liveSpeciesPerInstitution!;

        var institutions = SelectedOnly(dimensions, InstitutionFacet, filter.OrganizationIds)
            .Select(b => new StatisticsInstitutionDto
            {
                Id = b.Id,
                Count = b.Count,
                SpeciesCount = speciesCounts.GetValueOrDefault(b.Id),
            })
            .ToList();

        return new StatisticsOverviewDto
        {
            Years = years
                .OrderByDescending(y => y.Key)
                .Select(y => new StatisticsYearDto { Year = y.Key, Count = y.Value })
                .ToList(),
            Institutions = institutions,
            TaxonGroups = SelectedOnly(dimensions, TaxonGroupFacet, filter.TaxonGroupIds).ToList(),
        };
    }

    /// <inheritdoc />
    public async Task<StatisticsSpeciesPageDto> GetSpeciesAsync(
        IObservationFilter filter, int skip, int take, StatisticsSpeciesSort? sort = null,
        CancellationToken cancellationToken = default)
    {
        var species = await SpeciesCountsAsync(filter, cancellationToken);
        if (sort != null) species = await SortAsync(species, sort, cancellationToken);

        var page = species.Skip(skip).Take(take).ToList();
        var taxonIds = page.Select(s => s.TaxonId).ToArray();
        var names = await _repository.GetSpeciesNamesAsync(taxonIds, cancellationToken);
        var alienCategories = await _limiter.RunAsync(
            token => _repository.GetSpeciesAlienCategoryIdsAsync(taxonIds, token), cancellationToken);

        return new StatisticsSpeciesPageDto
        {
            Total = species.Count,
            Species = page.Select(s =>
            {
                var name = names.GetValueOrDefault(s.TaxonId);
                return new StatisticsSpeciesDto
                {
                    TaxonId = s.TaxonId,
                    ScientificName = name?.ScientificName,
                    Author = name?.Author,
                    PopularName = name?.PopularName,
                    CategoryId = s.CategoryId,
                    AlienSpeciesCategoryId = alienCategories.TryGetValue(s.TaxonId, out var categoryId) ? categoryId : null,
                    Count = s.Count,
                };
            }).ToList(),
        };
    }

    /// <summary>
    /// Alle artene i utvalget, flest registreringer først. Hver side trenger hele lista, så
    /// den holdes i minnet en stund per filter.
    /// </summary>
    private async Task<IReadOnlyList<SpeciesCount>> SpeciesCountsAsync(
        IObservationFilter filter, CancellationToken cancellationToken)
    {
        var cacheKey = "statistics_species_" + Convert.ToHexStringLower(
            SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes<object>(filter)));

        if (_cache.TryGetValue(cacheKey, out IReadOnlyList<SpeciesCount>? cached))
            return cached!;

        var rows = await _facetCache.TryGetSpeciesCountsAsync(filter, cancellationToken);
        if (rows is null)
        {
            var resolved = await _repository.ResolveFacetFilterAsync(filter, cancellationToken);
            rows = await _limiter.RunAsync(
                token => _repository.AggregateSpeciesCountsAsync(resolved, token), cancellationToken);
        }

        var species = rows
            .GroupBy(r => r.TaxonId)
            .Select(g => new SpeciesCount(
                g.Key,
                // Ved likt antall vises en kategori heller enn ingen.
                g.OrderByDescending(r => r.Count).ThenBy(r => r.CategoryId ?? int.MaxValue).First().CategoryId,
                g.Sum(r => r.Count)))
            .OrderByDescending(s => s.Count)
            .ThenBy(s => s.TaxonId)
            .ToList();

        // Bufferen har SizeLimit, så størrelsen må oppgis. Den trenger ikke være presis. Lav
        // prioritet: under minnepress skal artslistene ut før kartets data.
        _cache.Set(cacheKey, (IReadOnlyList<SpeciesCount>)species, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = SpeciesCacheDuration,
            Size = species.Count * 48L + 256,
            Priority = CacheItemPriority.Low,
        });

        return species;
    }

    /// <summary>
    /// Sorteringen er stabil, så arter med samme verdi beholder rekkefølgen med flest
    /// registreringer først.
    /// </summary>
    private async Task<IReadOnlyList<SpeciesCount>> SortAsync(
        IReadOnlyList<SpeciesCount> species, StatisticsSpeciesSort sort, CancellationToken cancellationToken)
    {
        switch (sort.Column)
        {
            case StatisticsSpeciesSortColumn.Count:
                return sort.Descending ? species : species.OrderBy(s => s.Count).ThenBy(s => s.TaxonId).ToList();

            case StatisticsSpeciesSortColumn.Category:
                var categoryRanks = (sort.CategoryOrder ?? []).Distinct()
                    .Select((id, index) => (id, index))
                    .ToDictionary(c => c.id, c => c.index);
                return ByRank(s => s.CategoryId is { } id && categoryRanks.TryGetValue(id, out var rank) ? rank : null);

            default:
                var nameRanks = await TaxonNameRanksAsync(sort.Column, cancellationToken);
                return ByRank(s => nameRanks.TryGetValue(s.TaxonId, out var rank) ? rank : null);
        }

        List<SpeciesCount> ByRank(Func<SpeciesCount, int?> rankOf)
        {
            var blankLast = species.OrderBy(s => rankOf(s) is null);
            return (sort.Descending ? blankLast.ThenByDescending(rankOf) : blankLast.ThenBy(rankOf)).ToList();
        }
    }

    private async Task<IReadOnlyDictionary<int, int>> TaxonNameRanksAsync(
        StatisticsSpeciesSortColumn column, CancellationToken cancellationToken)
    {
        var cacheKey = $"statistics_taxon_name_ranks_{column}";
        if (_cache.TryGetValue(cacheKey, out IReadOnlyDictionary<int, int>? cached))
            return cached!;

        IReadOnlyDictionary<int, int> ranks = await _repository.GetTaxonNameRanksAsync(column, cancellationToken);
        _cache.Set(cacheKey, ranks, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TaxonNameRanksCacheDuration,
            Size = ranks.Count * 32L + 256,
            Priority = CacheItemPriority.Low,
        });

        return ranks;
    }

    /// <summary>
    /// Periodebøttene er år * 100 + måned. Fasett-tallene teller uten brukerens eget
    /// periodevalg, så det legges på her.
    /// </summary>
    private static Dictionary<int, int> YearsFromPeriods(Dictionary<int, int> periods, PeriodDto? selected)
    {
        var years = new Dictionary<int, int>();

        foreach (var (bucket, count) in periods)
        {
            var year = bucket / 100;
            var month = bucket % 100;

            if (year < selected?.From || year > selected?.To
                || (selected?.Months is { Length: > 0 } months && !months.Contains(month)))
                continue;

            years[year] = years.GetValueOrDefault(year) + count;
        }

        return years;
    }

    private static IEnumerable<FacetBucketDto> SelectedOnly(
        IEnumerable<FacetCountsDto> dimensions, FacetDimension facet, int[]? selected)
    {
        var buckets = dimensions.Single(d => d.Key == facet.Key).Buckets;

        if (selected is { Length: > 0 })
            buckets = buckets.Where(b => selected.Contains(b.Id)).ToList();

        return buckets.OrderByDescending(b => b.Count).ThenBy(b => b.Id);
    }
}

using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services;
using Artskart3.Core.Application.Services.Implementations;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.Enums;
using Artskart3.Core.Domain.RepositoryInterfaces;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Moq;
using LiveCounts = (System.Collections.Generic.Dictionary<int, int>? Years, System.Collections.Generic.Dictionary<int, int>? SpeciesPerInstitution);

namespace Artskart3.Tests.Unit;

/// <summary>
/// Hvordan tellingene settes sammen til tabellene. Selve tellingene testes i
/// StatisticsEndpointTests.
/// </summary>
public class StatisticsServiceTests
{
    private readonly Mock<IFacetCountService> _facetCounts = new();
    private readonly Mock<IFacetCountCacheService> _facetCache = new();
    private readonly MemoryCache _memoryCache = new(new MemoryCacheOptions { SizeLimit = 1024 * 1024 });
    private readonly Mock<ISearchRepository> _repository = new();
    private readonly Mock<IFacetAggregationRunner> _runner = new();

    private readonly FacetQueryLimiter _limiter =
        new(Options.Create(new FacetCountOptions { MaxTotalConcurrency = 1 }));

    public StatisticsServiceTests()
    {
        _repository.Setup(r => r.ResolveFacetFilterAsync(It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IObservationFilter filter, CancellationToken _) => new ResolvedFacetFilter(filter));

        // Kjøreren gir jobben sin egen context. Her får den samme repository.
        _runner.Setup(r => r.RunOnOwnContextAsync(
                It.IsAny<Func<ISearchRepository, CancellationToken, Task<LiveCounts>>>(),
                It.IsAny<CancellationToken>()))
            .Returns((Func<ISearchRepository, CancellationToken, Task<LiveCounts>> query, CancellationToken token) =>
                query(_repository.Object, token));

        _repository.Setup(r => r.AggregateYearCountsAsync(It.IsAny<ResolvedFacetFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<int, int>());
        _repository.Setup(r => r.AggregateSpeciesPerInstitutionAsync(It.IsAny<ResolvedFacetFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<int, int>());
        _repository.Setup(r => r.GetSpeciesNamesAsync(It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<int, SpeciesNames>());
        _repository.Setup(r => r.GetSpeciesAlienCategoryIdsAsync(It.IsAny<int[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<int, int>());

        FacetCountsAre(taxonGroups: [], institutions: []);
        PeriodsAre(null);
        _facetCache.Setup(c => c.TryGetSpeciesCountsAsync(It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<SpeciesCategoryCount>?)null);
        _facetCache.Setup(c => c.TryGetSpeciesPerInstitutionAsync(It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Dictionary<int, int>?)null);
    }

    private StatisticsService Sut() =>
        new(_facetCounts.Object, _facetCache.Object, _repository.Object, _runner.Object, _limiter, _memoryCache);

    /// <summary>Periodebøttene bufferen svarer med, eller null når den ikke dekker filteret.</summary>
    private void PeriodsAre(Dictionary<int, int>? periods)
    {
        _facetCache.Setup(c => c.TryGetDimensionCountsAsync(
                FacetCountCacheDimensions.Period, It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(periods);
    }

    private void FacetCountsAre(Dictionary<int, int> taxonGroups, Dictionary<int, int> institutions)
    {
        _facetCounts.Setup(f => f.GetFacetCountsAsync(
                It.IsAny<IObservationFilter>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<IReadOnlyList<string>>(),
                It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FacetCountsResponseDto
            {
                Dimensions = [Dimension("taxonGroup", taxonGroups), Dimension("institution", institutions)],
                BoolFilters = [],
                Areas = [],
            });
    }

    private static FacetCountsDto Dimension(string key, Dictionary<int, int> counts) => new()
    {
        Key = key,
        Source = "cache",
        Buckets = counts.Select(c => new FacetBucketDto { Id = c.Key, Count = c.Value }).ToList(),
    };

    private void SpeciesCountsAre(params SpeciesCategoryCount[] rows)
    {
        _repository.Setup(r => r.AggregateSpeciesCountsAsync(It.IsAny<ResolvedFacetFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(rows);
    }

    // -----------------------------------------------------------------------
    // Oversikten
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetOverview_AsksForTaxonGroupAndInstitutionCountsOnly()
    {
        await Sut().GetOverviewAsync(new ObservationSearchFilterDto());

        _facetCounts.Verify(f => f.GetFacetCountsAsync(
            It.IsAny<IObservationFilter>(),
            It.Is<IReadOnlyList<string>>(keys => keys.SequenceEqual(new[] { "taxonGroup", "institution" })),
            It.Is<IReadOnlyList<string>>(keys => keys.Count == 0),
            false,
            false,
            It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task GetOverview_WithoutSelection_ReturnsEveryGroupAndProvider_MostRegistrationsFirst()
    {
        FacetCountsAre(
            taxonGroups: new() { [1] = 10, [2] = 30, [3] = 20 },
            institutions: new() { [7] = 5, [8] = 50 });

        var result = await Sut().GetOverviewAsync(new ObservationSearchFilterDto());

        result.TaxonGroups.Select(g => g.Id).Should().Equal(2, 3, 1);
        result.Institutions.Select(i => i.Id).Should().Equal(8, 7);
    }

    /// <summary>
    /// Fasett-tallene teller uten brukerens valg i samme gruppe, så de andre gruppene
    /// kommer med fra dem. Statistikken skal bare vise utvalget.
    /// </summary>
    [Fact]
    public async Task GetOverview_WithSelection_KeepsOnlyTheSelectedGroupsAndProviders()
    {
        FacetCountsAre(
            taxonGroups: new() { [1] = 10, [2] = 30, [3] = 20 },
            institutions: new() { [7] = 5, [8] = 50, [9] = 1 });

        var result = await Sut().GetOverviewAsync(
            new ObservationSearchFilterDto { TaxonGroupIds = [1, 3], OrganizationIds = [9] });

        result.TaxonGroups.Select(g => g.Id).Should().Equal(3, 1);
        result.Institutions.Select(i => i.Id).Should().Equal(9);
    }

    [Fact]
    public async Task GetOverview_AddsSpeciesCountPerProvider_ZeroWhenNone()
    {
        FacetCountsAre(taxonGroups: [], institutions: new() { [7] = 5, [8] = 50 });
        _repository.Setup(r => r.AggregateSpeciesPerInstitutionAsync(It.IsAny<ResolvedFacetFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<int, int> { [8] = 12 });

        var result = await Sut().GetOverviewAsync(new ObservationSearchFilterDto());

        result.Institutions.Select(i => (i.Id, i.Count, i.SpeciesCount)).Should().Equal((8, 50, 12), (7, 5, 0));
    }

    [Fact]
    public async Task GetOverview_WhenTheCacheDoesNotCoverTheFilter_CountsYearsNewestFirst()
    {
        _repository.Setup(r => r.AggregateYearCountsAsync(It.IsAny<ResolvedFacetFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<int, int> { [2019] = 4, [2024] = 1, [2021] = 9 });

        var result = await Sut().GetOverviewAsync(new ObservationSearchFilterDto());

        result.Years.Select(y => (y.Year, y.Count)).Should().Equal((2024, 1), (2021, 9), (2019, 4));
    }

    [Fact]
    public async Task GetOverview_CountsWhatTheCacheDoesNotCoverInOneJob()
    {
        await Sut().GetOverviewAsync(new ObservationSearchFilterDto());

        _runner.Verify(r => r.RunOnOwnContextAsync(
            It.IsAny<Func<ISearchRepository, CancellationToken, Task<LiveCounts>>>(),
            It.IsAny<CancellationToken>()), Times.Once);
        _repository.Verify(r => r.AggregateYearCountsAsync(It.IsAny<ResolvedFacetFilter>(), It.IsAny<CancellationToken>()));
        _repository.Verify(r => r.AggregateSpeciesPerInstitutionAsync(It.IsAny<ResolvedFacetFilter>(), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task GetOverview_WhenTheCacheCoversEverything_StartsNoOwnCount()
    {
        PeriodsAre(new Dictionary<int, int> { [202401] = 3 });
        _facetCache.Setup(c => c.TryGetSpeciesPerInstitutionAsync(It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<int, int>());

        await Sut().GetOverviewAsync(new ObservationSearchFilterDto());

        _runner.Verify(r => r.RunOnOwnContextAsync(
            It.IsAny<Func<ISearchRepository, CancellationToken, Task<LiveCounts>>>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetOverview_ReadsYearsFromTheCacheWhenItCoversTheFilter()
    {
        PeriodsAre(new Dictionary<int, int> { [202401] = 3, [202405] = 2, [202312] = 4 });

        var result = await Sut().GetOverviewAsync(new ObservationSearchFilterDto());

        result.Years.Select(y => (y.Year, y.Count)).Should().Equal((2024, 5), (2023, 4));
        _repository.Verify(r => r.AggregateYearCountsAsync(
            It.IsAny<ResolvedFacetFilter>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Bufferen teller uten brukerens eget periodevalg, som de andre fasett-tallene.
    /// </summary>
    [Fact]
    public async Task GetOverview_AppliesTheSelectedPeriodToTheCachedYears()
    {
        PeriodsAre(new Dictionary<int, int>
        {
            [202205] = 1, [202305] = 2, [202306] = 4, [202405] = 8, [202505] = 16,
        });

        var result = await Sut().GetOverviewAsync(
            new ObservationSearchFilterDto { Period = new PeriodDto { From = 2023, To = 2024, Months = [5] } });

        result.Years.Select(y => (y.Year, y.Count)).Should().Equal((2024, 8), (2023, 2));
    }

    // -----------------------------------------------------------------------
    // Artene
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetSpecies_SumsTheCategories_AndShowsTheMostCommonOne()
    {
        SpeciesCountsAre(
            new SpeciesCategoryCount(100, 5, 2),
            new SpeciesCategoryCount(100, null, 7),
            new SpeciesCategoryCount(100, 6, 3));

        var result = await Sut().GetSpeciesAsync(new ObservationSearchFilterDto(), 0, 50);

        var species = result.Species.Should().ContainSingle().Subject;
        species.Count.Should().Be(12);
        species.CategoryId.Should().BeNull();
    }

    [Fact]
    public async Task GetSpecies_OnATie_ShowsACategoryRatherThanNone()
    {
        SpeciesCountsAre(new SpeciesCategoryCount(100, null, 4), new SpeciesCategoryCount(100, 6, 4));

        var result = await Sut().GetSpeciesAsync(new ObservationSearchFilterDto(), 0, 50);

        result.Species.Single().CategoryId.Should().Be(6);
    }

    [Fact]
    public async Task GetSpecies_ReturnsThePage_MostRegistrationsFirst_WithTheTotal()
    {
        SpeciesCountsAre(
            new SpeciesCategoryCount(100, null, 1),
            new SpeciesCategoryCount(200, null, 9),
            new SpeciesCategoryCount(300, null, 5),
            new SpeciesCategoryCount(400, null, 5));

        var result = await Sut().GetSpeciesAsync(new ObservationSearchFilterDto(), 1, 2);

        result.Total.Should().Be(4);
        result.Species.Select(s => s.TaxonId).Should().Equal(300, 400);
    }

    [Fact]
    public async Task GetSpecies_LooksUpNamesForThePageOnly()
    {
        SpeciesCountsAre(new SpeciesCategoryCount(100, null, 1), new SpeciesCategoryCount(200, null, 9));
        _repository.Setup(r => r.GetSpeciesNamesAsync(It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<int, SpeciesNames> { [200] = new("Parus major", "Linnaeus, 1758", "kjøttmeis") });

        var result = await Sut().GetSpeciesAsync(new ObservationSearchFilterDto(), 0, 1);

        var species = result.Species.Should().ContainSingle().Subject;
        (species.ScientificName, species.Author, species.PopularName)
            .Should().Be(("Parus major", "Linnaeus, 1758", "kjøttmeis"));
        _repository.Verify(r => r.GetSpeciesNamesAsync(
            It.Is<IReadOnlyCollection<int>>(ids => ids.SequenceEqual(new[] { 200 })), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task GetOverview_ReadsSpeciesPerProviderFromTheCacheWhenItCoversTheFilter()
    {
        FacetCountsAre(taxonGroups: [], institutions: new() { [8] = 50 });
        _facetCache.Setup(c => c.TryGetSpeciesPerInstitutionAsync(It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<int, int> { [8] = 12 });

        var result = await Sut().GetOverviewAsync(new ObservationSearchFilterDto());

        result.Institutions.Single().SpeciesCount.Should().Be(12);
        _repository.Verify(r => r.AggregateSpeciesPerInstitutionAsync(
            It.IsAny<ResolvedFacetFilter>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetSpecies_ReadsFromTheCacheWhenItCoversTheFilter()
    {
        _facetCache.Setup(c => c.TryGetSpeciesCountsAsync(It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new SpeciesCategoryCount(100, 5, 3), new SpeciesCategoryCount(200, null, 9)]);
        _repository.Setup(r => r.GetSpeciesAlienCategoryIdsAsync(It.IsAny<int[]>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<int, int> { [100] = 7 });

        var result = await Sut().GetSpeciesAsync(new ObservationSearchFilterDto(), 0, 50);

        result.Species.Select(s => (s.TaxonId, s.Count, s.CategoryId, s.AlienSpeciesCategoryId))
            .Should().Equal((200, 9, null, null), (100, 3, 5, 7));
        _repository.Verify(r => r.ResolveFacetFilterAsync(
            It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()), Times.Never);
        _repository.Verify(r => r.AggregateSpeciesCountsAsync(
            It.IsAny<ResolvedFacetFilter>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetSpecies_CountsEachFilterOnceAndPagesFromMemory()
    {
        SpeciesCountsAre(new SpeciesCategoryCount(100, null, 1), new SpeciesCategoryCount(200, null, 9));

        await Sut().GetSpeciesAsync(new ObservationSearchFilterDto(), 0, 1);
        await Sut().GetSpeciesAsync(new ObservationSearchFilterDto(), 1, 1);
        await Sut().GetSpeciesAsync(new ObservationSearchFilterDto { TaxonGroupIds = [3] }, 0, 1);

        _repository.Verify(r => r.AggregateSpeciesCountsAsync(
            It.IsAny<ResolvedFacetFilter>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Theory]
    [InlineData(false, new[] { 400, 100, 200, 300 })]
    [InlineData(true, new[] { 100, 200, 400, 300 })]
    public async Task GetSpecies_ByCategory_FollowsTheGivenOrder_WithoutCategoryLast(bool descending, int[] expected)
    {
        SpeciesCountsAre(
            new SpeciesCategoryCount(100, 5, 8),
            new SpeciesCategoryCount(200, 5, 4),
            new SpeciesCategoryCount(300, null, 9),
            new SpeciesCategoryCount(400, 6, 1));
        var sort = new StatisticsSpeciesSort(StatisticsSpeciesSortColumn.Category, descending, [6, 5]);

        var result = await Sut().GetSpeciesAsync(new ObservationSearchFilterDto(), 0, 50, sort);

        result.Species.Select(s => s.TaxonId).Should().Equal(expected);
    }

    [Fact]
    public async Task GetSpecies_ByName_SortsTheWholeListBeforePaging()
    {
        SpeciesCountsAre(
            new SpeciesCategoryCount(100, null, 1),
            new SpeciesCategoryCount(200, null, 9),
            new SpeciesCategoryCount(300, null, 5));
        _repository.Setup(r => r.GetTaxonNameRanksAsync(StatisticsSpeciesSortColumn.PopularName, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<int, int> { [100] = 1, [300] = 2 });
        var sort = new StatisticsSpeciesSort(StatisticsSpeciesSortColumn.PopularName, Descending: false);

        var first = await Sut().GetSpeciesAsync(new ObservationSearchFilterDto(), 0, 2, sort);
        var second = await Sut().GetSpeciesAsync(new ObservationSearchFilterDto(), 2, 2, sort);

        first.Species.Select(s => s.TaxonId).Should().Equal(100, 300);
        second.Species.Select(s => s.TaxonId).Should().Equal(200);
        _repository.Verify(r => r.GetTaxonNameRanksAsync(
            It.IsAny<StatisticsSpeciesSortColumn>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetSpecies_ByCountAscending_ShowsTheFewestFirst()
    {
        SpeciesCountsAre(new SpeciesCategoryCount(100, null, 5), new SpeciesCategoryCount(200, null, 2));

        var result = await Sut().GetSpeciesAsync(
            new ObservationSearchFilterDto(), 0, 50, new StatisticsSpeciesSort(StatisticsSpeciesSortColumn.Count, Descending: false));

        result.Species.Select(s => s.TaxonId).Should().Equal(200, 100);
    }

    [Fact]
    public async Task GetSpecies_PastTheLastSpecies_ReturnsAnEmptyPage()
    {
        SpeciesCountsAre(new SpeciesCategoryCount(100, null, 1));

        var result = await Sut().GetSpeciesAsync(new ObservationSearchFilterDto(), 50, 50);

        result.Total.Should().Be(1);
        result.Species.Should().BeEmpty();
    }
}

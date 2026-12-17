using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services.Implementations;
using Artskart3.Core.Domain.BusinessModels;
using Artskart3.Core.Domain.Enums;
using Artskart3.Core.Domain.RepositoryInterfaces;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Moq;

namespace Artskart3.Tests.Unit;

public class SearchServiceTests
{
    private readonly Mock<ISearchRepository> _repositoryMock;
    private readonly SearchService _sut;

    public SearchServiceTests()
    {
        _repositoryMock = new Mock<ISearchRepository>();
        _sut = new SearchService(_repositoryMock.Object, new MemoryCache(new MemoryCacheOptions()));
    }

    // -----------------------------------------------------------------------
    // GetObservationsAsync
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetObservationsAsync_ClearsUnusableCoordinates()
    {
        var filter = new ObservationSearchFilterDto { PageNumber = 1, ResultsPerPage = 10 };
        var usable = new ObservationPointDto(59.9, 10.7, 262000, 6650000);
        _repositoryMock
            .Setup(r => r.GetObservationsAsync(filter))
            .ReturnsAsync(new List<ObservationDto>
            {
                new() { Id = 1, Point = usable },
                new() { Id = 2, Point = new ObservationPointDto(0, 0, 0, 0) },
                new() { Id = 3, Point = new ObservationPointDto(59.9, 10.7, 262000, -1) },
                new() { Id = 4 },
            });

        var result = await _sut.GetObservationsAsync(filter);

        result.Select(o => o.Point).Should().Equal(usable, null, null, null);
    }

    // -----------------------------------------------------------------------
    // GetSortedObservationsAsync
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetSortedObservationsAsync_SortsOncePerFilterAndColumn()
    {
        var ascending = new ObservationSortDto { Column = ObservationSortColumn.Locality };
        var descending = new ObservationSortDto { Column = ObservationSortColumn.Locality, Descending = true };
        _repositoryMock
            .Setup(r => r.GetSortedObservationIdsAsync(
                It.IsAny<ObservationSearchFilterDto>(), It.IsAny<ObservationSortDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([3, 1, 2]);
        _repositoryMock
            .Setup(r => r.GetObservationsPageAsync(
                It.IsAny<IReadOnlyList<int>>(), It.IsAny<ObservationSearchFilterDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        await _sut.GetSortedObservationsAsync(Page(1), ascending);
        await _sut.GetSortedObservationsAsync(Page(2), ascending);
        VerifySorted(Times.Once());

        await _sut.GetSortedObservationsAsync(Page(1), descending);
        await _sut.GetSortedObservationsAsync(Page(1, taxonGroupId: 3), ascending);
        VerifySorted(Times.Exactly(3));

        static ObservationListRequestDto Page(int number, int taxonGroupId = 1) =>
            new() { PageNumber = number, ResultsPerPage = 10, TaxonGroupIds = [taxonGroupId] };
    }

    [Fact]
    public async Task GetSortedObservationsAsync_WhenAskedTwiceAtOnce_SortsOnce()
    {
        var filter = new ObservationSearchFilterDto { PageNumber = 1, ResultsPerPage = 10 };
        var sort = new ObservationSortDto { Column = ObservationSortColumn.Locality };
        var sorted = new TaskCompletionSource<int[]?>();
        _repositoryMock
            .Setup(r => r.GetSortedObservationIdsAsync(filter, sort, It.IsAny<CancellationToken>()))
            .Returns(sorted.Task);
        _repositoryMock
            .Setup(r => r.GetObservationsPageAsync(It.IsAny<IReadOnlyList<int>>(), filter, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var requests = new[] { _sut.GetSortedObservationsAsync(filter, sort), _sut.GetSortedObservationsAsync(filter, sort) };
        sorted.SetResult([1]);
        await Task.WhenAll(requests);

        VerifySorted(Times.Once());
    }

    [Fact]
    public async Task GetSortedObservationsAsync_WithTooManyObservations_ReturnsNullAndRemembersIt()
    {
        var filter = new ObservationSearchFilterDto { PageNumber = 1, ResultsPerPage = 10 };
        var sort = new ObservationSortDto { Column = ObservationSortColumn.Locality };
        _repositoryMock
            .Setup(r => r.GetSortedObservationIdsAsync(filter, sort, It.IsAny<CancellationToken>()))
            .ReturnsAsync((int[]?)null);

        (await _sut.GetSortedObservationsAsync(filter, sort)).Should().BeNull();
        (await _sut.GetSortedObservationsAsync(filter, sort)).Should().BeNull();

        VerifySorted(Times.Once());
    }

    [Fact]
    public async Task GetSortedObservationsAsync_ByDate_UsesTheDateOrderedSearch()
    {
        var filter = new ObservationSearchFilterDto { PageNumber = 1, ResultsPerPage = 10 };
        _repositoryMock.Setup(r => r.GetObservationsAsync(filter, It.IsAny<CancellationToken>())).ReturnsAsync([new() { Id = 1 }]);
        _repositoryMock.Setup(r => r.GetOldestObservationsAsync(filter, It.IsAny<CancellationToken>())).ReturnsAsync([new() { Id = 2 }]);

        var newest = await _sut.GetSortedObservationsAsync(filter, new ObservationSortDto { Descending = true });
        var oldest = await _sut.GetSortedObservationsAsync(filter, new ObservationSortDto());

        newest!.Single().Id.Should().Be(1);
        oldest!.Single().Id.Should().Be(2);
        VerifySorted(Times.Never());
    }

    private void VerifySorted(Times times) =>
        _repositoryMock.Verify(r => r.GetSortedObservationIdsAsync(
            It.IsAny<ObservationSearchFilterDto>(), It.IsAny<ObservationSortDto>(), It.IsAny<CancellationToken>()), times);

    // -----------------------------------------------------------------------
    // GetObservationImagesAsync
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetObservationImagesAsync_ClearsOriginsThatAreNotWebUrls()
    {
        var filter = new ObservationSearchFilterDto { PageNumber = 1, ResultsPerPage = 10 };
        _repositoryMock
            .Setup(r => r.GetObservationImagesAsync(filter))
            .ReturnsAsync(new List<ObservationImageDto>
            {
                new() { ObservationId = 1, Image = new ObservationMediaDto { Id = 1, Origin = "https://example.org/a.jpg" } },
                new() { ObservationId = 1, Image = new ObservationMediaDto { Id = 2, Origin = "javascript:alert(1)" } },
                new() { ObservationId = 2, Image = new ObservationMediaDto { Id = 3, Origin = "https://user:secret@example.org/b.jpg" } },
                new() { ObservationId = 2, Image = new ObservationMediaDto { Id = 4, Origin = null } },
            });

        var result = await _sut.GetObservationImagesAsync(filter);

        result.Select(i => i.Image.Origin).Should().Equal("https://example.org/a.jpg", null, null, null);
    }

    [Fact]
    public async Task GetObservationImagesAsync_ClearsUnusableCoordinates()
    {
        var filter = new ObservationSearchFilterDto { PageNumber = 1, ResultsPerPage = 10 };
        var usable = new ObservationPointDto(59.9, 10.7, 262000, 6650000);
        _repositoryMock
            .Setup(r => r.GetObservationImagesAsync(filter))
            .ReturnsAsync(new List<ObservationImageDto>
            {
                new() { ObservationId = 1, Point = usable },
                new() { ObservationId = 2, Point = new ObservationPointDto(0, 0, 0, 0) },
                new() { ObservationId = 3, Point = new ObservationPointDto(59.9, 10.7, 262000, -1) },
            });

        var result = await _sut.GetObservationImagesAsync(filter);

        result.Select(i => i.Point).Should().Equal(usable, null, null);
    }

    [Fact]
    public async Task GetObservationImagesAsync_WithoutImagesFilter_ReturnsEmptyWithoutQuerying()
    {
        var filter = new ObservationSearchFilterDto { PageNumber = 1, ResultsPerPage = 10, WithImages = false };

        var result = await _sut.GetObservationImagesAsync(filter);

        result.Should().BeEmpty();
        _repositoryMock.Verify(r => r.GetObservationImagesAsync(It.IsAny<ObservationSearchFilterDto>()), Times.Never);
    }

    // -----------------------------------------------------------------------
    // GetTaxonsAsync
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetTaxonsAsync_ReturnsResultFromRepository()
    {
        var expected = new List<TaxonDto>
        {
            new() { Id = 1, ValidScientificName = "Parus major" },
            new() { Id = 2, ValidScientificName = "Passer domesticus" }
        };
        _repositoryMock
            .Setup(r => r.GetTaxonsAsync("parus", 20))
            .ReturnsAsync(expected);

        var result = await _sut.GetTaxonsAsync("parus", 20);

        result.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public async Task GetTaxonsAsync_PassesNameAndMaxCountToRepository()
    {
        _repositoryMock
            .Setup(r => r.GetTaxonsAsync(It.IsAny<string>(), It.IsAny<int>()))
            .ReturnsAsync(Enumerable.Empty<TaxonDto>());

        await _sut.GetTaxonsAsync("canis", 5);

        _repositoryMock.Verify(r => r.GetTaxonsAsync("canis", 5), Times.Once);
    }

    [Fact]
    public async Task GetTaxonsAsync_WhenRepositoryReturnsEmpty_ReturnsEmpty()
    {
        _repositoryMock
            .Setup(r => r.GetTaxonsAsync(It.IsAny<string>(), It.IsAny<int>()))
            .ReturnsAsync(Enumerable.Empty<TaxonDto>());

        var result = await _sut.GetTaxonsAsync("nomatch", 20);

        result.Should().BeEmpty();
    }

    // -----------------------------------------------------------------------
    // GetLocationsAsync
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetLocationsAsync_ReturnsListFromRepository()
    {
        var expected = new List<LocationModel>
        {
            new() { Id = 1, Latitude = 59.9, Longitude = 10.7, ObservationCount = 3 }
        };
        _repositoryMock
            .Setup(r => r.GetLocationsAsync(It.IsAny<LocationSearchFilterDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var result = await _sut.GetLocationsAsync(new LocationSearchFilterDto());

        result.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public async Task GetLocationsAsync_WithNullFilter_UsesDefaults()
    {
        _repositoryMock
            .Setup(r => r.GetLocationsAsync(It.IsAny<LocationSearchFilterDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LocationModel>());

        var result = await _sut.GetLocationsAsync(null);

        result.Should().NotBeNull().And.BeEmpty();
        _repositoryMock.Verify(r => r.GetLocationsAsync(It.IsNotNull<LocationSearchFilterDto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetLocationsAsync_WhenRepositoryThrows_PropagatesException()
    {
        _repositoryMock
            .Setup(r => r.GetLocationsAsync(It.IsAny<LocationSearchFilterDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("DB down"));

        var act = () => _sut.GetLocationsAsync(new LocationSearchFilterDto());

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("DB down");
    }

    [Fact]
    public async Task GetLocationsAsync_WithLargeDataSet_100000Items_ReturnsAllItems()
    {
        var largeDataSet = Enumerable.Range(1, 100000)
            .Select(i => new LocationModel
            {
                Id = i,
                Latitude = 59.9 + (i * 0.0001),
                Longitude = 10.7 + (i * 0.0001),
                ObservationCount = i % 10 + 1
            })
            .ToList();

        _repositoryMock
            .Setup(r => r.GetLocationsAsync(It.IsAny<LocationSearchFilterDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(largeDataSet);

        var result = await _sut.GetLocationsAsync(new LocationSearchFilterDto());

        result.Should().HaveCount(100000);
        result.Should().BeEquivalentTo(largeDataSet);
    }

    // -----------------------------------------------------------------------
    // GetAreaCountsAsync
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetAreaCountsAsync_WithoutFilters_DerivesCountsFromCachedMarkers()
    {
        var markers = new List<AreaMarkerDto>
        {
            new() { Id = 1, DocumentId = "03", Fid = "03", Name = "Oslo", AreaTypeId = 2, ParentFid = "", ObservationCount = 100, WktsPolygon = null, Centroid = null },
            new() { Id = 2, DocumentId = "11", Fid = "11", Name = "Vestland", AreaTypeId = 2, ParentFid = "", ObservationCount = 200, WktsPolygon = null, Centroid = null },
        };
        _repositoryMock
            .Setup(r => r.GetAreaMarkersAsync(1, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(markers);

        var result = await _sut.GetAreaCountsAsync(1);

        result.Counts.Should().HaveCount(2);
        result.Counts.Should().Contain(c => c.Fid == "03" && c.ObservationCount == 100);
        result.Counts.Should().Contain(c => c.Fid == "11" && c.ObservationCount == 200);
        result.Etag.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task GetAreaCountsAsync_WithoutFilters_CachesResultOnSecondCall()
    {
        var markers = new List<AreaMarkerDto>
        {
            new() { Id = 1, DocumentId = "03", Fid = "03", Name = "Oslo", AreaTypeId = 2, ParentFid = "", ObservationCount = 100, WktsPolygon = null, Centroid = null },
        };
        _repositoryMock
            .Setup(r => r.GetAreaMarkersAsync(1, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(markers);

        var first = await _sut.GetAreaCountsAsync(1);
        var second = await _sut.GetAreaCountsAsync(1);

        first.Etag.Should().Be(second.Etag);
        // Markør-repository kalles kun én gang (cachet av GetAreaMarkersAsync)
        _repositoryMock.Verify(r => r.GetAreaMarkersAsync(1, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetAreaCountsAsync_WithFilters_DelegatesToRepository()
    {
        var filter = new LocationSearchFilterDto { TaxonGroupIds = [1] };
        var counts = new List<AreaCountDto>
        {
            new() { Fid = "03", ObservationCount = 50 },
        };
        _repositoryMock
            .Setup(r => r.GetAreaCountsAsync(1, filter, It.IsAny<CancellationToken>()))
            .ReturnsAsync(counts);

        var result = await _sut.GetAreaCountsAsync(1, filter);

        result.Counts.Should().HaveCount(1);
        result.Counts[0].Fid.Should().Be("03");
        _repositoryMock.Verify(r => r.GetAreaCountsAsync(1, filter, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetAreaCountsAsync_WithSameFilter_ReturnsCachedResult()
    {
        var filter = new LocationSearchFilterDto { TaxonGroupIds = [1] };
        var counts = new List<AreaCountDto>
        {
            new() { Fid = "03", ObservationCount = 50 },
        };
        _repositoryMock
            .Setup(r => r.GetAreaCountsAsync(1, It.IsAny<LocationSearchFilterDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(counts);

        var first = await _sut.GetAreaCountsAsync(1, filter);
        var second = await _sut.GetAreaCountsAsync(1, filter);

        first.Etag.Should().Be(second.Etag);
        // Repository kalles kun én gang — andre kall er cachet
        _repositoryMock.Verify(r => r.GetAreaCountsAsync(1, It.IsAny<LocationSearchFilterDto>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}

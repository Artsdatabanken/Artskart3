using Artskart3.Api.Controllers;
using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Constants;
using Artskart3.Core.Domain.Enums;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace Artskart3.Tests.Unit;

public class SearchControllerObservationTests
{
    private readonly Mock<ISearchService> _serviceMock = new();
    private readonly Mock<ISpeciesService> _speciesServiceMock = new();
    private readonly Mock<IFacetCountService> _facetCountServiceMock = new();
    private readonly Mock<ILogger<SearchController>> _loggerMock = new();

    // -----------------------------------------------------------------------
    // GetObservations – non-paginated
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetObservations_WithNullFilter_ReturnsOk()
    {
        var sut = CreateSut();
        _serviceMock
            .Setup(s => s.GetObservationsAsync(It.IsAny<ObservationSearchFilterDto>()))
            .ReturnsAsync(new List<ObservationDto>());

        var result = await sut.GetObservations(null);

        result.Result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task GetObservations_WithoutPagination_ReturnsOkWithResults()
    {
        var sut = CreateSut();
        var observations = new List<ObservationDto>
        {
            new ObservationDto { Id = 1, ScientificName = "Parus major" },
            new ObservationDto { Id = 2, ScientificName = "Passer domesticus" }
        };
        _serviceMock
            .Setup(s => s.GetObservationsAsync(It.IsAny<ObservationSearchFilterDto>()))
            .ReturnsAsync(observations);

        var result = await sut.GetObservations(new ObservationListRequestDto());

        result.Result.Should().BeOfType<OkObjectResult>()
            .Which.Value.Should().BeAssignableTo<IEnumerable<ObservationDto>>();
    }

    [Fact]
    public async Task GetObservations_WithoutPagination_CallsServiceOnce()
    {
        var sut = CreateSut();
        _serviceMock
            .Setup(s => s.GetObservationsAsync(It.IsAny<ObservationSearchFilterDto>()))
            .ReturnsAsync(new List<ObservationDto>());

        await sut.GetObservations(new ObservationListRequestDto());

        _serviceMock.Verify(s => s.GetObservationsAsync(It.IsAny<ObservationSearchFilterDto>()), Times.Once);
    }

    // -----------------------------------------------------------------------
    // GetObservations – paginated validation
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-99)]
    public async Task GetObservations_WithPaginationAndInvalidPageNumber_ReturnsBadRequest(int pageNumber)
    {
        var sut = CreateSut();
        var filter = new ObservationListRequestDto { PageNumber = pageNumber, ResultsPerPage = 10 };

        var result = await sut.GetObservations(filter);

        result.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10001)]
    public async Task GetObservations_WithPaginationAndInvalidResultsPerPage_ReturnsBadRequest(int resultsPerPage)
    {
        var sut = CreateSut();
        var filter = new ObservationListRequestDto { PageNumber = 1, ResultsPerPage = resultsPerPage };

        var result = await sut.GetObservations(filter);

        result.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    // Offsettet er minnebruk, ikke en SQL-OFFSET: det forgrenede søket leser
    // skip + take rader per gren inn i prosessen. Uten grensen kan ett kall be om
    // side 100 000 à 10 000 og dra hele fylket inn i minnet.
    [Theory]
    [InlineData(100000, 10000)]
    [InlineData(12, 10000)]        // 110 000, altså ett hakk over taket
    [InlineData(10002, 10)]
    [InlineData(int.MaxValue, 10)] // må ikke renne over i (side - 1) * perSide
    public async Task GetObservations_WithPaginationPastMaxSkip_ReturnsBadRequest(int pageNumber, int resultsPerPage)
    {
        var sut = CreateSut();
        var filter = new ObservationListRequestDto { PageNumber = pageNumber, ResultsPerPage = resultsPerPage };

        var result = await sut.GetObservations(filter);

        result.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task GetObservations_WithPaginationAtMaxSkip_IsAccepted()
    {
        var sut = CreateSut();
        _serviceMock
            .Setup(s => s.GetObservationsAsync(It.IsAny<ObservationSearchFilterDto>()))
            .ReturnsAsync(new List<ObservationDto>());

        // (11 - 1) * 10 000 = 100 000, altså nøyaktig taket.
        var filter = new ObservationListRequestDto { PageNumber = 11, ResultsPerPage = 10000 };

        var result = await sut.GetObservations(filter);

        result.Result.Should().NotBeOfType<BadRequestObjectResult>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(256)]
    [InlineData(-1)]
    public async Task GetObservations_WithRegistrationStatusIdOutOfRange_ReturnsBadRequest(int status)
    {
        var sut = CreateSut();
        var filter = new ObservationListRequestDto { RegistrationStatusId = status };

        var result = await sut.GetObservations(filter);

        result.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task GetObservations_WithValidPagination_ReturnsPagedResult()
    {
        var sut = CreateSut();
        _serviceMock
            .Setup(s => s.GetObservationsAsync(It.IsAny<ObservationSearchFilterDto>()))
            .ReturnsAsync(new List<ObservationDto>());

        var filter = new ObservationListRequestDto { PageNumber = 1, ResultsPerPage = 10 };
        var result = await sut.GetObservations(filter);

        var pagedResult = result.Result.Should().BeOfType<OkObjectResult>().Subject
            .Value.Should().BeOfType<PagedObservationResponseDto>().Subject;
        pagedResult.PageNumber.Should().Be(1);
        pagedResult.ResultsPerPage.Should().Be(10);
    }

    [Fact]
    public async Task GetObservations_WithValidPagination_PageNumberAndResultsPerPageMatchFilter()
    {
        var sut = CreateSut();
        _serviceMock
            .Setup(s => s.GetObservationsAsync(It.IsAny<ObservationSearchFilterDto>()))
            .ReturnsAsync(new List<ObservationDto>());

        var filter = new ObservationListRequestDto { PageNumber = 3, ResultsPerPage = 25 };
        var result = await sut.GetObservations(filter);

        var pagedResult = result.Result.Should().BeOfType<OkObjectResult>().Subject
            .Value.Should().BeOfType<PagedObservationResponseDto>().Subject;
        pagedResult.PageNumber.Should().Be(3);
        pagedResult.ResultsPerPage.Should().Be(25);
    }

    // -----------------------------------------------------------------------
    // GetObservations – paginated data correctness
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetObservations_WithPagination_Page1ReturnsFirstItems()
    {
        var sut = CreateSut();
        // Simulerer at repositoriet returnerer et lookahead-vindu fra rad 1 (side 1, allerede offset i SQL)
        var lookaheadWindow = CreateObservationsFromOffset(1, 40);
        _serviceMock
            .Setup(s => s.GetObservationsAsync(It.IsAny<ObservationSearchFilterDto>()))
            .ReturnsAsync(lookaheadWindow);

        var filter = new ObservationListRequestDto { PageNumber = 1, ResultsPerPage = 10 };
        var result = await sut.GetObservations(filter);

        var pagedResult = result.Result.Should().BeOfType<OkObjectResult>().Subject
            .Value.Should().BeOfType<PagedObservationResponseDto>().Subject;
        pagedResult.Items.Should().HaveCount(10);
        pagedResult.Items.First().Id.Should().Be(1);
        pagedResult.Items.Last().Id.Should().Be(10);
    }

    [Fact]
    public async Task GetObservations_WithPagination_Page2ReturnsNextItems()
    {
        var sut = CreateSut();
        // Simulerer at repositoriet allerede har gjort Skip(10) i SQL og returnerer fra rad 11
        var lookaheadWindow = CreateObservationsFromOffset(11, 40);
        _serviceMock
            .Setup(s => s.GetObservationsAsync(It.IsAny<ObservationSearchFilterDto>()))
            .ReturnsAsync(lookaheadWindow);

        var filter = new ObservationListRequestDto { PageNumber = 2, ResultsPerPage = 10 };
        var result = await sut.GetObservations(filter);

        var pagedResult = result.Result.Should().BeOfType<OkObjectResult>().Subject
            .Value.Should().BeOfType<PagedObservationResponseDto>().Subject;
        pagedResult.Items.Should().HaveCount(10);
        pagedResult.Items.First().Id.Should().Be(11);
        pagedResult.Items.Last().Id.Should().Be(20);
    }

    [Fact]
    public async Task GetObservations_WithPagination_LastPageReturnsRemainingItems()
    {
        var sut = CreateSut();
        // Simulerer at repositoriet returnerer de siste 5 radene (rad 21-25) for side 3
        var lookaheadWindow = CreateObservationsFromOffset(21, 5);
        _serviceMock
            .Setup(s => s.GetObservationsAsync(It.IsAny<ObservationSearchFilterDto>()))
            .ReturnsAsync(lookaheadWindow);

        var filter = new ObservationListRequestDto { PageNumber = 3, ResultsPerPage = 10 };
        var result = await sut.GetObservations(filter);

        var pagedResult = result.Result.Should().BeOfType<OkObjectResult>().Subject
            .Value.Should().BeOfType<PagedObservationResponseDto>().Subject;
        pagedResult.Items.Should().HaveCount(5);
        pagedResult.Items.First().Id.Should().Be(21);
    }

    [Theory]
    [InlineData(10, 10, 0)]  // 10 items, 10/page → 1 side, lookahead = 0
    [InlineData(25, 10, 2)]  // 25 items, 10/page → 3 sider, lookahead = 2
    [InlineData(20, 10, 1)]  // 20 items, 10/page → 2 sider, lookahead = 1
    [InlineData(1, 10, 0)]   // 1 item, 10/page → 1 side, lookahead = 0
    public async Task GetObservations_WithPagination_CalculatesCorrectLookaheadCount(
        int totalItems, int resultsPerPage, int expectedLookahead)
    {
        var sut = CreateSut();
        var allItems = CreateObservations(totalItems);
        _serviceMock
            .Setup(s => s.GetObservationsAsync(It.IsAny<ObservationSearchFilterDto>()))
            .ReturnsAsync(allItems);

        var filter = new ObservationListRequestDto { PageNumber = 1, ResultsPerPage = resultsPerPage };
        var result = await sut.GetObservations(filter);

        var pagedResult = result.Result.Should().BeOfType<OkObjectResult>().Subject
            .Value.Should().BeOfType<PagedObservationResponseDto>().Subject;
        pagedResult.LookaheadCount.Should().Be(expectedLookahead);
    }

    [Theory]
    [InlineData(40, 10, true)]   // nøyaktig fullt vindu (10 * 4) → kan finnes flere sider
    [InlineData(39, 10, false)]  // ett under → alle resultater hentet, ingen flere sider
    [InlineData(0, 10, false)]   // tomt resultat → ingen flere sider
    [InlineData(100, 25, true)]  // 25 * 4 = 100, fullt vindu → kan finnes flere sider
    [InlineData(99, 25, false)]  // ett under → ingen flere sider
    public async Task GetObservations_WithPagination_CalculatesCorrectHasMorePages(
        int totalItems, int resultsPerPage, bool expectedHasMore)
    {
        var sut = CreateSut();
        var allItems = CreateObservations(totalItems);
        _serviceMock
            .Setup(s => s.GetObservationsAsync(It.IsAny<ObservationSearchFilterDto>()))
            .ReturnsAsync(allItems);

        var filter = new ObservationListRequestDto { PageNumber = 1, ResultsPerPage = resultsPerPage };
        var result = await sut.GetObservations(filter);

        var pagedResult = result.Result.Should().BeOfType<OkObjectResult>().Subject
            .Value.Should().BeOfType<PagedObservationResponseDto>().Subject;
        pagedResult.HasMorePages.Should().Be(expectedHasMore);
    }

    // -----------------------------------------------------------------------
    // GetObservations – sortert
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetObservations_WithSort_ReturnsTheSortedPage()
    {
        var sut = CreateSut();
        var filter = SortedBy(ObservationSortColumn.Locality);
        _serviceMock
            .Setup(s => s.GetSortedObservationsAsync(filter, filter.Sort!, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateObservations(25));

        var page = PageOf(await sut.GetObservations(filter));

        page.Items.Should().HaveCount(10);
        page.LookaheadCount.Should().Be(2);
        page.SortLimitExceeded.Should().BeFalse();
        _serviceMock.Verify(
            s => s.GetObservationsAsync(It.IsAny<ObservationSearchFilterDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetObservations_WithTooManyToSort_ReturnsTheNewestAndSaysSo()
    {
        var sut = CreateSut();
        var filter = SortedBy(ObservationSortColumn.Locality);
        _serviceMock
            .Setup(s => s.GetSortedObservationsAsync(filter, filter.Sort!, It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<ObservationDto>?)null);
        _serviceMock
            .Setup(s => s.GetObservationsAsync(filter, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateObservations(3));

        var page = PageOf(await sut.GetObservations(filter));

        page.Items.Should().HaveCount(3);
        page.SortLimitExceeded.Should().BeTrue();
    }

    [Theory]
    [InlineData((ObservationSortColumn)999, null)]
    [InlineData(ObservationSortColumn.Category, null)]
    [InlineData(ObservationSortColumn.Category, SearchConstants.MaxFilterArraySize + 1)]
    public async Task GetObservations_WithInvalidSort_ReturnsBadRequest(ObservationSortColumn column, int? valueCount)
    {
        var sut = CreateSut();
        var filter = SortedBy(column);
        filter.Sort!.ValueOrder = valueCount is { } count ? Enumerable.Range(1, count).ToArray() : null;

        var result = await sut.GetObservations(filter);

        result.Result.Should().BeOfType<BadRequestObjectResult>();
        _serviceMock.VerifyNoOtherCalls();
    }

    private static ObservationListRequestDto SortedBy(ObservationSortColumn column) =>
        new() { PageNumber = 1, ResultsPerPage = 10, Sort = new ObservationSortDto { Column = column } };

    private static PagedObservationResponseDto PageOf(ActionResult<PagedObservationResponseDto> result) =>
        result.Result.Should().BeOfType<OkObjectResult>().Subject
            .Value.Should().BeOfType<PagedObservationResponseDto>().Subject;

    // -----------------------------------------------------------------------
    // GetObservationImages
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetObservationImages_WithoutPagination_ReturnsBadRequest()
    {
        var sut = CreateSut();

        var result = await sut.GetObservationImages(new ObservationSearchFilterDto());

        result.Result.Should().BeOfType<BadRequestObjectResult>();
        _serviceMock.Verify(s => s.GetObservationImagesAsync(It.IsAny<ObservationSearchFilterDto>()), Times.Never);
    }

    [Fact]
    public async Task GetObservationImages_WithPageNumberZero_ReturnsBadRequest()
    {
        var sut = CreateSut();

        var result = await sut.GetObservationImages(new ObservationSearchFilterDto { PageNumber = 0, ResultsPerPage = 10 });

        result.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Theory]
    [InlineData(7, 2, 2, 3, false)]  // 7 bilder i et vindu på 8 → 3 sider til, ingen flere
    [InlineData(8, 2, 2, 3, true)]   // fullt vindu (2 * 4) → kan finnes flere sider
    [InlineData(1, 2, 1, 0, false)]  // færre enn én side
    [InlineData(0, 2, 0, 0, false)]  // tomt resultat
    public async Task GetObservationImages_WithPagination_ReturnsFirstPageAndLookahead(
        int totalItems, int resultsPerPage, int expectedItems, int expectedLookahead, bool expectedHasMore)
    {
        var sut = CreateSut();
        _serviceMock
            .Setup(s => s.GetObservationImagesAsync(It.IsAny<ObservationSearchFilterDto>()))
            .ReturnsAsync(Enumerable.Range(1, totalItems)
                .Select(i => new ObservationImageDto { ObservationId = i, Image = new ObservationMediaDto { Id = i } })
                .ToList());

        var result = await sut.GetObservationImages(new ObservationSearchFilterDto { PageNumber = 3, ResultsPerPage = resultsPerPage });

        var pagedResult = result.Result.Should().BeOfType<OkObjectResult>().Subject
            .Value.Should().BeOfType<PagedObservationImageResponseDto>().Subject;
        pagedResult.Items!.Select(i => i.Image.Id).Should().Equal(Enumerable.Range(1, expectedItems));
        pagedResult.PageNumber.Should().Be(3);
        pagedResult.ResultsPerPage.Should().Be(resultsPerPage);
        pagedResult.LookaheadCount.Should().Be(expectedLookahead);
        pagedResult.HasMorePages.Should().Be(expectedHasMore);
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private SearchController CreateSut() => new(_serviceMock.Object, _speciesServiceMock.Object, _facetCountServiceMock.Object, _loggerMock.Object, Options.Create(new PaginationOptions()), new StubCustomAreaService());

    private static List<ObservationDto> CreateObservations(int count) =>
        CreateObservationsFromOffset(1, count);

    private static List<ObservationDto> CreateObservationsFromOffset(int startId, int count) =>
        Enumerable.Range(startId, count)
            .Select(i => new ObservationDto { Id = i, ScientificName = $"Species {i}" })
            .ToList();
}

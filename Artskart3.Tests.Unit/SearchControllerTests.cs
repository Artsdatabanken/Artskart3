using Artskart3.Api.Controllers;
using Artskart3.Core.Application.Configuration;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Constants;
using Artskart3.Core.Domain.BusinessModels;
using Artskart3.Core.Domain.Enums;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace Artskart3.Tests.Unit;

public class SearchControllerTests
{
    private readonly Mock<ISearchService> _serviceMock;
    private readonly Mock<ISpeciesService> _speciesServiceMock;
    private readonly Mock<IFacetCountService> _facetCountServiceMock;
    private readonly Mock<ILogger<SearchController>> _loggerMock;
    private readonly SearchController _sut;

    public SearchControllerTests()
    {
        _serviceMock = new Mock<ISearchService>();
        _speciesServiceMock = new Mock<ISpeciesService>();
        _facetCountServiceMock = new Mock<IFacetCountService>();
        _loggerMock = new Mock<ILogger<SearchController>>();
        _sut = new SearchController(_serviceMock.Object, _speciesServiceMock.Object, _facetCountServiceMock.Object, _loggerMock.Object, Options.Create(new PaginationOptions()), new StubCustomAreaService());

        var services = new ServiceCollection();
        services.AddMvcCore();
        services.AddLogging();
        var httpContext = new DefaultHttpContext
        {
            RequestServices = services.BuildServiceProvider(),
            Response = { Body = new MemoryStream() }
        };
        _sut.ControllerContext = new ControllerContext { HttpContext = httpContext };
    }

    // -----------------------------------------------------------------------
    // SearchTaxons
    // -----------------------------------------------------------------------

    [Fact]
    public async Task SearchTaxons_WithEmptyName_ReturnsBadRequest()
    {
        var result = await _sut.SearchTaxons("   ");

        result.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task SearchTaxons_WithNullName_ReturnsBadRequest()
    {
        var result = await _sut.SearchTaxons(null!);

        result.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    [InlineData(-5)]
    public async Task SearchTaxons_WithInvalidMaxCount_ReturnsBadRequest(int maxCount)
    {
        var result = await _sut.SearchTaxons("parus", maxCount);

        result.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task SearchTaxons_WithValidRequest_ReturnsOkWithTaxons()
    {
        var taxons = new List<TaxonDto> { new() { Id = 1, ValidScientificName = "Parus major" } };
        _serviceMock.Setup(s => s.GetTaxonsAsync("parus", 20)).ReturnsAsync(taxons);

        var result = await _sut.SearchTaxons("parus", 20);

        result.Result.Should().BeOfType<OkObjectResult>()
            .Which.Value.Should().BeEquivalentTo(taxons);
    }

    [Fact]
    public async Task SearchTaxons_WhenServiceThrowsApplicationException_Throws()
    {
        _serviceMock
            .Setup(s => s.GetTaxonsAsync(It.IsAny<string>(), It.IsAny<int>()))
            .ThrowsAsync(new ApplicationException("Service unavailable"));

        var act = () => _sut.SearchTaxons("parus");

        await act.Should().ThrowAsync<ApplicationException>();
    }

    [Fact]
    public async Task SearchTaxons_WhenServiceThrowsUnexpectedException_Throws()
    {
        _serviceMock
            .Setup(s => s.GetTaxonsAsync(It.IsAny<string>(), It.IsAny<int>()))
            .ThrowsAsync(new InvalidOperationException("Unexpected"));

        var act = () => _sut.SearchTaxons("parus");

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    // -----------------------------------------------------------------------
    // GetObservationLocations
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(SearchConstants.MaxLocationResults + 1)]
    [InlineData(-1)]
    public async Task GetObservationLocations_WithInvalidMaxResults_Returns400(int maxResults)
    {
        var filter = new LocationSearchFilterDto { MaxResults = maxResults };
        _sut.HttpContext.Response.Body = new MemoryStream();

        await _sut.GetObservationLocations(filter);

        _sut.HttpContext.Response.StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task GetObservationLocations_WhenPrecisionFromExceedsPrecisionTo_Returns400()
    {
        var filter = new LocationSearchFilterDto
        {
            CoordinatePrecision = new CoordinatePrecisionDto { From = 500, To = 100 }
        };
        _sut.HttpContext.Response.Body = new MemoryStream();

        await _sut.GetObservationLocations(filter);

        _sut.HttpContext.Response.StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task GetObservationLocations_WithValidFilter_WritesJsonToResponseBody()
    {
        var locations = new List<LocationModel>
        {
            new() { Id = 1, Latitude = 59.9, Longitude = 10.7, ObservationCount = 3 },
            new() { Id = 2, Latitude = 60.1, Longitude = 10.8, ObservationCount = 1, RegistrationStatus = RegistrationStatus.Absent }
        };
        _serviceMock
            .Setup(s => s.GetLocationsAsync(It.IsAny<LocationSearchFilterDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(locations);
        _sut.HttpContext.Response.Body = new MemoryStream();

        await _sut.GetObservationLocations(new LocationSearchFilterDto());

        _sut.HttpContext.Response.ContentType.Should().Be("application/json");
        _sut.HttpContext.Response.Body.Position = 0;
        var body = await new StreamReader(_sut.HttpContext.Response.Body).ReadToEndAsync();
        body.Should().Contain("\"locations\"");
        body.Should().Contain("\"epsg\"");
        body.Should().Contain("[1,10.7,59.9,3,1]").And.Contain("[2,10.8,60.1,1,2]");
    }

    [Fact]
    public async Task GetObservationLocations_WithNullFilter_UsesDefaultsAndSucceeds()
    {
        _serviceMock
            .Setup(s => s.GetLocationsAsync(It.IsAny<LocationSearchFilterDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<LocationModel>());
        _sut.HttpContext.Response.Body = new MemoryStream();

        await _sut.GetObservationLocations(null);

        _sut.HttpContext.Response.ContentType.Should().Be("application/json");
        _serviceMock.Verify(s => s.GetLocationsAsync(It.IsNotNull<LocationSearchFilterDto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetObservationLocations_WhenServiceThrowsApplicationException_Throws()
    {
        _serviceMock
            .Setup(s => s.GetLocationsAsync(It.IsAny<LocationSearchFilterDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ApplicationException("DB error"));
        _sut.HttpContext.Response.Body = new MemoryStream();

        var act = () => _sut.GetObservationLocations(new LocationSearchFilterDto());

        await act.Should().ThrowAsync<ApplicationException>();
    }

    [Fact]
    public async Task GetObservationLocations_WhenServiceThrowsUnexpectedException_Throws()
    {
        _serviceMock
            .Setup(s => s.GetLocationsAsync(It.IsAny<LocationSearchFilterDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("Unexpected"));
        _sut.HttpContext.Response.Body = new MemoryStream();

        var act = () => _sut.GetObservationLocations(new LocationSearchFilterDto());

        await act.Should().ThrowAsync<Exception>();
    }

        // -----------------------------------------------------------------------
    // GetObservationListInfo
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetObservationListInfo_WithValidRequest_ReturnsObservations()
    {
        var observations = new List<ObservationListInfoDto>
        {
            new() { Id = 1, DisplayName = "Species A" },
            new() { Id = 2, DisplayName = "Species B" }
        };
        var request = new ObservationListInfoRequestDto
        {
            Ids = [123, 456],
            Filter = new ObservationSearchFilterDto()
        };
        _serviceMock
            .Setup(s => s.GetObservationListInfo(request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(observations);

        var result = await _sut.GetObservationListInfo(request);

        var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        var resultList = okResult.Value as IEnumerable<ObservationListInfoDto>;
        resultList.Should().BeEquivalentTo(observations);
        _serviceMock.Verify(s => s.GetObservationListInfo(request, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetObservationListInfo_WithNullFilter_UsesDefaultFilter()
    {
        var observations = new List<ObservationListInfoDto>
        {
            new() { Id = 1, DisplayName = "Species A" }
        };
        var request = new ObservationListInfoRequestDto
        {
            Ids = [123],
            Filter = null
        };
        _serviceMock
            .Setup(s => s.GetObservationListInfo(It.IsAny<ObservationListInfoRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(observations);

        var result = await _sut.GetObservationListInfo(request);

        var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        var resultList = okResult.Value as IEnumerable<ObservationListInfoDto>;
        resultList.Should().BeEquivalentTo(observations);
        _serviceMock.Verify(s => s.GetObservationListInfo(
            It.Is<ObservationListInfoRequestDto>(r => r.Ids.SequenceEqual(new List<int> { 123 }.AsReadOnly())),
            It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task GetObservationListInfo_WhenServiceThrows_Throws()
    {
        var request = new ObservationListInfoRequestDto { Ids = [123] };
        _serviceMock
            .Setup(s => s.GetObservationListInfo(It.IsAny<ObservationListInfoRequestDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("DB error"));

        var act = () => _sut.GetObservationListInfo(request);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task GetObservationListInfo_WithEmptyIds_ReturnsEmpty()
    {
        var request = new ObservationListInfoRequestDto
        {
            Ids = [],
            Filter = new ObservationSearchFilterDto()
        };
        _serviceMock
            .Setup(s => s.GetObservationListInfo(request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ObservationListInfoDto>());

        var result = await _sut.GetObservationListInfo(request);

        var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        var resultList = okResult.Value as IEnumerable<ObservationListInfoDto>;
        resultList.Should().BeEmpty();
    }

    [Fact]
    public async Task GetObservationListInfo_WithActiveFilter_ReturnsObservations()
    {
        var observations = new List<ObservationListInfoDto>
        {
            new() { Id = 1, DisplayName = "Species A" }
        };
        var request = new ObservationListInfoRequestDto
        {
            Ids = [123],
            Filter = new ObservationSearchFilterDto { TaxonGroupIds = [1] }
        };
        _serviceMock
            .Setup(s => s.GetObservationListInfo(request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(observations);

        var result = await _sut.GetObservationListInfo(request);

        var okResult = result.Result.Should().BeOfType<OkObjectResult>().Subject;
        var resultList = okResult.Value as IEnumerable<ObservationListInfoDto>;
        resultList.Should().BeEquivalentTo(observations);
        _serviceMock.Verify(s => s.GetObservationListInfo(
                It.Is<ObservationListInfoRequestDto>(r =>
                    r.Filter != null
                    && r.Filter.TaxonGroupIds != null
                    && r.Filter.TaxonGroupIds.Length == 1
                    && r.Filter.TaxonGroupIds[0] == 1),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // -----------------------------------------------------------------------
    // GetAreaCounts
    // -----------------------------------------------------------------------

    [Fact]
    public async Task GetAreaCounts_WithInvalidZoomLevel_ReturnsBadRequest()
    {
        var result = await _sut.GetAreaCounts(zoomLevel: 3);

        result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task GetAreaCounts_ReturnsCountsWithETag()
    {
        var counts = new[] { new AreaCountDto { Fid = "03", ObservationCount = 100 } };
        _serviceMock
            .Setup(s => s.GetAreaCountsAsync(1, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AreaCountsResultDto(counts, "\"abc123\""));

        var result = await _sut.GetAreaCounts(zoomLevel: 1);

        var okResult = result.Should().BeOfType<OkObjectResult>().Subject;
        (okResult.Value as AreaCountDto[]).Should().HaveCount(1);
        _sut.HttpContext.Response.Headers.ETag.ToString().Should().Be("\"abc123\"");
    }

    [Fact]
    public async Task GetAreaCounts_WithMatchingETag_Returns304()
    {
        var counts = new[] { new AreaCountDto { Fid = "03", ObservationCount = 100 } };
        _serviceMock
            .Setup(s => s.GetAreaCountsAsync(1, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AreaCountsResultDto(counts, "\"abc123\""));

        _sut.HttpContext.Request.Headers["If-None-Match"] = "\"abc123\"";

        var result = await _sut.GetAreaCounts(zoomLevel: 1);

        var statusResult = result.Should().BeOfType<StatusCodeResult>().Subject;
        statusResult.StatusCode.Should().Be(304);
    }

    [Fact]
    public async Task GetAreaCounts_WithNonMatchingETag_Returns200()
    {
        var counts = new[] { new AreaCountDto { Fid = "03", ObservationCount = 100 } };
        _serviceMock
            .Setup(s => s.GetAreaCountsAsync(1, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AreaCountsResultDto(counts, "\"abc123\""));

        _sut.HttpContext.Request.Headers["If-None-Match"] = "\"old-etag\"";

        var result = await _sut.GetAreaCounts(zoomLevel: 1);

        result.Should().BeOfType<OkObjectResult>();
    }

    // -----------------------------------------------------------------------
    // Avbrutte kall
    // -----------------------------------------------------------------------

    public static TheoryData<string> ActionsThatRethrow => new()
    {
        nameof(SearchController.SearchTaxons),
        nameof(SearchController.GetObservationLocations),
        nameof(SearchController.GetLocationCount),
        nameof(SearchController.GetObservations),
        nameof(SearchController.GetObservationImages),
        nameof(SearchController.GetObservationListInfo),
        nameof(SearchController.GetAreaMarkers),
        nameof(SearchController.GetAreaCounts),
        nameof(SearchController.SearchSpecies),
        nameof(SearchController.GetLocationPolygons),
    };

    /// <summary>
    /// Avbrutte kall går videre til GlobalExceptionFilter, som svarer 499 uten å logge en feil.
    /// </summary>
    [Theory]
    [MemberData(nameof(ActionsThatRethrow))]
    public async Task SearchActions_WhenTheClientCancels_RethrowWithoutLoggingAnError(string action)
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var token = cancelled.Token;
        AllSearchesThrow(new InvalidOperationException());

        Func<Task> call = action switch
        {
            nameof(SearchController.SearchTaxons) => () => _sut.SearchTaxons("parus", cancellationToken: token),
            nameof(SearchController.GetObservationLocations) => () => _sut.GetObservationLocations(cancellationToken: token),
            nameof(SearchController.GetLocationCount) => () => _sut.GetLocationCount(cancellationToken: token),
            nameof(SearchController.GetObservations) => () => _sut.GetObservations(cancellationToken: token),
            nameof(SearchController.GetObservationImages) => () =>
                _sut.GetObservationImages(new ObservationSearchFilterDto { PageNumber = 1, ResultsPerPage = 20 }, token),
            nameof(SearchController.GetObservationListInfo) => () =>
                _sut.GetObservationListInfo(new ObservationListInfoRequestDto { Ids = [1] }, token),
            nameof(SearchController.GetAreaMarkers) => () =>
                _sut.GetAreaMarkers(1, new LocationSearchFilterDto { TaxonIds = [1] }, token),
            nameof(SearchController.GetAreaCounts) => () => _sut.GetAreaCounts(cancellationToken: token),
            nameof(SearchController.SearchSpecies) => () => _sut.SearchSpecies("parus", token),
            nameof(SearchController.GetLocationPolygons) => () => _sut.GetLocationPolygons(cancellationToken: token),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
        };

        await call.Should().ThrowAsync<InvalidOperationException>();
        _loggerMock.Verify(l => l.Log(LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
            It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Never);
    }

    private void AllSearchesThrow(Exception exception)
    {
        _serviceMock.Setup(s => s.GetTaxonsAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);
        _serviceMock.Setup(s => s.GetLocationsAsync(It.IsAny<LocationSearchFilterDto?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);
        _serviceMock.Setup(s => s.GetLocationCountAsync(It.IsAny<LocationSearchFilterDto?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);
        _serviceMock.Setup(s => s.GetObservationsAsync(It.IsAny<ObservationSearchFilterDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);
        _serviceMock.Setup(s => s.GetObservationImagesAsync(It.IsAny<ObservationSearchFilterDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);
        _serviceMock.Setup(s => s.GetObservationListInfo(It.IsAny<ObservationListInfoRequestDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);
        _serviceMock.Setup(s => s.GetAreaMarkersAsync(It.IsAny<int>(), It.IsAny<LocationSearchFilterDto?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);
        _serviceMock.Setup(s => s.GetAreaCountsAsync(It.IsAny<int>(), It.IsAny<LocationSearchFilterDto?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);
        _serviceMock.Setup(s => s.GetLocationPolygonsAsync(It.IsAny<LocationSearchFilterDto?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);
        _speciesServiceMock.Setup(s => s.SearchSpeciesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);
    }

    // -----------------------------------------------------------------------
    // GetFacetCounts
    // -----------------------------------------------------------------------

    private void FacetCountsThrow(Exception exception) =>
        _facetCountServiceMock
            .Setup(s => s.GetFacetCountsAsync(It.IsAny<IObservationFilter>(), It.IsAny<IReadOnlyList<string>>(),
                It.IsAny<IReadOnlyList<string>>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);

    /// <summary>
    /// Frontend avbryter forrige kall ved hver filterendring. SqlClient kan da kaste andre
    /// unntak enn OperationCanceledException.
    /// </summary>
    [Fact]
    public async Task GetFacetCounts_WhenTheClientCancels_ReturnsEmptyWithoutLoggingAnError()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        FacetCountsThrow(new InvalidOperationException());

        var result = await _sut.GetFacetCounts("taxonGroup", cancellationToken: cancelled.Token);

        result.Result.Should().BeOfType<EmptyResult>();
        _loggerMock.Verify(l => l.Log(LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
            It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Never);
    }

    [Fact]
    public async Task GetFacetCounts_WhenTheLimiterTimesOut_Returns503()
    {
        FacetCountsThrow(new TimeoutException());

        var result = await _sut.GetFacetCounts("taxonGroup");

        result.Result.Should().BeOfType<ObjectResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status503ServiceUnavailable);
    }

    [Fact]
    public async Task GetFacetCounts_WhenTheCountFails_Rethrows()
    {
        FacetCountsThrow(new InvalidOperationException());

        var act = () => _sut.GetFacetCounts("taxonGroup");

        await act.Should().ThrowAsync<InvalidOperationException>();
    }
}

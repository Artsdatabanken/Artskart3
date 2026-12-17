using Artskart3.Api.Controllers;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services.Interfaces;
using Artskart3.Core.Domain.Enums;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Artskart3.Tests.Unit;

public class StatisticsControllerTests
{
    private const string LargeArea = "POLYGON ((0 0, 1000 0, 1000 1000, 0 0))";

    private readonly Mock<IStatisticsService> _service = new(MockBehavior.Strict);

    private StatisticsController Sut() =>
        new(_service.Object, new StubCustomAreaService(new() { [LargeArea] = null }),
            NullLogger<StatisticsController>.Instance);

    [Theory]
    [InlineData(-1, 50)]
    [InlineData(0, 0)]
    [InlineData(0, 501)]
    public async Task GetSpecies_WithInvalidPaging_ReturnsBadRequestWithoutCounting(int skip, int take)
    {
        var result = await Sut().GetSpecies(skip, take, new ObservationSearchFilterDto());

        result.Result.Should().BeOfType<BadRequestObjectResult>();
        _service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetOverview_WithAnInvalidFilter_ReturnsBadRequestWithoutCounting()
    {
        var result = await Sut().GetOverview(new ObservationSearchFilterDto { RegistrationStatusId = 9 });

        result.Result.Should().BeOfType<BadRequestObjectResult>();
        _service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetOverview_WithTooManyLocationsInTheCustomArea_ReturnsBadRequestWithoutCounting()
    {
        var overview = await Sut().GetOverview(new ObservationSearchFilterDto { CustomAreaWkt = LargeArea });
        var species = await Sut().GetSpecies(filter: new ObservationSearchFilterDto { CustomAreaWkt = LargeArea });

        overview.Result.Should().BeOfType<BadRequestObjectResult>();
        species.Result.Should().BeOfType<BadRequestObjectResult>();
        _service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetOverview_WhenTheCountingTimesOut_Returns503()
    {
        _service.Setup(s => s.GetOverviewAsync(It.IsAny<IObservationFilter>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException());

        var result = await Sut().GetOverview(new ObservationSearchFilterDto());

        result.Result.Should().BeOfType<ObjectResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status503ServiceUnavailable);
    }

    [Fact]
    public async Task GetSpecies_PassesThePagingOn()
    {
        _service.Setup(s => s.GetSpeciesAsync(
                It.IsAny<IObservationFilter>(), 100, 50, new StatisticsSpeciesSort(StatisticsSpeciesSortColumn.Count, true, null),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StatisticsSpeciesPageDto { Total = 120, Species = [] });

        var result = await Sut().GetSpecies(100, 50, new ObservationSearchFilterDto());

        result.Result.Should().BeOfType<OkObjectResult>()
            .Which.Value.Should().BeOfType<StatisticsSpeciesPageDto>()
            .Which.Total.Should().Be(120);
    }

    [Theory]
    [InlineData((StatisticsSpeciesSortColumn)99, 0)]
    [InlineData(StatisticsSpeciesSortColumn.Category, 501)]
    public async Task GetSpecies_WithInvalidSort_ReturnsBadRequestWithoutCounting(StatisticsSpeciesSortColumn column, int categoryCount)
    {
        var result = await Sut().GetSpecies(sortBy: column, categoryOrder: new int[categoryCount]);

        result.Result.Should().BeOfType<BadRequestObjectResult>();
        _service.VerifyNoOtherCalls();
    }
}

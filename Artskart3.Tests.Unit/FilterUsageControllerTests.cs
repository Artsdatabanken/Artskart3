using System.Reflection;
using Artskart3.Api.Controllers;
using Artskart3.Core.Application.DTOs;
using Artskart3.Core.Application.Services.Interfaces;
using FluentAssertions;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;

namespace Artskart3.Tests.Unit;

public class FilterUsageControllerTests
{
    private readonly Mock<IFilterUsageService> _serviceMock = new();
    private readonly Mock<ILogger<FilterUsageController>> _loggerMock = new();
    private readonly FilterUsageController _sut;

    public FilterUsageControllerTests()
    {
        _sut = new FilterUsageController(_serviceMock.Object, _loggerMock.Object);
    }

    [Fact]
    public async Task RecordFilterUsage_WhenCountingFails_LogsAWarningAndStillAnswers204()
    {
        _serviceMock
            .Setup(s => s.RecordAsync(It.IsAny<IObservationFilter?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Database unavailable"));

        var result = await _sut.RecordFilterUsage(filter: new ObservationSearchFilterDto());

        result.Should().BeOfType<NoContentResult>();
        _loggerMock.Verify(l => l.Log(LogLevel.Warning, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(),
            It.IsAny<InvalidOperationException>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    /// <summary>TestServer håndhever ikke grensen, så integrasjonstestene kan ikke prøve den.</summary>
    [Fact]
    public void RecordFilterUsage_LimitsTheRequestSize()
    {
        var limit = typeof(FilterUsageController).GetMethod(nameof(FilterUsageController.RecordFilterUsage))!
            .GetCustomAttribute<RequestSizeLimitAttribute>();

        limit.Should().NotBeNull();
        ((IRequestSizeLimitMetadata)limit!).MaxRequestBodySize.Should().Be(FilterUsageController.MaxRequestBytes);
    }

    [Fact]
    public async Task RecordFilterUsage_WhenTheClientAborts_LetsTheAbortThrough()
    {
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        _serviceMock
            .Setup(s => s.RecordAsync(It.IsAny<IObservationFilter?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());

        var call = () => _sut.RecordFilterUsage(filter: new ObservationSearchFilterDto(), cancellationToken: aborted.Token);

        await call.Should().ThrowAsync<OperationCanceledException>();
        _loggerMock.Invocations.Should().BeEmpty();
    }
}
